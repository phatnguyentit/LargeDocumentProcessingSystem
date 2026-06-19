import { useEffect, useRef, useState } from "react";
import OpenSeadragon from "openseadragon";
import { getDocument, getManifest } from "./api.js";

// OpenSeadragon's DZI parser only allows jpg/jpeg/png by default and rejects our
// WebP tiles with "we don't support WEBP-based Deep Zoom Images". WebP keeps tiles
// small (docs/04) and every modern browser renders it, so allow it here.
const _fmtSupported = OpenSeadragon.imageFormatSupported;
OpenSeadragon.imageFormatSupported = (ext) =>
  (ext || "").toLowerCase() === "webp" || _fmtSupported(ext);

// Deep-zoom viewer (docs/05). OpenSeadragon fetches the .dzi, then requests ONLY
// the tiles visible at the current zoom/pan -- never the whole image or the PDF.
export default function Viewer({ docId }) {
  const [doc, setDoc] = useState(null);
  const [page, setPage] = useState(1);
  const [error, setError] = useState(null);
  const hostRef = useRef(null);
  const osdRef = useRef(null);

  // Load document summary (page count) when docId changes.
  useEffect(() => {
    if (!docId) return;
    setError(null);
    getDocument(docId).then((d) => { setDoc(d); setPage(1); }).catch((e) => setError(String(e)));
  }, [docId]);

  // (Re)open the viewer on the selected page's manifest.
  useEffect(() => {
    if (!docId || !doc || doc.status !== "ready") return;
    let cancelled = false;

    getManifest(docId, page).then((m) => {
      if (cancelled) return;
      if (!osdRef.current) {
        osdRef.current = OpenSeadragon({
          element: hostRef.current,
          prefixUrl: "https://cdn.jsdelivr.net/npm/openseadragon@4.1/build/openseadragon/images/",
          showNavigator: true,
          tileSources: m.dziUrl,
        });
      } else {
        osdRef.current.open(m.dziUrl);
      }
    }).catch((e) => setError(String(e)));

    return () => { cancelled = true; };
  }, [docId, doc, page]);

  // Dispose OSD on unmount.
  useEffect(() => () => { osdRef.current?.destroy(); osdRef.current = null; }, []);

  if (!docId) return <div className="card"><h2>2 · View</h2><p className="muted">Upload a PDF to view it.</p></div>;

  return (
    <div className="card">
      <h2>2 · View — {doc?.filename ?? docId}</h2>
      {error && <p className="err">{error}</p>}
      {doc && doc.status !== "ready" && <p className="muted">Status: {doc.status}…</p>}
      {doc?.status === "ready" && (
        <>
          <div className="pager">
            <button onClick={() => setPage((p) => Math.max(1, p - 1))} disabled={page <= 1}>‹ Prev</button>
            <span>Page {page} / {doc.pageCount}</span>
            <button onClick={() => setPage((p) => Math.min(doc.pageCount, p + 1))} disabled={page >= doc.pageCount}>Next ›</button>
          </div>
          <div ref={hostRef} className="osd" />
        </>
      )}
    </div>
  );
}
