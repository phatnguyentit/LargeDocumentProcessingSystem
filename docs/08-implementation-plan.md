# 08 — Implementation Plan

Build incrementally. Each phase is independently testable and depends only on
earlier phases.

## Dependencies (worker image)

This implementation targets **.NET 10**. The worker still needs the native
libvips + a PDF backend installed in its image; the language-level libraries are
NuGet packages (the .NET equivalents of the original Python stack — pyvips →
NetVips, boto3 → AWS SDK for .NET, psycopg2 → Npgsql).

```
# worker image (native, apt):
apt-get install -y libvips-tools poppler-utils

# .NET packages (NuGet):
#   Worker: NetVips                              (rasterize + deep-zoom tiling)
#   Core:   AWSSDK.S3, AWSSDK.SQS                (S3 + SQS access)
#           Npgsql, Dapper                       (PostgreSQL access)
# client: openseadragon (npm or CDN)
```

## Phase 1 — Foundations
**Build:** provision object storage (originals + tiles buckets), Postgres, queue.
Apply schema from `06-data-model.md`. Apply storage policies from
`07-storage-retention-security.md` (encryption, Object Lock, lifecycle rules,
abort-incomplete-multipart).
**Done when:** schema exists; buckets enforce encryption + retention; a test
object cannot be deleted before retention expiry.

## Phase 2 — Write path
**Build:** Upload API with the three endpoints (`03-write-path.md`): initiate
(presigned multipart), complete, status. Implement the two DB writes and job
enqueue (use transactional outbox or reconciliation).
**Done when:** a 2 GB file uploads browser → storage directly, survives a single
dropped-part retry, and produces correct DB rows + a queued job. No bytes pass
through the API.

## Phase 3 — Processing pipeline
**Build:** worker that consumes the queue and runs the lifecycle in
`04-processing-pipeline.md` (stream PDF, rasterize + `dzsave` per page, upload
tiles under deterministic keys, write `pages` rows, set `ready`). Add idempotency
guard, DLQ, autoscale on queue depth.
**Done when:** an uploaded multi-page PDF (incl. one large-format sheet) yields a
complete tile pyramid + `pages` rows; worker memory stays bounded; re-running a
job is safe.

## Phase 4 — Read path
**Build:** manifest endpoint + CDN in front of the tiles bucket + OpenSeadragon
viewer (`05-read-path.md`). Configure tile authorization (public-behind-CDN or
signed cookies). Add CDN pre-warm after processing.
**Done when:** opening a page renders the visible region in < 2 s on a warm
cache; zoom fetches only newly visible tiles; no full-PDF download occurs.

## Phase 5 — Hardening
**Build / verify:**
- Autoscaling policies (workers on queue depth; API on request rate).
- Observability: metrics (upload success, processing latency, queue depth, tile
  cache-hit ratio, **p95/p99 page-render latency**), structured logs, tracing,
  alerts on SLA breach and DLQ growth.
- Failure modes handled and tested (table below).
- Cost controls verified (tiering, abort-incomplete-multipart).

## Failure modes checklist

| Failure | Expected behavior |
|---------|-------------------|
| Upload drops mid-file | Resume; only failed part re-sent |
| Worker crashes mid-job | Message returns after visibility timeout; idempotent retry |
| Corrupt / unreadable PDF | Retries exhausted → DLQ → `status = failed` |
| API crash between DB write and enqueue | Outbox/reconciliation recovers the job |
| CDN cache miss / cold tile | Origin fetch; pre-warm reduces frequency |
| Archived original requested | Trigger restore; tiles remain on standard storage |

## SLA targets
- Page render: **< 2 s** (SLA). Internal SLO ~1.2 s. SLI: **p95 page-render
  latency**, measured at the viewer.
