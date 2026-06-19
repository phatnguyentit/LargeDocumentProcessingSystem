# 05 — Read Path (Retrieve & Render)

Goal: render any individual page in **< 2 seconds**. Achieved by fetching only
the visible tiles from a CDN edge cache.

## Flow

```mermaid
sequenceDiagram
  participant V as Viewer (OpenSeadragon)
  participant A as Tile API
  participant D as Metadata DB
  participant G as CDN
  participant S as Object storage
  V->>A: GET page manifest (docId, page)
  A->>D: lookup page row
  D-->>A: dimensions + dzi key
  A-->>V: manifest (dzi URL, size)
  V->>G: request visible tiles
  alt cache hit
    G-->>V: tile (~tens of ms)
  else cache miss
    G->>S: fetch tile
    S-->>G: tile
    G-->>V: tile (+ cache fill)
  end
```

## Manifest endpoint

```
GET /documents/{docId}/pages/{page}/manifest
  returns: {
    page, width, height,
    dziUrl: "https://cdn.example.com/tiles/{docId}/{page}/image.dzi"
  }
```

The manifest is built from the **stored key**, not a stored URL. The viewer then
requests tiles directly from the CDN; the API is not in the tile-serving path.

## Viewer

Use **OpenSeadragon** pointed at the `.dzi`. It computes which tiles are visible
at the current zoom/pan and requests only those, with lazy loading and prefetch
of adjacent tiles. The original 2 GB PDF is **never** downloaded for viewing.

```js
OpenSeadragon({ id: "viewer", tileSources: manifest.dziUrl });
```

## Why this hits the SLA
- A page view fetches ~6 small tiles, not a whole image or PDF.
- Cache hits dominate; p95/p99 latency is governed by hits, not misses.
- The CDN absorbs ~200 tile req/s peak down to ~20 at origin.

## Authorization
Tiles are served through the CDN at high volume, so do **not** presign every
tile. Choose one:
- **Public tile bucket fronted by the CDN** — simplest, if tiles may be public.
- **CDN signed cookies / signed URLs** — for private content; the viewer gets a
  short-lived signed cookie once, then all tile requests are authorized at the
  edge.

Presigned URLs remain an **upload-side** mechanism; the read path barely uses
them. (Exception: a "download original PDF" feature would generate a fresh
presigned GET at click time — generated on demand, never stored.)

## Cold tiles (defend this in review)
If a document is unviewed for a long time and its tiles age out of cache (or the
tile bucket is archived), the first page load can exceed 2 s. Mitigations:
- Keep **tiles on standard storage**; archive only the **original PDF**.
- **Pre-warm** the CDN right after processing finishes.

## Acceptance criteria
- Opening a page renders the visible region in < 2 s on a warm cache.
- Zooming fetches only the newly visible tiles.
- No full-PDF or full-page-image download occurs during viewing.
