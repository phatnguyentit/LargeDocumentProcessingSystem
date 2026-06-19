// Write-path smoke test: initiate -> PUT bytes direct to S3 -> complete -> status.
// Proves no bytes pass through the API (the PUT goes straight to the presigned URL).
const API = process.env.API ?? "http://localhost:5128";

const body = Buffer.from("PDF placeholder bytes for write-path test\n".repeat(50));
console.log(`file size = ${body.length} bytes`);

// 1. initiate
let r = await fetch(`${API}/uploads`, {
  method: "POST",
  headers: { "content-type": "application/json" },
  body: JSON.stringify({ filename: "test.pdf", size: body.length, contentType: "application/pdf" }),
});
if (!r.ok) throw new Error(`initiate failed ${r.status}: ${await r.text()}`);
const init = await r.json();
console.log("initiate ->", { docId: init.docId, partCount: init.partCount, parts: init.partUrls.length });

// 2. PUT the single part DIRECTLY to S3 (presigned URL), capture ETag
const put = await fetch(init.partUrls[0].url, { method: "PUT", body });
if (!put.ok) throw new Error(`part PUT failed ${put.status}: ${await put.text()}`);
const eTag = put.headers.get("etag");
console.log("part PUT -> ETag", eTag);

// 3. complete
r = await fetch(`${API}/uploads/${init.docId}/complete`, {
  method: "POST",
  headers: { "content-type": "application/json" },
  body: JSON.stringify({ parts: [{ partNumber: 1, eTag }] }),
});
if (!r.ok) throw new Error(`complete failed ${r.status}: ${await r.text()}`);
console.log("complete ->", await r.json());

// 4. status
r = await fetch(`${API}/uploads/${init.docId}/status`);
console.log("status ->", await r.json());

console.log("\nDOC_ID=" + init.docId);
