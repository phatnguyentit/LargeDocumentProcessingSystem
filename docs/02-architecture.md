# 02 — Architecture

## Components

| Component | Responsibility | Scales with |
|-----------|----------------|-------------|
| **Upload/API service** | Issue presigned URLs, handle multipart control calls, write upload metadata, serve page manifests | Request traffic (stateless) |
| **Object storage** | Store original PDFs + generated tiles | Data volume |
| **Queue** | Decouple upload from processing; deliver jobs reliably | Burst depth |
| **Processing workers** | Rasterize pages, generate deep-zoom tiles, write tiles + metadata | Queue depth |
| **Metadata DB** | System of record: documents, pages, status | Read/write QPS |
| **CDN** | Serve tiles from the edge; absorb read traffic | Read traffic (managed) |
| **Viewer (client)** | Tiled deep-zoom rendering in the browser | — |

The write path (workers) and read path (CDN + API serving) **scale and fail
independently**. A processing backlog must never slow page loads. This is the
justification for separating them into distinct services.

## Write path (slow, asynchronous)

```mermaid
flowchart TD
  A[Browser] -->|request upload URL| B[Upload API]
  A -->|multipart upload, direct| C[(Object storage)]
  C -->|upload-complete event| D[[Queue]]
  D -->|job| E[Processing workers]
  E -->|write tiles| C
  E -->|page records + status| F[(Metadata DB)]
```

Detail: `03-write-path.md`, `04-processing-pipeline.md`.

## Read path (fast, on the 2s clock)

```mermaid
flowchart TD
  A[Tiled viewer] -->|get page manifest| B[Tile API]
  B -->|tile locations| F[(Metadata DB)]
  A -->|request visible tiles| G[CDN edge cache]
  G -->|cache miss| C[(Object storage)]
```

Cache hit ≈ tens of ms. Only the first viewer of a tile pays the origin miss;
after that it is hot at the edge. Detail: `05-read-path.md`.

## End-to-end data flow (one document)

The two paths above are halves of a single lifecycle. This traces one document
from upload to render. Three invariants hold throughout: file **bytes go browser
↔ object storage directly** (the API only does control calls + manifests); **tiles
are written once at process time and read many from the edge**; and the **DB
write and the queue enqueue are atomic** (transactional outbox), so a `queued`
row always has a job.

```mermaid
sequenceDiagram
  participant B as Browser
  participant API as Upload/Tile API
  participant S3 as Object storage
  participant DB as Metadata DB
  participant Q as Queue (+DLQ)
  participant W as Processing worker
  participant CDN as CDN / tiles

  Note over B,Q: WRITE (slow, async)
  B->>API: POST /uploads {filename, size}
  API->>S3: CreateMultipartUpload (originals)
  API->>DB: insert document (status=uploading)
  API-->>B: docId, uploadId, part URLs
  B->>S3: PUT parts (direct, parallel, retried)
  S3-->>B: ETag per part
  B->>API: POST /uploads/{id}/complete {parts}
  API->>S3: CompleteMultipartUpload
  API->>DB: tx: status→queued + write outbox
  API->>Q: dispatch processing job (from outbox)

  Note over W,DB: PROCESS
  W->>Q: long-poll → receive job
  W->>DB: guard: status→processing (skip if ready)
  W->>S3: stream original → local disk
  loop each page (heartbeat-extends visibility)
    W->>W: rasterize @DPI + dzsave (bounded memory)
    W->>S3: upload .dzi + tiles → tiles/{id}/{page}/…
    W->>DB: upsert page row (w, h, dzi_key)
  end
  W->>DB: status→ready (+page_count)
  W->>Q: ack (delete message)
  Note right of Q: on failure: no ack → retries → DLQ → status=failed

  Note over B,CDN: READ (fast, <2 s)
  B->>API: GET …/pages/{n}/manifest
  API->>DB: read page row
  API-->>B: width, height, dziUrl (built from stored key)
  B->>CDN: fetch .dzi, then only visible tiles
  CDN-->>B: tiles (edge hit ≈ tens of ms, miss → origin fill)
```

Per-stage detail: write `03-write-path.md`, process `04-processing-pipeline.md`,
read `05-read-path.md`; keys and rows in `06-data-model.md`.

## Tech stack

Reference implementation targets AWS.

| Role | AWS |
|------|-----|
| Object storage | S3 |
| Direct upload grant | Presigned URL |
| Large upload | Multipart upload |
| Queue | SQS (+ DLQ) |
| Workers | ECS / EKS (autoscaled) |
| Metadata DB | RDS PostgreSQL |
| CDN | CloudFront |
| Identity | IAM role (managed creds) |
| Cold tier / archive | S3 Glacier |
| Immutability (WORM) | S3 Object Lock |

### Key libraries
- **libvips / pyvips** — memory-safe rasterization + deep-zoom tiling (critical).
- **OpenSeadragon** — client-side deep-zoom tile viewer.
- AWS SDK (boto3) — storage + queue access.

> Rule: byte transfer is browser ↔ storage directly. The API never proxies file
> payloads — only small control messages and manifests.
