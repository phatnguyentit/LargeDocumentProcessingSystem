# 04 — Processing Pipeline (the heart)

The worker turns an uploaded PDF into deep-zoom tiles. This is where the 2 GB vs.
2 s tension is resolved: huge pages become small tiles, without exhausting worker
memory.

## Why memory is the central concern

A 300-DPI E-size sheet (34"×44") is ~135 megapixels (~540 MB uncompressed). You
cannot hold many of these in RAM. **Use libvips**, which streams the image in
strips and builds the pyramid with a near-constant, small memory footprint.
ImageMagick / Pillow would materialize the full image and OOM.

## Worker lifecycle

1. **Pull job** from the queue (`docId`, S3 key). Long-poll; set a visibility
   timeout long enough for big files (or heartbeat-extend it).
2. **Guard idempotency:** if `status == ready`, ack and return. Else set
   `status = processing`.
3. **Stream PDF** from storage to local ephemeral disk (never into RAM).
4. **Per page:** rasterize at target DPI and write a deep-zoom pyramid.
5. **Upload** tiles + `.dzi` to storage under a deterministic prefix.
6. **Write metadata** (page rows, dimensions) to the DB.
7. **Finalize:** set `status = ready`; optionally pre-warm the CDN.
8. **Ack** the message and delete local temp. On error, do **not** ack — let it
   retry; after max attempts it goes to the **DLQ**.

## Core operation (pyvips)

```python
# rasterize page N at DPI, streaming (low memory)
image = pyvips.Image.new_from_file(f"{pdf_path}[page={n},dpi={DPI}]",
                                   access="sequential")
# write the whole deep-zoom pyramid in one streaming pass
image.dzsave(out_base, layout="dz", tile_size=256, overlap=1,
             suffix=".webp[Q=80]")
```

`dzsave` emits Deep Zoom (DZI): a `.dzi` descriptor + tiles at every zoom level.
OpenSeadragon consumes DZI natively (see `05-read-path.md`).

## S3 key conventions (deterministic — no row-per-tile)

```
originals/{docId}.pdf
tiles/{docId}/{page}/image.dzi
tiles/{docId}/{page}/image_files/{zoomLevel}/{x}_{y}.webp
```

Because keys are derivable from `docId`, `page`, zoom, and grid position, the DB
stores **per-page** rows only — never one row per tile (which would be hundreds
of billions of rows at 7-year scale).

## Configuration knobs
- `RENDER_DPI` — detail vs. cost/storage. 300 is a reasonable default for plans.
- `TILE_SIZE` 256, `OVERLAP` 1 (seamless in OpenSeadragon).
- Tile format WebP/AVIF to keep payloads small (~50 KB/tile).

## Scaling & robustness
- Pages are independent → process across CPU cores, or fan each page out as its
  own sub-job so a 500-page set does not monopolize one worker.
- Autoscale the worker pool on **queue depth** (~33 concurrent at peak).
- Idempotency via deterministic keys + `ON CONFLICT` upserts + status guard.
- Lifecycle rule: abort incomplete multipart uploads after N days (cost leak).

## Acceptance criteria
- A multi-page PDF (including one large-format sheet) produces a complete tile
  pyramid in storage and `pages` rows in the DB.
- Worker memory stays bounded regardless of page size.
- Re-running the same job is safe (no duplicates, no corruption).
