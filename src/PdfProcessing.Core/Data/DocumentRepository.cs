using System.Text.Json;
using Dapper;
using PdfProcessing.Core.Messaging;

namespace PdfProcessing.Core.Data;

/// <summary>Data access for documents, pages, and the transactional outbox.</summary>
public sealed class DocumentRepository(Db db)
{
    // ---- Write path -------------------------------------------------------

    /// <summary>Insert the upload-session row on initiate (status = uploading).</summary>
    public async Task CreateDocumentAsync(Document doc, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            """
            INSERT INTO documents
              (id, user_id, filename, size_bytes, content_type, s3_bucket, s3_key, upload_id, status)
            VALUES
              (@Id, @UserId, @Filename, @SizeBytes, @ContentType, @S3Bucket, @S3Key, @UploadId, 'uploading')
            """,
            new
            {
                doc.Id, doc.UserId, doc.Filename, doc.SizeBytes, doc.ContentType,
                doc.S3Bucket, doc.S3Key, doc.UploadId
            });
    }

    public async Task<Document?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<Document>(
            """
            SELECT id, user_id, filename, size_bytes, content_type, s3_bucket, s3_key,
                   upload_id, final_etag, page_count, status::text AS status, error,
                   created_at, completed_at
            FROM documents WHERE id = @id
            """, new { id });
    }

    /// <summary>
    /// Mark upload complete and enqueue the job ATOMICALLY (transactional outbox):
    /// the status flip to 'queued' and the outbox insert commit together, so we
    /// never get a 'queued' row with no job. Returns false if already past upload.
    /// </summary>
    public async Task<bool> CompleteUploadAsync(Guid id, string finalETag, ProcessingJob job,
        CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var updated = await conn.ExecuteAsync(
            """
            UPDATE documents
               SET status = 'queued', final_etag = @finalETag,
                   completed_at = now(), updated_at = now()
             WHERE id = @id AND status = 'uploading'
            """, new { id, finalETag }, tx);

        if (updated == 0)
        {
            await tx.RollbackAsync(ct);
            return false; // already completed/queued -> idempotent no-op
        }

        await conn.ExecuteAsync(
            "INSERT INTO outbox (document_id, payload) VALUES (@id, @payload::jsonb)",
            new { id, payload = JsonSerializer.Serialize(job) }, tx);

        await tx.CommitAsync(ct);
        return true;
    }

    // ---- Outbox dispatcher ------------------------------------------------

    public async Task<IReadOnlyList<(long Id, ProcessingJob Job)>> FetchUndispatchedAsync(
        int limit, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(long, string)>(
            """
            SELECT id, payload::text FROM outbox
            WHERE dispatched_at IS NULL
            ORDER BY created_at
            LIMIT @limit
            FOR UPDATE SKIP LOCKED
            """, new { limit });

        return rows.Select(r => (r.Item1, JsonSerializer.Deserialize<ProcessingJob>(r.Item2)!)).ToList();
    }

    public async Task MarkDispatchedAsync(long outboxId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            "UPDATE outbox SET dispatched_at = now() WHERE id = @outboxId", new { outboxId });
    }

    // ---- Worker side ------------------------------------------------------

    /// <summary>
    /// Idempotency guard: returns false (skip) if already 'ready'; otherwise flips
    /// to 'processing' and returns true. A retried job never regresses a ready doc.
    /// </summary>
    public async Task<bool> TryBeginProcessingAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var updated = await conn.ExecuteAsync(
            """
            UPDATE documents SET status = 'processing', error = NULL, updated_at = now()
            WHERE id = @id AND status <> 'ready'
            """, new { id });
        return updated > 0;
    }

    /// <summary>Upsert a page row; safe to re-run (ON CONFLICT DO UPDATE).</summary>
    public async Task UpsertPageAsync(Page page, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            """
            INSERT INTO pages (document_id, page_number, width, height, dzi_key)
            VALUES (@DocumentId, @PageNumber, @Width, @Height, @DziKey)
            ON CONFLICT (document_id, page_number)
            DO UPDATE SET width = EXCLUDED.width, height = EXCLUDED.height,
                          dzi_key = EXCLUDED.dzi_key
            """, page);
    }

    public async Task SetReadyAsync(Guid id, int pageCount, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            """
            UPDATE documents SET status = 'ready', page_count = @pageCount, updated_at = now()
            WHERE id = @id
            """, new { id, pageCount });
    }

    public async Task SetFailedAsync(Guid id, string error, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            """
            UPDATE documents SET status = 'failed', error = @error, updated_at = now()
            WHERE id = @id AND status <> 'ready'
            """, new { id, error = error.Length > 2000 ? error[..2000] : error });
    }

    public async Task<IReadOnlyList<Page>> GetPagesAsync(Guid documentId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<Page>(
            """
            SELECT document_id, page_number, width, height, dzi_key
            FROM pages WHERE document_id = @documentId ORDER BY page_number
            """, new { documentId });
        return rows.ToList();
    }

    public async Task<Page?> GetPageAsync(Guid documentId, int pageNumber, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<Page>(
            """
            SELECT document_id, page_number, width, height, dzi_key
            FROM pages WHERE document_id = @documentId AND page_number = @pageNumber
            """, new { documentId, pageNumber });
    }

    // ---- Reconciliation sweep --------------------------------------------

    /// <summary>
    /// Re-enqueue documents stuck in 'queued'/'processing' past a threshold (e.g.
    /// API crashed between the DB write and dispatch, or a worker died). The worker
    /// is idempotent, so re-enqueuing is always safe.
    /// </summary>
    public async Task<int> ReconcileStuckAsync(TimeSpan olderThan, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var stuck = await conn.QueryAsync<(Guid Id, string Bucket, string Key)>(
            """
            SELECT id, s3_bucket, s3_key FROM documents
            WHERE status IN ('queued', 'processing')
              AND updated_at < now() - @olderThan::interval
            """, new { olderThan = olderThan });

        var jobs = stuck.ToList();
        foreach (var d in jobs)
        {
            var job = new ProcessingJob(d.Id, d.Bucket, d.Key);
            await conn.ExecuteAsync(
                "INSERT INTO outbox (document_id, payload) VALUES (@id, @payload::jsonb)",
                new { id = d.Id, payload = JsonSerializer.Serialize(job) });
        }
        return jobs.Count;
    }
}
