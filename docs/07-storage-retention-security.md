# 07 — Storage, Retention & Security

## Buckets / containers
- **Originals** — uploaded PDFs (`originals/{docId}.pdf`). Rarely read after
  processing; candidate for archival tiering.
- **Tiles** — generated deep-zoom tiles. Read-hot; keep on standard storage and
  front with the CDN.

(Separate buckets keep lifecycle and access policies independent.)

## Lifecycle tiering (cost)
Storage is ~7 PB over 7 years (range 5–17 PB), so tiering is mandatory.

| Data | Tier policy |
|------|-------------|
| Tiles | Standard (read-hot); never archive while documents are active |
| Originals | Standard → Infrequent Access after N days → Archive (Glacier) |
| Incomplete multipart uploads | **Abort after a few days** (orphaned parts cost money) |
| All objects | Auto-delete at **7 years** to satisfy retention bounds |

## 7-year legal retention (WORM)
- Enable **Object Lock** (S3) / **immutable blob policy** (Azure) with a
  **time-based retention** of 7 years on originals so they cannot be deleted or
  overwritten before then.
- Use **legal hold** capability for documents under active legal proceedings.
- Pair immutability with the lifecycle **delete-at-7-years** rule so storage does
  not grow unbounded past the requirement.

## Encryption
- **At rest:** server-side encryption on all buckets (SSE-KMS / Azure
  encryption with customer-managed keys where required).
- **In transit:** HTTPS/TLS for all uploads, downloads, and tile serving.

## Access control
- Application compute runs under an **IAM role / managed identity** — no
  hard-coded keys; credentials are temporary and auto-rotated.
- Browser never holds storage credentials. Upload access is granted via
  short-lived **presigned URLs**; private tile access via **CDN signed
  cookies/URLs**.
- Least privilege: the upload role can write originals; the worker role can read
  originals and write tiles; the read path only needs CDN access.

## Audit & compliance
- Enable access logging on buckets and the CDN.
- Log document lifecycle events (upload, processed, accessed, deleted) for audit.

## Acceptance criteria
- An original PDF cannot be deleted before 7 years (Object Lock verified).
- Objects are encrypted at rest; all transfers are TLS.
- No long-lived storage keys exist in application config.
- Incomplete multipart uploads are auto-aborted.
