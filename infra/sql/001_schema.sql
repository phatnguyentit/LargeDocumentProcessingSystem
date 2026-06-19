-- Schema for the Large Document Processing System.
-- System of record for documents, pages, and processing status (docs/06-data-model.md).
-- Tile locations are DERIVED from (docId, page, zoom, x, y) -- never one row per tile.

CREATE EXTENSION IF NOT EXISTS pgcrypto;  -- gen_random_uuid()

DO $$ BEGIN
  CREATE TYPE doc_status AS ENUM
    ('uploading', 'queued', 'processing', 'ready', 'failed');
EXCEPTION WHEN duplicate_object THEN NULL; END $$;

CREATE TABLE IF NOT EXISTS documents (
  id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id       UUID NOT NULL,
  filename      TEXT NOT NULL,
  size_bytes    BIGINT,
  content_type  TEXT,
  s3_bucket     TEXT NOT NULL,
  s3_key        TEXT NOT NULL,            -- originals/{id}.pdf
  upload_id     TEXT,                     -- multipart UploadId (transient)
  final_etag    TEXT,
  page_count    INT,
  status        doc_status NOT NULL DEFAULT 'uploading',
  error         TEXT,                     -- populated when status = failed
  created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
  completed_at  TIMESTAMPTZ,
  updated_at    TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS pages (
  document_id   UUID NOT NULL REFERENCES documents(id),
  page_number   INT  NOT NULL,
  width         INT  NOT NULL,            -- rasterized pixel dimensions
  height        INT  NOT NULL,
  dzi_key       TEXT NOT NULL,            -- tiles/{docId}/{page}/image.dzi
  PRIMARY KEY (document_id, page_number)
);

CREATE INDEX IF NOT EXISTS idx_documents_user   ON documents(user_id, created_at DESC);
CREATE INDEX IF NOT EXISTS idx_documents_status ON documents(status) WHERE status <> 'ready';

-- Transactional outbox (docs/03-write-path.md "Consistency note").
-- The /complete handler writes the document update AND an outbox row in ONE
-- transaction. A dispatcher then relays outbox rows to the queue, so we never
-- end up with a row marked 'queued' but no job (or vice-versa).
CREATE TABLE IF NOT EXISTS outbox (
  id            BIGSERIAL PRIMARY KEY,
  document_id   UUID NOT NULL REFERENCES documents(id),
  payload       JSONB NOT NULL,
  created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),
  dispatched_at TIMESTAMPTZ
);

CREATE INDEX IF NOT EXISTS idx_outbox_undispatched
  ON outbox(created_at) WHERE dispatched_at IS NULL;
