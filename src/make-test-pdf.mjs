// Generates a minimal valid multi-page PDF with correct xref offsets.
// Page 1: US Letter (612x792 pt). Page 2: E-size large-format (2448x3168 pt =
// 34"x44"), which at 300 DPI rasterizes to ~10200x13200 px (~135 MP) -- the
// "large-format sheet" the worker must tile without exhausting RAM (docs/04).
import { writeFileSync } from "node:fs";

const objects = [];
const add = (body) => { objects.push(body); return objects.length; }; // returns obj number

const catalog = add(null); // placeholder index 1
const pagesObj = add(null); // 2
const page1 = add(null);    // 3
const c1 = add(null);       // 4
const page2 = add(null);    // 5
const c2 = add(null);       // 6
const font = add(null);     // 7

const content1 = `BT /F1 36 Tf 72 700 Td (Page 1 - US Letter) Tj ET`;
const content2 = `BT /F1 120 Tf 200 2800 Td (Page 2 - E-size large format) Tj ET`;

objects[catalog - 1] = `<< /Type /Catalog /Pages ${pagesObj} 0 R >>`;
objects[pagesObj - 1] = `<< /Type /Pages /Kids [${page1} 0 R ${page2} 0 R] /Count 2 >>`;
objects[page1 - 1] = `<< /Type /Page /Parent ${pagesObj} 0 R /MediaBox [0 0 612 792] /Contents ${c1} 0 R /Resources << /Font << /F1 ${font} 0 R >> >> >>`;
objects[c1 - 1] = `<< /Length ${content1.length} >>\nstream\n${content1}\nendstream`;
objects[page2 - 1] = `<< /Type /Page /Parent ${pagesObj} 0 R /MediaBox [0 0 2448 3168] /Contents ${c2} 0 R /Resources << /Font << /F1 ${font} 0 R >> >> >>`;
objects[c2 - 1] = `<< /Length ${content2.length} >>\nstream\n${content2}\nendstream`;
objects[font - 1] = `<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>`;

let pdf = "%PDF-1.4\n";
const offsets = [];
objects.forEach((body, i) => {
  offsets[i] = Buffer.byteLength(pdf, "latin1");
  pdf += `${i + 1} 0 obj\n${body}\nendobj\n`;
});

const xrefStart = Buffer.byteLength(pdf, "latin1");
pdf += `xref\n0 ${objects.length + 1}\n`;
pdf += `0000000000 65535 f \n`;
offsets.forEach((off) => { pdf += `${String(off).padStart(10, "0")} 00000 n \n`; });
pdf += `trailer\n<< /Size ${objects.length + 1} /Root ${catalog} 0 R >>\n`;
pdf += `startxref\n${xrefStart}\n%%EOF\n`;

const out = process.argv[2] ?? "test.pdf";
writeFileSync(out, Buffer.from(pdf, "latin1"));
console.log(`wrote ${out} (${Buffer.byteLength(pdf, "latin1")} bytes, 2 pages)`);
