#!/bin/sh
# Provisions MinIO to mirror the S3 design (docs/07): buckets, WORM (Object Lock),
# public tiles bucket, lifecycle. Run once by the one-shot `minio-init` container.
set -e

ALIAS=local
mc alias set "$ALIAS" "$MINIO_ENDPOINT" "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" >/dev/null 2>&1 || true
until mc ls "$ALIAS" >/dev/null 2>&1; do
  echo "[minio-init] waiting for MinIO at $MINIO_ENDPOINT ..."
  mc alias set "$ALIAS" "$MINIO_ENDPOINT" "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" >/dev/null 2>&1 || true
  sleep 2
done

# Originals: Object Lock (WORM) can only be enabled at bucket creation.
mc mb --ignore-existing --with-lock "$ALIAS/originals"
mc mb --ignore-existing "$ALIAS/tiles"

# WORM: default 7-year COMPLIANCE retention on originals (cannot delete before then).
mc retention set --default COMPLIANCE 7y "$ALIAS/originals"

# Encryption at rest (needs MINIO_KMS_SECRET_KEY on the server; best-effort).
mc encrypt set sse-s3 "$ALIAS/originals" >/dev/null 2>&1 || echo "[minio-init] sse-s3 on originals skipped"
mc encrypt set sse-s3 "$ALIAS/tiles"     >/dev/null 2>&1 || echo "[minio-init] sse-s3 on tiles skipped"

# Lifecycle: auto-expire at 7 years. (Glacier-style transitions need a remote tier;
# real S3 lifecycle handles tiering in prod -- docs/07.)
mc ilm rule add --expiry-days 2557 "$ALIAS/originals" >/dev/null 2>&1 || mc ilm add --expiry-days 2557 "$ALIAS/originals" >/dev/null 2>&1 || true
mc ilm rule add --expiry-days 2557 "$ALIAS/tiles"     >/dev/null 2>&1 || mc ilm add --expiry-days 2557 "$ALIAS/tiles"     >/dev/null 2>&1 || true

# Tiles are public-read (stands in for the CDN origin).
mc anonymous set download "$ALIAS/tiles" >/dev/null 2>&1 || mc policy set download "$ALIAS/tiles" >/dev/null 2>&1 || true

echo "[minio-init] done. buckets=[originals(+lock), tiles(public)]"
