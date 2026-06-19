namespace PdfProcessing.Core.Configuration;

/// <summary>
/// Storage (S3) + queue (SQS) settings, bound from the "Aws" config section.
/// S3 and SQS have SEPARATE endpoints/credentials so they can point at different
/// backends — locally S3 = MinIO and SQS = LocalStack. In prod, leave the
/// *ServiceUrl values empty so the SDK resolves real AWS endpoints and the IAM
/// role supplies credentials (never config).
/// </summary>
public sealed class AwsOptions
{
    public const string SectionName = "Aws";

    public string Region { get; set; } = "us-east-1";

    // ---- S3 (MinIO locally) ----------------------------------------------

    /// <summary>S3 endpoint the services talk to (e.g. http://minio:9000). Empty => real AWS.</summary>
    public string? S3ServiceUrl { get; set; }

    /// <summary>Endpoint baked into presigned URLs for the browser (host-reachable). Falls back to S3ServiceUrl.</summary>
    public string? PublicS3Url { get; set; }

    /// <summary>Static S3 creds for MinIO. In prod leave null so the IAM role is used.</summary>
    public string? S3AccessKey { get; set; }
    public string? S3SecretKey { get; set; }

    // ---- SQS (LocalStack locally) ----------------------------------------

    /// <summary>SQS endpoint the services talk to (e.g. http://localstack:4566). Empty => real AWS.</summary>
    public string? SqsServiceUrl { get; set; }

    /// <summary>Static SQS creds for LocalStack. In prod leave null so the IAM role is used.</summary>
    public string? SqsAccessKey { get; set; }
    public string? SqsSecretKey { get; set; }

    // ---- Buckets / queues -------------------------------------------------

    public string OriginalsBucket { get; set; } = "originals";
    public string TilesBucket { get; set; } = "tiles";
    public string QueueName { get; set; } = "pdf-processing";

    /// <summary>Dead-letter queue. Defaults to "{QueueName}-dlq".</summary>
    public string? DlqName { get; set; }
    public string ResolvedDlqName => string.IsNullOrWhiteSpace(DlqName) ? $"{QueueName}-dlq" : DlqName;

    /// <summary>
    /// Base URL the full tile object key is appended to. In prod this is the CDN
    /// root (e.g. https://cdn.example.com), whose origin is the tiles bucket, so
    /// {base}/{key} = https://cdn.example.com/tiles/{docId}/{page}/image.dzi.
    /// Locally it is the public MinIO tiles bucket (host/bucket), path-style.
    /// </summary>
    public string PublicTilesUrl { get; set; } = "http://localhost:9000/tiles";

    public bool S3UsesCustomEndpoint => !string.IsNullOrWhiteSpace(S3ServiceUrl);
    public bool SqsUsesCustomEndpoint => !string.IsNullOrWhiteSpace(SqsServiceUrl);
}
