namespace PdfProcessing.Worker;

/// <summary>Tiling knobs (docs/04 "Configuration knobs"). Bound from "Worker".</summary>
public sealed class WorkerOptions
{
    public const string SectionName = "Worker";

    /// <summary>Rasterization DPI. 300 is a sensible default for construction plans.</summary>
    public int RenderDpi { get; set; } = 300;

    public int TileSize { get; set; } = 256;
    public int Overlap { get; set; } = 1;

    /// <summary>WebP quality for tiles (small payloads ~50 KB).</summary>
    public int WebpQuality { get; set; } = 80;

    /// <summary>Local scratch dir for streaming PDFs + tiles (never RAM).</summary>
    public string WorkDir { get; set; } = Path.Combine(Path.GetTempPath(), "pdfproc");

    /// <summary>Visibility timeout we heartbeat-extend to while a job runs (seconds).</summary>
    public int VisibilityExtensionSeconds { get; set; } = 900;

    /// <summary>
    /// (B) How many pages of one document to tile concurrently. Pages are
    /// independent, so this is the main speedup for many-page PDFs. Balance against
    /// per-page libvips threads (VIPS_CONCURRENCY) so you don't oversubscribe CPU.
    /// </summary>
    public int PageParallelism { get; set; } = 6;

    /// <summary>
    /// (A) How many tile files to upload concurrently per page. S3 is MinIO locally,
    /// which handles concurrent PUTs well — so parallel upload is a win here (unlike
    /// LocalStack's single-process S3, which degraded ~2.8× under concurrency). Default
    /// is 4 to exercise the parallel path; raise to 8–16 against real S3. Effective
    /// in-flight uploads ≈ PageParallelism × this.
    /// </summary>
    public int TileUploadParallelism { get; set; } = 6;
}
