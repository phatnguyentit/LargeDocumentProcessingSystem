# 03 — Write Path (Upload)

Goal: accept files up to 2 GB+ reliably, with bytes going **browser → storage
directly** and the API handling only control calls + metadata.

## Upload mechanism

Use **multipart upload** with **presigned URLs**. The browser chunks the file
(16–32 MB parts → 64–128 parts for 2 GB), uploads parts in parallel, and retries
individual failed parts. Control calls (`CreateMultipartUpload`,
`CompleteMultipartUpload`) are made by the API with its IAM role; per-part PUT
URLs are presigned by the API and used by the browser.

## API endpoints

```
POST /uploads
  body: { filename, size, contentType }
  action: CreateMultipartUpload on storage; insert upload-session row
  returns: { docId, uploadId, partUrls: [{ partNumber, url }, ...] }
  # partUrls may be issued in batches rather than all at once.

POST /uploads/{docId}/complete
  body: { parts: [{ partNumber, eTag }, ...] }
  action: CompleteMultipartUpload on storage; update row; enqueue processing job
  returns: { docId, status: "queued" }

GET /uploads/{docId}/status
  returns: { docId, status }   # uploading | queued | processing | ready | failed
```

## Sequence

```mermaid
sequenceDiagram
  participant B as Browser
  participant A as Upload API
  participant S as Object storage
  participant D as Metadata DB
  B->>A: start upload (name, size)
  A->>S: CreateMultipartUpload
  S-->>A: UploadId
  A->>D: store upload session
  A-->>B: UploadId + part URLs
  loop each part (parallel, resumable)
    B->>S: PUT part
    S-->>B: ETag
  end
  B->>A: complete + {part, ETag} list
  A->>S: CompleteMultipartUpload
  S-->>A: final ETag
  A->>D: update record + enqueue job
  A-->>B: upload complete
```

## What the API stores in the DB

**On initiate** (upload session): `docId`, `userId`, bucket + object key,
`uploadId`, filename, size, contentType, `status = uploading`.

**On complete**: `status = uploading → queued`, final object `eTag`,
`completedAt`; then enqueue the processing job.

## What NOT to store
- **Presigned URLs** — they are short-lived and regenerated on demand from
  bucket + key. Storing them spreads a bearer token and they go stale fast.
- Store the **inputs** (bucket, key, uploadId, part ETags), not the URLs.

## Consistency note
Writing `status = queued` and enqueuing the job touch two systems (DB + queue).
To avoid a row marked `queued` with no running job, use the **transactional
outbox** pattern, or make the pipeline idempotent and reconcile orphaned
`queued` rows on a periodic sweep.

## Acceptance criteria
- A 2 GB file uploads successfully with a dropped-connection retry on one part.
- No file bytes pass through the API service.
- DB shows the two writes (session, completion) with correct status transitions.
