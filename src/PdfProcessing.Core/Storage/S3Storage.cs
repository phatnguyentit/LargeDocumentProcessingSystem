using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using PdfProcessing.Core.Configuration;

namespace PdfProcessing.Core.Storage;

/// <summary>
/// S3 access. Two clients: one for control ops (talks to the in-network endpoint)
/// and one purely for SIGNING presigned URLs against the browser-reachable host,
/// so the signature host matches what the browser actually calls.
/// File bytes go browser &lt;-&gt; S3 directly; the API only issues presigned URLs.
/// </summary>
public sealed class S3Storage
{
    private readonly AmazonS3Client _s3;        // control plane (CreateMPU, Complete, Get/Put)
    private readonly AmazonS3Client _presigner;  // signs URLs for the browser
    private readonly bool _presignHttp;          // MinIO serves plain HTTP

    public S3Storage(IOptions<AwsOptions> options)
    {
        var o = options.Value;
        _s3 = BuildClient(o, o.S3ServiceUrl);
        _presigner = BuildClient(o, o.PublicS3Url ?? o.S3ServiceUrl);
        // The SDK defaults presigned URLs to https; MinIO speaks http on :9000.
        // SigV4 signs only the host (not the scheme), so rewriting the scheme is safe.
        _presignHttp = (o.PublicS3Url ?? o.S3ServiceUrl ?? "")
            .StartsWith("http://", StringComparison.OrdinalIgnoreCase);
    }

    private string FixScheme(string url) =>
        _presignHttp && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "http://" + url["https://".Length..]
            : url;

    private static AmazonS3Client BuildClient(AwsOptions o, string? serviceUrl)
    {
        var config = new AmazonS3Config { ForcePathStyle = true };
        if (!string.IsNullOrWhiteSpace(serviceUrl))
        {
            config.ServiceURL = serviceUrl;
            config.AuthenticationRegion = o.Region;
        }
        else
        {
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(o.Region);
        }

        // MinIO: static creds from config. Real AWS: let the SDK resolve the
        // default credential chain (IAM role) -- no creds in config, ever.
        return o.S3UsesCustomEndpoint
            ? new AmazonS3Client(new BasicAWSCredentials(o.S3AccessKey ?? "minioadmin", o.S3SecretKey ?? "minioadmin"), config)
            : new AmazonS3Client(config);
    }

    // ---- Multipart upload control (called by the API) ---------------------

    public async Task<string> CreateMultipartUploadAsync(string bucket, string key,
        string? contentType, CancellationToken ct = default)
    {
        var resp = await _s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ContentType = contentType ?? "application/pdf"
        }, ct);
        return resp.UploadId;
    }

    /// <summary>Presigned PUT URLs for each part. The browser uploads parts directly.</summary>
    public IReadOnlyList<(int PartNumber, string Url)> PresignParts(string bucket, string key,
        string uploadId, IEnumerable<int> partNumbers, TimeSpan expiry)
    {
        var expires = DateTime.UtcNow.Add(expiry);
        return partNumbers.Select(p => (p, FixScheme(_presigner.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            UploadId = uploadId,
            PartNumber = p,
            Expires = expires
        })))).ToList();
    }

    public async Task<string> CompleteMultipartUploadAsync(string bucket, string key, string uploadId,
        IEnumerable<(int PartNumber, string ETag)> parts, CancellationToken ct = default)
    {
        var resp = await _s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = parts.Select(p => new PartETag(p.PartNumber, p.ETag)).ToList()
        }, ct);
        return resp.ETag;
    }

    public Task AbortMultipartUploadAsync(string bucket, string key, string uploadId,
        CancellationToken ct = default) =>
        _s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
        {
            BucketName = bucket, Key = key, UploadId = uploadId
        }, ct);

    // ---- Worker object I/O ------------------------------------------------

    /// <summary>Stream an object to local disk (never into RAM).</summary>
    public async Task DownloadToFileAsync(string bucket, string key, string localPath,
        CancellationToken ct = default)
    {
        using var resp = await _s3.GetObjectAsync(bucket, key, ct);
        await resp.WriteResponseStreamToFileAsync(localPath, append: false, ct);
    }

    public Task PutFileAsync(string bucket, string key, string localPath, string contentType,
        CancellationToken ct = default) =>
        _s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            FilePath = localPath,
            ContentType = contentType
        }, ct);

    /// <summary>On-demand presigned GET for a "download original" feature (never stored).</summary>
    public string PresignGet(string bucket, string key, TimeSpan expiry) =>
        FixScheme(_presigner.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(expiry)
        }));
}
