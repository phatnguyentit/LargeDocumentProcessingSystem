using Microsoft.Extensions.Options;
using NetVips;
using PdfProcessing.Core.Configuration;
using PdfProcessing.Core.Data;
using PdfProcessing.Core.Messaging;
using PdfProcessing.Core.Storage;

namespace PdfProcessing.Worker;

/// <summary>
/// Turns one uploaded PDF into deep-zoom tiles (docs/04-processing-pipeline.md).
/// libvips streams the image in strips and builds the pyramid in one pass with a
/// near-constant, small memory footprint -- so even a 135 MP E-size sheet never
/// materializes in RAM.
/// </summary>
public sealed class TilingService(
    S3Storage s3, DocumentRepository repo,
    IOptions<AwsOptions> aws, IOptions<WorkerOptions> worker,
    ILogger<TilingService> log)
{
    private readonly AwsOptions _aws = aws.Value;
    private readonly WorkerOptions _opt = worker.Value;

    /// <summary>Processes a job to completion. Returns the page count.</summary>
    public async Task<int> ProcessAsync(ProcessingJob job, Func<Task> heartbeat, CancellationToken ct)
    {
        var jobDir = Path.Combine(_opt.WorkDir, job.DocId.ToString());
        Directory.CreateDirectory(jobDir);
        var pdfPath = Path.Combine(jobDir, "original.pdf");

        try
        {
            // 3. Stream the PDF to local ephemeral disk (never into RAM).
            await s3.DownloadToFileAsync(job.Bucket, job.Key, pdfPath, ct);

            var pageCount = ProbePageCount(pdfPath);
            log.LogInformation("Doc {DocId}: {Pages} page(s) to tile", job.DocId, pageCount);

            // (B) Tile pages concurrently — they are independent. Bounded so we
            // don't oversubscribe CPU/memory; this is the main win for many-page PDFs.
            var pageOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, _opt.PageParallelism),
                CancellationToken = ct
            };

            await Parallel.ForEachAsync(Enumerable.Range(0, pageCount), pageOptions, async (i, token) =>
            {
                await heartbeat(); // keep the SQS message hidden while we work

                var pageNumber = i + 1; // 1-based in DB + keys
                var (width, height) = TilePage(pdfPath, i, jobDir, pageNumber);
                await UploadPageTilesAsync(job.DocId, pageNumber, jobDir, token);

                await repo.UpsertPageAsync(new Page
                {
                    DocumentId = job.DocId,
                    PageNumber = pageNumber,
                    Width = width,
                    Height = height,
                    DziKey = StorageKeys.DziKey(job.DocId, pageNumber)
                }, token);

                log.LogInformation("Doc {DocId}: page {Page}/{Total} tiled ({W}x{H})",
                    job.DocId, pageNumber, pageCount, width, height);
            });

            return pageCount;
        }
        finally
        {
            TryCleanup(jobDir);
        }
    }

    /// <summary>Read n-pages from the PDF header (cheap; no rasterization).</summary>
    private static int ProbePageCount(string pdfPath)
    {
        using var probe = Image.NewFromFile($"{pdfPath}[page=0]", access: Enums.Access.Sequential);
        return probe.Contains("n-pages") ? (int)probe.Get("n-pages") : 1;
    }

    /// <summary>Rasterize page i at DPI and write its deep-zoom pyramid (one streaming pass).</summary>
    private (int Width, int Height) TilePage(string pdfPath, int pageIndex, string jobDir, int pageNumber)
    {
        var outDir = Path.Combine(jobDir, pageNumber.ToString());
        Directory.CreateDirectory(outDir);
        var outBase = Path.Combine(outDir, "image"); // -> image.dzi + image_files/

        // Sequential access = streamed strips = bounded memory (docs/04).
        using var image = Image.NewFromFile(
            $"{pdfPath}[page={pageIndex},dpi={_opt.RenderDpi}]",
            access: Enums.Access.Sequential);

        var width = image.Width;
        var height = image.Height;

        image.Dzsave(outBase,
            layout: Enums.ForeignDzLayout.Dz,
            suffix: $".webp[Q={_opt.WebpQuality}]",
            tileSize: _opt.TileSize,
            overlap: _opt.Overlap);

        return (width, height);
    }

    /// <summary>Upload image.dzi + the image_files/ pyramid under tiles/{docId}/{page}/.</summary>
    private async Task UploadPageTilesAsync(Guid docId, int pageNumber, string jobDir, CancellationToken ct)
    {
        var pageDir = Path.Combine(jobDir, pageNumber.ToString());
        var prefix = StorageKeys.TilePrefix(docId, pageNumber); // tiles/{docId}/{page}

        // (A) Upload tiles with bounded concurrency. Against real S3 this hides
        // per-PUT latency (set TileUploadParallelism to 8–16). Against LocalStack
        // concurrent PUTs are measurably slower, so it defaults to 1 (serial).
        var files = Directory.EnumerateFiles(pageDir, "*", SearchOption.AllDirectories);
        var uploadOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, _opt.TileUploadParallelism),
            CancellationToken = ct
        };

        await Parallel.ForEachAsync(files, uploadOptions, async (file, token) =>
        {
            var rel = Path.GetRelativePath(pageDir, file).Replace('\\', '/');
            var key = $"{prefix}/{rel}";
            await s3.PutFileAsync(_aws.TilesBucket, key, file, ContentTypeFor(file), token);
        });
    }

    private static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".dzi" => "application/xml",
        ".webp" => "image/webp",
        ".json" => "application/json",
        _ => "application/octet-stream"
    };

    private void TryCleanup(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception ex) { log.LogWarning(ex, "Temp cleanup failed for {Dir}", dir); }
    }
}
