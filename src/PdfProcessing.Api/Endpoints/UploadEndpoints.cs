using Microsoft.Extensions.Options;
using PdfProcessing.Api.Models;
using PdfProcessing.Core.Configuration;
using PdfProcessing.Core.Data;
using PdfProcessing.Core.Messaging;
using PdfProcessing.Core.Storage;

namespace PdfProcessing.Api.Endpoints;

/// <summary>
/// Write path (docs/03-write-path.md). The API handles only control calls +
/// metadata; file BYTES go browser -&gt; S3 directly via presigned URLs.
/// </summary>
public static class UploadEndpoints
{
    private const long DefaultPartSize = 5L * 1024 * 1024; // 16 MB
    private const long MinPartSize = 5L * 1024 * 1024;      // S3 minimum (non-final part)
    private const int MaxParts = 10_000;                     // S3 limit
    private static readonly TimeSpan UrlExpiry = TimeSpan.FromHours(6);
    private static readonly Guid DemoUser = Guid.Parse("00000000-0000-0000-0000-000000000001");

    public static void MapUploadEndpoints(this WebApplication app)
    {
        // POST /uploads -- CreateMultipartUpload + upload-session row + presigned parts
        app.MapPost("/uploads", async (
            InitiateUploadRequest req, S3Storage s3, DocumentRepository repo,
            IOptions<AwsOptions> opt, CancellationToken ct) =>
        {
            if (req.Size <= 0)
                return Results.BadRequest(new { error = "size must be > 0" });

            var bucket = opt.Value.OriginalsBucket;
            var docId = Guid.NewGuid();
            var key = StorageKeys.OriginalKey(docId);

            var partSize = req.PartSize is > 0 ? req.PartSize.Value : DefaultPartSize;
            var partCount = (int)Math.Min(MaxParts, (req.Size + partSize - 1) / partSize);
            if (partCount > 1 && partSize < MinPartSize)
                return Results.BadRequest(new { error = $"partSize must be >= {MinPartSize} for multi-part uploads" });

            var uploadId = await s3.CreateMultipartUploadAsync(bucket, key, req.ContentType, ct);

            await repo.CreateDocumentAsync(new Document
            {
                Id = docId,
                UserId = req.UserId ?? DemoUser,
                Filename = req.Filename,
                SizeBytes = req.Size,
                ContentType = req.ContentType,
                S3Bucket = bucket,
                S3Key = key,
                UploadId = uploadId
            }, ct);

            var partUrls = s3.PresignParts(bucket, key, uploadId, Enumerable.Range(1, partCount), UrlExpiry)
                .Select(p => new PartUrl(p.PartNumber, p.Url))
                .ToList();

            return Results.Ok(new InitiateUploadResponse(docId, uploadId, partSize, partCount, partUrls));
        });

        // POST /uploads/{docId}/complete -- CompleteMultipartUpload + atomic queue (outbox)
        app.MapPost("/uploads/{docId:guid}/complete", async (
            Guid docId, CompleteUploadRequest req, S3Storage s3, DocumentRepository repo,
            CancellationToken ct) =>
        {
            var doc = await repo.GetAsync(docId, ct);
            if (doc is null) return Results.NotFound();

            // Idempotent: if already past 'uploading', report current state.
            if (doc.Status != DocStatus.Uploading)
                return Results.Ok(new CompleteUploadResponse(docId, doc.Status.ToDbValue()));

            var finalEtag = await s3.CompleteMultipartUploadAsync(
                doc.S3Bucket, doc.S3Key, doc.UploadId!,
                req.Parts.OrderBy(p => p.PartNumber).Select(p => (p.PartNumber, p.ETag)), ct);

            var job = new ProcessingJob(docId, doc.S3Bucket, doc.S3Key);
            await repo.CompleteUploadAsync(docId, finalEtag, job, ct);

            return Results.Ok(new CompleteUploadResponse(docId, DocStatus.Queued.ToDbValue()));
        });

        // GET /uploads/{docId}/status
        app.MapGet("/uploads/{docId:guid}/status", async (
            Guid docId, DocumentRepository repo, CancellationToken ct) =>
        {
            var doc = await repo.GetAsync(docId, ct);
            return doc is null
                ? Results.NotFound()
                : Results.Ok(new StatusResponse(docId, doc.Status.ToDbValue(), doc.PageCount, doc.Error));
        });
    }
}
