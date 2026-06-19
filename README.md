# Large Document Processing System — reference implementation

A runnable, local-first implementation of the design in [`docs/`](docs/): store,
process, and serve large construction-plan PDFs (5 MB – 2 GB+), rendering any
page in a browser by fetching only the deep-zoom tiles visible at the current
zoom level.

It follows the spec's two-path split:

- **Write path (slow, async):** upload a PDF once → asynchronously rasterize +
  deep-zoom tile it.
- **Read path (fast):** serve only visible tiles from the CDN edge (locally: the
  public tiles bucket).

For the full lifecycle of one document (upload → process → render) see the
[end-to-end data flow](docs/02-architecture.md#end-to-end-data-flow-one-document)
in the architecture doc.

## Stack

| Role | Spec target (AWS) | This implementation (local) |
|------|-------------------|------------------------------|
| Upload/Tile API | API service | **ASP.NET Core (.NET 10)** — [`src/PdfProcessing.Api`](src/PdfProcessing.Api) |
| Processing workers | ECS/EKS | **.NET 10 `BackgroundService` + NetVips/libvips** — [`src/PdfProcessing.Worker`](src/PdfProcessing.Worker) |
| Object storage | S3 | **MinIO** (`originals` + `tiles`; real SSE-S3 + Object Lock) |
| Queue + DLQ | SQS | **LocalStack SQS** (`pdf-processing` + `-dlq`) |
| Metadata DB | RDS PostgreSQL | **Postgres 16** |
| CDN | CloudFront | public MinIO `tiles` bucket |
| Viewer | OpenSeadragon | **React + OpenSeadragon** — [`web/`](web) |

Shared infra (DB, S3, SQS) lives in [`src/PdfProcessing.Core`](src/PdfProcessing.Core).
S3 and SQS have **separate endpoints/credentials** (S3 → MinIO, SQS → LocalStack),
configured under the `Aws` section.

## Run it

Prereqs: **Docker Desktop** (running). (Node 20+ / .NET 10 SDK only if you want
hot-reload dev or to run services outside Docker.) All AWS is emulated by
LocalStack — **no AWS account or credentials needed.**

### 1. Start everything (one command)

```bash
docker compose up --build -d          # first run builds images; later runs: docker compose up -d
```

This starts the whole system: **Postgres + MinIO (S3) + LocalStack (SQS) + API +
2 workers + the web app**. Wait until it's healthy, then sanity-check:

```bash
docker compose ps                     # all services "Up"; postgres/localstack "(healthy)"
curl http://localhost:8080/health     # -> {"status":"ok"}
```

- **Web app → http://localhost:5173**  ← open this
- API → http://localhost:8080  (health: `/health`)
- MinIO S3 API → http://localhost:9000  ·  console → http://localhost:9001 (`minioadmin`/`minioadmin`)
- LocalStack SQS → http://localhost:4566

Open http://localhost:5173, choose a PDF, click **Upload**, wait for *ready*, then
deep-zoom the pages.

> On first start, a one-shot `minio-init` container creates the buckets with
> Object Lock (WORM), SSE-S3 encryption, public tiles, and lifecycle rules; the
> LocalStack init creates the SQS queue + DLQ. The web image bakes in
> `VITE_API_URL` from [`web/.env`](web/.env) at build time.

### 2. (Optional) Hot-reload web dev

The compose `web` service serves a production build. For live-editing the
frontend, stop it and run the Vite dev server instead (same URL):

```bash
docker compose stop web
cd web && npm install && npm run dev   # http://localhost:5173 with HMR
```

### 3. (Optional) Drive it from the CLI instead

Generate a test PDF (incl. a 135 MP E-size sheet) and push it through the write path:

```bash
cd src
node make-test-pdf.mjs /tmp/test.pdf
node upload-file.mjs   /tmp/test.pdf    # prints DOC_ID; paste it into the viewer's "Open" box
```

### Stop / reset

```bash
docker compose down                   # stop containers (keeps the Postgres volume)
docker compose down -v                # also wipe Postgres data for a clean slate
```

> Scale the worker pool ad-hoc: `docker compose up -d --scale worker=4`
> (the compose file ships with 2 worker replicas by default).

## How the pieces map to the spec

| Spec | Where |
|------|-------|
| Presigned multipart upload, no bytes through the API ([03](docs/03-write-path.md)) | [`UploadEndpoints`](src/PdfProcessing.Api/Endpoints/UploadEndpoints.cs) + [`S3Storage`](src/PdfProcessing.Core/Storage/S3Storage.cs) |
| Two DB writes + transactional outbox ([03](docs/03-write-path.md)) | [`DocumentRepository.CompleteUploadAsync`](src/PdfProcessing.Core/Data/DocumentRepository.cs), [`OutboxDispatcher`](src/PdfProcessing.Api/Services/OutboxDispatcher.cs) |
| Reconcile orphaned `queued` rows ([03](docs/03-write-path.md)) | [`ReconciliationService`](src/PdfProcessing.Api/Services/ReconciliationService.cs) |
| Streaming rasterize + `dzsave`, bounded memory ([04](docs/04-processing-pipeline.md)) | [`TilingService`](src/PdfProcessing.Worker/TilingService.cs) (NetVips, `access=sequential`) |
| Idempotency guard, heartbeat, DLQ→`failed` ([04](docs/04-processing-pipeline.md), [08](docs/08-implementation-plan.md)) | [`TilingWorker`](src/PdfProcessing.Worker/TilingWorker.cs), [`DlqMonitor`](src/PdfProcessing.Worker/DlqMonitor.cs) |
| Deterministic tile keys, no row-per-tile ([06](docs/06-data-model.md)) | [`StorageKeys`](src/PdfProcessing.Core/Data/StorageKeys.cs), schema [`infra/sql/001_schema.sql`](infra/sql/001_schema.sql) |
| Manifest from stored key, viewer ([05](docs/05-read-path.md)) | [`DocumentEndpoints`](src/PdfProcessing.Api/Endpoints/DocumentEndpoints.cs), [`web/src/Viewer.jsx`](web/src/Viewer.jsx) |
| Encryption (SSE-S3), WORM (Object Lock), lifecycle ([07](docs/07-storage-retention-security.md)) | [`infra/minio/init.sh`](infra/minio/init.sh) (S3 policies); [`infra/localstack/init/01-init.sh`](infra/localstack/init/01-init.sh) (SQS queue + DLQ) |

## Acceptance criteria — how each was verified locally

- **Bytes go browser → S3 directly** — the uploader PUTs each part to a presigned
  S3 URL; the object lands in `originals` without touching the API.
- **Status transitions / two writes** — `uploading → queued → processing → ready`
  observed in the `documents` table.
- **Large-format sheet tiles with bounded memory** — a 34"×44" page rasterizes to
  10200×13200 px (~135 MP) and produces a full pyramid; libvips streams it.
- **No per-tile rows** — one `pages` row per page; thousands of tile objects in S3
  with keys derived from `(docId, page, zoom, x, y)`.
- **Idempotent re-run** — re-delivering a `ready` job is acked without reprocessing;
  page count stays correct (`ON CONFLICT` upserts).
- **Corrupt PDF → DLQ → `failed`** — unreadable input is retried, redriven to the
  DLQ, and the `DlqMonitor` records `status = failed`.
- **WORM** — an object in `originals` cannot be deleted before its 7-year
  Object Lock retention (`AccessDenied`).
- **Read path** — manifest + `.dzi` + tiles serve with correct CORS and
  content-types; OpenSeadragon fetches only visible tiles.

## Local-vs-production notes (deliberate)

- **Tile keys keep the `tiles/` / `originals/` prefixes verbatim** ([06](docs/06-data-model.md)).
  With LocalStack *path-style* URLs the bucket name is also in the path, so a tile
  URL reads `…/tiles/tiles/{docId}/…`. In production the CDN origin **is** the
  tiles bucket, so the public URL is the clean
  `https://cdn.example.com/tiles/{docId}/{page}/image.dzi` shown in [05](docs/05-read-path.md).
- **Presigned URLs are rewritten to `http`** for LocalStack (it serves plain HTTP
  on :4566). SigV4 signs only the host, not the scheme, so this is safe. Against
  real AWS the SDK emits `https` and no rewrite happens.
- **Object Lock uses COMPLIANCE mode**, so locked test objects genuinely cannot be
  deleted for 7 years. LocalStack state is in-memory and resets on restart, so
  this doesn't accumulate.
- **Credentials:** LocalStack uses throwaway static creds; with real AWS the SDK
  resolves the IAM role from the default chain — no keys in config (see
  [`S3Storage`](src/PdfProcessing.Core/Storage/S3Storage.cs)).

## What is code here vs. deployment-time

Implemented and runnable: the full write path, processing pipeline, read path,
data model, and the storage/retention/security **policies** (encryption, WORM,
lifecycle). Left as deployment concerns (the spec's Phase 5 hardening): real
autoscaling policies, CloudFront, managed Postgres, and the metrics/alerting
backend. The app already emits structured logs and a health endpoint to wire
those into.
