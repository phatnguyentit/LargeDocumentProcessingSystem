namespace PdfProcessing.Api.Models;

// ---- Write path (docs/03-write-path.md) ----

/// <summary>POST /uploads request.</summary>
public sealed record InitiateUploadRequest(
    string Filename,
    long Size,
    string? ContentType,
    long? PartSize,   // optional override; defaults to 16 MB
    Guid? UserId);    // demo only; real systems take this from auth

public sealed record PartUrl(int PartNumber, string Url);

/// <summary>POST /uploads response.</summary>
public sealed record InitiateUploadResponse(
    Guid DocId,
    string UploadId,
    long PartSize,
    int PartCount,
    IReadOnlyList<PartUrl> PartUrls);

public sealed record CompletedPart(int PartNumber, string ETag);

public sealed record CompleteUploadRequest(IReadOnlyList<CompletedPart> Parts);

public sealed record CompleteUploadResponse(Guid DocId, string Status);

public sealed record StatusResponse(Guid DocId, string Status, int? PageCount, string? Error);

// ---- Read path (docs/05-read-path.md) ----

public sealed record DocumentSummary(Guid DocId, string Filename, string Status, int? PageCount);

public sealed record PageManifest(int Page, int Width, int Height, string DziUrl);
