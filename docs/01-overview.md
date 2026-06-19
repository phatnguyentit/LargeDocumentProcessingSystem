# 01 — Overview

## Problem

Users upload and retrieve large construction-plan PDFs (5 MB – 2 GB+). The system
must store, retrieve, and serve these at scale, with fast per-page rendering.

## Requirements

### Functional
- Upload PDF document sets (single files up to 2 GB+).
- Process uploaded documents into render-ready, page-addressable form.
- Retrieve and render any individual page in a browser.
- Support deep zoom into pages (construction plans are large-format drawings;
  users zoom to read dimensions and callouts).

### Non-functional
- **Latency:** render any individual page in **< 2 seconds** (the dominant constraint).
- **Scale:** 50,000 active users; peak ~2,000 document sets/hour uploaded.
- **Retention:** keep all documents for **7 years** (legal requirement).
- **Durability & security:** documents must not be lost; access controlled;
  retention enforced.

## The dominant constraint

A 2 GB PDF cannot be downloaded and rendered in under 2 seconds. This forces a
**pre-processing** architecture: at upload time, each page is rasterized and
sliced into a deep-zoom tile pyramid. At read time the browser fetches only the
handful of tiles visible at the current zoom level, from a CDN. See
`02-architecture.md`.

## Scale & capacity (assumptions stated explicitly)

Assumed: 50k MAU → ~10k DAU; average set ~100 MB, ~50 pages; ~20k sets/day;
~60 page-views/user/day; ~6 tiles/view at ~50 KB each.

| Dimension | Estimate | Derivation | Implication |
|-----------|----------|------------|-------------|
| Uploads (peak) | ~0.55 /s | ~2k sets/hr peak ÷ 3,600 s (= 20k/day avg with ~2.4× peak) | Upload-tier QPS is trivial; payload size is the challenge |
| API control QPS | ~3 /s | Rough order-of-magnitude: ~0.55 uploads/s × a few control calls each (initiate + complete + sparse status polls). **Excludes** manifest reads (counted under page-views) and assumes status is not aggressively polled | API only handles control calls, not bytes |
| Ingest bandwidth (peak) | ~55 MB/s | ~0.55 uploads/s × ~100 MB/set | Flows direct to object storage |
| Storage/day | ~2 TB | 20k sets/day × ~100 MB/set (originals only) | — |
| Storage 7yr + tiles | **~7 PB** (range 5–17 PB) | ~2 TB/day × 365 × 7 yr ≈ 5 PB originals, + tiles (~0.5–2×) | Tiering is mandatory |
| Page-views (peak) | ~35 /s | 10k DAU × 60 views/day ÷ 86,400 s ≈ 7/s avg, × ~5 peak | — |
| Tile requests (peak) | ~200 /s | ~35 page-views/s × ~6 tiles/view | Absorbed by CDN to ~20 /s at origin |
| Read : write ratio | **~360 : 1** | ~200 tile req/s ÷ ~0.55 uploads/s (peak QPS) | Justifies CDN + pre-rendering |
| Workers (peak) | ~33 | Little's law: ~0.55 sets/s × ~60 s tiling/set (~1 s/page × 50 pages) | Autoscale on queue depth |

The two dominant dimensions are **storage volume** and **read-side tile QPS**.

## High-level architecture

```mermaid
flowchart LR
  Browser -->|1. presigned URL| API
  Browser -->|2. upload direct| Storage[(Object storage)]
  Storage -->|3. event| Queue[[Queue]]
  Queue -->|4. job| Workers
  Workers -->|5. tiles| Storage
  Workers -->|6. metadata| DB[(Metadata DB)]
  Browser -->|7. tiles| CDN
  CDN -->|miss| Storage
  Browser -->|manifest| API
  API --> DB
```
