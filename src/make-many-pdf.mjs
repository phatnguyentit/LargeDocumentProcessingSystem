// Generates a small but many-page PDF (letter size) to exercise the page loop.
//   node make-many-pdf.mjs <out> <pageCount>
import { writeFileSync } from "node:fs";

const out = process.argv[2] ?? "many.pdf";
const pageCount = parseInt(process.argv[3] ?? "40", 10);

const objects = [];
const add = (body) => { objects.push(body); return objects.length; };

const catalog = add(null);
const pagesObj = add(null);
const font = add(null);

const kids = [];
for (let p = 1; p <= pageCount; p++) {
  const content = `BT /F1 36 Tf 72 700 Td (Page ${p} of ${pageCount}) Tj ET`;
  const contentObj = add(`<< /Length ${content.length} >>\nstream\n${content}\nendstream`);
  const pageObj = add(
    `<< /Type /Page /Parent ${pagesObj} 0 R /MediaBox [0 0 612 792] ` +
    `/Contents ${contentObj} 0 R /Resources << /Font << /F1 ${font} 0 R >> >> >>`);
  kids.push(`${pageObj} 0 R`);
}

objects[catalog - 1] = `<< /Type /Catalog /Pages ${pagesObj} 0 R >>`;
objects[pagesObj - 1] = `<< /Type /Pages /Kids [${kids.join(" ")}] /Count ${pageCount} >>`;
objects[font - 1] = `<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>`;

let pdf = "%PDF-1.4\n";
const offsets = [];
objects.forEach((body, i) => {
  offsets[i] = Buffer.byteLength(pdf, "latin1");
  pdf += `${i + 1} 0 obj\n${body}\nendobj\n`;
});
const xrefStart = Buffer.byteLength(pdf, "latin1");
pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n`;
offsets.forEach((off) => { pdf += `${String(off).padStart(10, "0")} 00000 n \n`; });
pdf += `trailer\n<< /Size ${objects.length + 1} /Root ${catalog} 0 R >>\nstartxref\n${xrefStart}\n%%EOF\n`;

writeFileSync(out, Buffer.from(pdf, "latin1"));
console.log(`wrote ${out} (${Buffer.byteLength(pdf, "latin1")} bytes, ${pageCount} pages)`);
