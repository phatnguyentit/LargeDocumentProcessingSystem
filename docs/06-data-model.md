# 06 — Data Model

Postgres is the system of record for documents, pages, and processing status.
Object storage holds the bytes. Tile locations are **derived**, not enumerated.

## Schema

```sql
CREATE TYPE doc_status AS ENUM
  ('uploading', 'queued', 'processing', 'ready', 'failed');

CREATE TABLE documents (
  id            UUID PRIMARY KEY,
  user_id       UUID NOT NULL,
  filename      TEXT NOT NULL,
  size_bytes    BIGINT,
  content_type  TEXT,
  s3_bucket     TEXT NOT NULL,
  s3_key        TEXT NOT NULL,          -- originals/{id}.pdf
  upload_id     TEXT,                   -- multipart UploadId (transient)
  final_etag    TEXT,
  page_count    INT,
  status        doc_status NOT NULL DEFAULT 'uploading',
  created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
  completed_at  TIMESTAMPTZ,
  updated_at    TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE pages (
  document_id   UUID NOT NULL REFERENCES documents(id),
  page_number   INT  NOT NULL,
  width         INT  NOT NULL,          -- rasterized pixel dimensions
  height        INT  NOT NULL,
  dzi_key       TEXT NOT NULL,          -- tiles/{docId}/{page}/image.dzi
  PRIMARY KEY (document_id, page_number)
);

CREATE INDEX idx_documents_user   ON documents(user_id, created_at DESC);
CREATE INDEX idx_documents_status ON documents(status) WHERE status <> 'ready';
```

## S3 key conventions

```
originals/{docId}.pdf
tiles/{docId}/{page}/image.dzi
tiles/{docId}/{page}/image_files/{zoomLevel}/{x}_{y}.webp
```

## Why no per-tile rows
A single page can produce many tiles across zoom levels; at 7-year scale that is
hundreds of billions of rows. Tile keys are **fully derivable** from
`docId`, `page_number`, zoom level, and grid coordinates, so the read path
reconstructs any tile URL without a lookup. Store **one row per page**, not per
tile.

## Partitioning / scale
- ~51 M `documents` and ~2.5 B `pages` rows over 7 years — partition `pages` by
  `document_id` range or hash if needed.
- The hot query is "pages for a document" and "page row by (document_id,
  page_number)", both covered by the primary key.

## Idempotency
- `pages` upserts use `ON CONFLICT (document_id, page_number) DO UPDATE` so
  re-processing is safe.
- Status transitions are guarded so a retried job never regresses a `ready` doc.
