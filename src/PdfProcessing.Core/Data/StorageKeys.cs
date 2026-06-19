namespace PdfProcessing.Core.Data;

/// <summary>
/// Deterministic S3 key conventions (docs/06-data-model.md). Tile locations are
/// DERIVED from these helpers, so the DB never stores one row per tile.
/// </summary>
public static class StorageKeys
{
    public static string OriginalKey(Guid docId) => $"originals/{docId}.pdf";

    public static string TilePrefix(Guid docId, int page) => $"tiles/{docId}/{page}";

    public static string DziKey(Guid docId, int page) => $"tiles/{docId}/{page}/image.dzi";

    /// <summary>tiles/{docId}/{page}/image_files/{zoom}/{x}_{y}.webp</summary>
    public static string TileKey(Guid docId, int page, int zoom, int x, int y) =>
        $"tiles/{docId}/{page}/image_files/{zoom}/{x}_{y}.webp";
}
