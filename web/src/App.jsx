import { useState } from "react";
import Uploader from "./Uploader.jsx";
import Viewer from "./Viewer.jsx";

export default function App() {
  const [docId, setDocId] = useState(null);
  const [manual, setManual] = useState("");

  return (
    <div className="app">
      <header>
        <h1>Large Document Processing</h1>
        <p className="muted">Upload a construction-plan PDF, then deep-zoom any page — only visible tiles are fetched.</p>
      </header>

      <Uploader onReady={setDocId} />

      <div className="card">
        <h2>Open an existing doc</h2>
        <input value={manual} onChange={(e) => setManual(e.target.value)} placeholder="paste docId…" style={{ width: "22rem" }} />
        <button onClick={() => setDocId(manual.trim())} disabled={!manual.trim()}>Open</button>
      </div>

      <Viewer docId={docId} />
    </div>
  );
}
