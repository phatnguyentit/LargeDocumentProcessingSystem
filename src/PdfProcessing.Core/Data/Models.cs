namespace PdfProcessing.Core.Data;

/// <summary>Lifecycle of a document, mirrors the Postgres doc_status enum.</summary>
public enum DocStatus
{
    Uploading,
    Queued,
    Processing,
    Ready,
    Failed
}

public static class DocStatusExtensions
{
    // Postgres enum labels are lower-case; serialize to match.
    public static string ToDbValue(this DocStatus s) => s.ToString().ToLowerInvariant();

    public static DocStatus ParseStatus(string value) =>
        Enum.Parse<DocStatus>(value, ignoreCase: true);
}

/// <summary>A document row (system of record for an uploaded PDF).</summary>
public sealed record Document
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string Filename { get; init; } = "";
    public long? SizeBytes { get; init; }
    public string? ContentType { get; init; }
    public string S3Bucket { get; init; } = "";
    public string S3Key { get; init; } = "";
    public string? UploadId { get; init; }
    public string? FinalETag { get; init; }
    public int? PageCount { get; init; }
    public DocStatus Status { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
}

/// <summary>One row per rendered page. Tile keys are derived, never stored per-tile.</summary>
public sealed record Page
{
    public Guid DocumentId { get; init; }
    public int PageNumber { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string DziKey { get; init; } = "";
}
