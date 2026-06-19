using Microsoft.Extensions.Options;
using PdfProcessing.Api.Models;
using PdfProcessing.Core.Configuration;
using PdfProcessing.Core.Data;
using PdfProcessing.Core.Storage;

namespace PdfProcessing.Api.Endpoints;

/// <summary>
/// Read path (docs/05-read-path.md). The manifest is built from the STORED KEY,
/// never a stored URL. The viewer then fetches tiles straight from the CDN
/// (locally: the public tiles bucket); the API is not in the tile-serving path.
/// </summary>
public static class DocumentEndpoints
{
    public static void MapDocumentEndpoints(this WebApplication app)
    {
        // GET /documents/{docId} -- summary the viewer uses to enumerate pages
        app.MapGet("/documents/{docId:guid}", async (
            Guid docId, DocumentRepository repo, CancellationToken ct) =>
        {
            var doc = await repo.GetAsync(docId, ct);
            return doc is null
                ? Results.NotFound()
                : Results.Ok(new DocumentSummary(doc.Id, doc.Filename, doc.Status.ToDbValue(), doc.PageCount));
        });

        // GET /documents/{docId}/pages/{page}/manifest
        app.MapGet("/documents/{docId:guid}/pages/{page:int}/manifest", async (
            Guid docId, int page, DocumentRepository repo, IOptions<AwsOptions> opt, CancellationToken ct) =>
        {
            var row = await repo.GetPageAsync(docId, page, ct);
            if (row is null) return Results.NotFound();

            // Built from the STORED KEY, never a stored URL (docs/05). The base is
            // the CDN root in prod (https://cdn.example.com) and the public tiles
            // bucket locally; appending the full key works for both.
            var baseUrl = opt.Value.PublicTilesUrl.TrimEnd('/');
            var dziUrl = $"{baseUrl}/{row.DziKey}";
            return Results.Ok(new PageManifest(page, row.Width, row.Height, dziUrl));
        });

        // GET /documents/{docId}/original-url -- on-demand presigned GET (never stored)
        app.MapGet("/documents/{docId:guid}/original-url", async (
            Guid docId, DocumentRepository repo, S3Storage s3, CancellationToken ct) =>
        {
            var doc = await repo.GetAsync(docId, ct);
            if (doc is null) return Results.NotFound();
            var url = s3.PresignGet(doc.S3Bucket, doc.S3Key, TimeSpan.FromMinutes(15));
            return Results.Ok(new { url });
        });
    }
}
