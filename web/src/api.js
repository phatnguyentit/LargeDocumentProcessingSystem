// Thin client for the Upload/Tile API (docs/03 write path, docs/05 read path).
const API = import.meta.env.VITE_API_URL ?? "http://localhost:8080";

export async function initiateUpload({ filename, size, contentType, partSize }) {
  return post(`/uploads`, { filename, size, contentType, partSize });
}

export async function completeUpload(docId, parts) {
  return post(`/uploads/${docId}/complete`, { parts });
}

export async function getStatus(docId) {
  return get(`/uploads/${docId}/status`);
}

export async function getDocument(docId) {
  return get(`/documents/${docId}`);
}

export async function getManifest(docId, page) {
  return get(`/documents/${docId}/pages/${page}/manifest`);
}

async function get(path) {
  const r = await fetch(`${API}${path}`);
  if (!r.ok) throw new Error(`${path} -> ${r.status}`);
  return r.json();
}

async function post(path, body) {
  const r = await fetch(`${API}${path}`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify(body),
  });
  if (!r.ok) throw new Error(`${path} -> ${r.status}: ${await r.text()}`);
  return r.json();
}
