# Large Document Processing System — Design & Implementation Spec

A system that stores, processes, and serves large construction-plan PDFs
(5 MB – 2 GB+) at scale, rendering any individual page in a browser in under
2 seconds.

## The one constraint that shapes everything

A 2 GB PDF cannot be downloaded and rendered in a browser in under 2 seconds.
So the system is split into two paths:

- **Write path (slow):** upload a PDF once, then asynchronously pre-process it
  into page-addressable deep-zoom tiles.
- **Read path (fast):** serve only the tiles visible at the current zoom level
  from a CDN edge cache.

Reads outnumber writes ~360:1, which is what justifies this split and the CDN.

## How to use these docs

Each file is a focused spec. Build in the order below; each phase has acceptance
criteria in `08-implementation-plan.md`.

| File | Purpose |
|------|---------|
| `01-overview.md` | Problem, requirements, scale numbers, high-level architecture |
| `02-architecture.md` | Components, the two paths, data flow, tech stack (AWS + Azure) |
| `03-write-path.md` | Upload API: presigned multipart upload + DB writes |
| `04-processing-pipeline.md` | Worker: rasterize + deep-zoom tile + upload + metadata |
| `05-read-path.md` | Viewer, page manifest, tile serving via CDN |
| `06-data-model.md` | Postgres schema + S3 key conventions |
| `07-storage-retention-security.md` | Tiering, WORM, encryption, 7-year lifecycle |
| `08-implementation-plan.md` | Phased build order, dependencies, acceptance criteria |

## Build order (summary)

1. **Foundations** — provision storage + DB, apply schema (`06`, `07`).
2. **Write path** — upload API with presigned multipart, status tracking (`03`).
3. **Processing pipeline** — queue + tiling worker (`04`).
4. **Read path** — manifest endpoint + CDN + OpenSeadragon viewer (`05`).
5. **Hardening** — retention policies, autoscaling, observability, failure modes.

## Non-negotiable design rules

- Large file bytes go **browser ↔ S3 directly** via presigned URLs; they never
  pass through application servers.
- Tiles are **pre-rendered** at upload time, never on demand, so reads stay fast.
- Tile S3 keys are **deterministic** (`tiles/{docId}/{page}/...`); do **not**
  store one DB row per tile.
- Credentials never reach the client; the client gets short-lived presigned URLs.
