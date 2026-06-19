// Uploads a real file via the write path and prints the docId.
//   node upload-file.mjs <path> [api]
import { readFileSync } from "node:fs";

const path = process.argv[2];
const API = process.argv[3] ?? "http://localhost:8080";
const body = readFileSync(path);
const filename = path.split(/[\\/]/).pop();
console.log(`uploading ${filename} (${body.length} bytes) -> ${API}`);

let r = await fetch(`${API}/uploads`, {
  method: "POST", headers: { "content-type": "application/json" },
  body: JSON.stringify({ filename, size: body.length, contentType: "application/pdf" }),
});
if (!r.ok) throw new Error(`initiate ${r.status}: ${await r.text()}`);
const init = await r.json();

// Upload each part directly to S3 (here: one part for a small file).
const parts = [];
const ps = init.partSize;
for (const { partNumber, url } of init.partUrls) {
  const start = (partNumber - 1) * ps;
  const chunk = body.subarray(start, Math.min(start + ps, body.length));
  const put = await fetch(url, { method: "PUT", body: chunk });
  if (!put.ok) throw new Error(`part ${partNumber} ${put.status}: ${await put.text()}`);
  parts.push({ partNumber, eTag: put.headers.get("etag") });
}

r = await fetch(`${API}/uploads/${init.docId}/complete`, {
  method: "POST", headers: { "content-type": "application/json" },
  body: JSON.stringify({ parts }),
});
if (!r.ok) throw new Error(`complete ${r.status}: ${await r.text()}`);
console.log("complete ->", await r.json());
console.log("DOC_ID=" + init.docId);
