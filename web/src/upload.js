import { initiateUpload, completeUpload } from "./api.js";

// Resumable multipart upload (docs/03). The browser chunks the file, PUTs parts
// DIRECTLY to S3 via presigned URLs in parallel, and retries individual failed
// parts -- so a dropped connection on one part doesn't restart the whole upload.
export async function uploadFile(file, {
  onProgress = () => {},
  concurrency = 4,
  maxRetries = 3,
} = {}) {
  const init = await initiateUpload({
    filename: file.name,
    size: file.size,
    contentType: file.type || "application/pdf",
  });

  const { docId, partSize, partUrls } = init;
  const done = new Array(partUrls.length).fill(0);
  const parts = new Array(partUrls.length);
  let next = 0;

  async function worker() {
    while (next < partUrls.length) {
      const idx = next++;
      const { partNumber, url } = partUrls[idx];
      const start = (partNumber - 1) * partSize;
      const blob = file.slice(start, Math.min(start + partSize, file.size));

      const eTag = await putWithRetry(url, blob, maxRetries);
      parts[idx] = { partNumber, eTag };
      done[idx] = blob.size;
      onProgress(done.reduce((a, b) => a + b, 0), file.size);
    }
  }

  await Promise.all(Array.from({ length: Math.min(concurrency, partUrls.length) }, worker));
  await completeUpload(docId, parts);
  return docId;
}

async function putWithRetry(url, blob, maxRetries) {
  let lastErr;
  for (let attempt = 0; attempt <= maxRetries; attempt++) {
    try {
      const res = await fetch(url, { method: "PUT", body: blob });
      if (!res.ok) throw new Error(`PUT ${res.status}`);
      const eTag = res.headers.get("ETag");
      if (!eTag) throw new Error("missing ETag (check CORS ExposeHeaders)");
      return eTag;
    } catch (err) {
      lastErr = err;
      await sleep(250 * 2 ** attempt); // backoff before retrying just this part
    }
  }
  throw new Error(`part upload failed after ${maxRetries} retries: ${lastErr}`);
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
