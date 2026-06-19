import { useState, useRef } from "react";
import { uploadFile } from "./upload.js";
import { getStatus } from "./api.js";

// Upload a PDF, then poll status until it's "ready" (or "failed").
export default function Uploader({ onReady }) {
  const [phase, setPhase] = useState("idle"); // idle|uploading|processing|ready|failed
  const [pct, setPct] = useState(0);
  const [docId, setDocId] = useState(null);
  const [error, setError] = useState(null);
  const fileRef = useRef(null);

  async function handleUpload() {
    const file = fileRef.current?.files?.[0];
    if (!file) return;
    setError(null);
    setPhase("uploading");
    setPct(0);
    try {
      const id = await uploadFile(file, {
        onProgress: (sent, total) => setPct(Math.round((sent / total) * 100)),
      });
      setDocId(id);
      setPhase("processing");
      await pollUntilDone(id);
    } catch (e) {
      setError(String(e));
      setPhase("failed");
    }
  }

  async function pollUntilDone(id) {
    for (;;) {
      const s = await getStatus(id);
      if (s.status === "ready") {
        setPhase("ready");
        onReady?.(id);
        return;
      }
      if (s.status === "failed") {
        setError(s.error || "processing failed");
        setPhase("failed");
        return;
      }
      await new Promise((r) => setTimeout(r, 1500));
    }
  }

  const busy = phase === "uploading" || phase === "processing";

  return (
    <div className="card">
      <h2>1 · Upload a PDF</h2>
      <input ref={fileRef} type="file" accept="application/pdf" disabled={busy} />
      <button onClick={handleUpload} disabled={busy}>
        Upload
      </button>

      {phase === "uploading" && <Progress label={`Uploading ${pct}%`} pct={pct} />}
      {phase === "processing" && <p className="muted">⏳ Processing (rasterizing &amp; tiling)…</p>}
      {phase === "ready" && <p className="ok">✅ Ready — doc {docId}</p>}
      {phase === "failed" && <p className="err">❌ {error}</p>}
    </div>
  );
}

function Progress({ label, pct }) {
  return (
    <div className="progress">
      <div className="bar" style={{ width: `${pct}%` }} />
      <span>{label}</span>
    </div>
  );
}
