# ADR-0009: PDF with a text layer, and page numbers in citations

- **Status:** Accepted and implemented (2026-12-17). Scanned PDFs and images are not supported.
- **Builds on:** ADR-0008 (extractor layer, sidecar marker).

## Decision
- `PdfExtractor` (Infrastructure, package `PdfPig` 0.1.16, Apache-2.0, publisher UglyToad; the package id `UglyToad.PdfPig` on nuget.org is a different, unofficial-looking listing and is not used) turns a PDF into markdown-like text. The sidecar marker, loader, chunker, embeddings and routing are unchanged.
- **Page numbers.** `Chunk.Page` (`int?`) is the page where a chunk starts. The extractor writes `\f<page>` on a line of its own before each page; the chunker reads it, never puts it in the text, and **never lets a chunk span two pages**, so a citation is exact. The page is part of the content hash (only when there is one, so markdown and Word hashes did not change), so a moved page is stored again. SQL gets `Page int NULL` through the same automatic, idempotent migration as `Confidential`; old rows have no page.
- **Citations.** The Sources list shows `ops/guide.pdf (p. 2)`, `(p. 3, 5)` for several pages close to the best match, `(s. 2)` for Turkish questions. Documents without pages show only the path, as before.

## How structure is guessed (a PDF has no headings, paragraphs or columns)
- Reading order and blocks come from PdfPig's page analysis; two columns are read left first. A block is split where font size or boldness changes, because the analysis can merge a heading with the text under it.
- Body size is the most common font size by characters. A short block at least 15 % larger is a heading (largest size = level 1); a short, fully bold, single line at body size is the lowest-level heading, only when bold text is under 30 % of the document.
- **Tables:** words are grouped into lines, a line is split into cells at gaps wider than 0.9 em, and two or more consecutive lines with at least two short cells and aligned columns become a markdown table (first row = header). Found by testing: grouping by page-analysis blocks failed on tightly spaced tables because the analysis puts a whole column into one block.
- Line-end hyphens are joined (`docu-` + `mentation`); page numbers and headers or footers that repeat on half of the pages are dropped (only in the top or bottom 8 % of the page); a sentence cut by a page break is joined onto the first page (a table is never joined to a sentence).
- A paragraph that starts with `#` is escaped so it cannot become a heading.

## Security
- Text outside the page, text under 2 pt, control characters and invisible format characters (zero-width, bidi overrides, soft hyphen) are removed. **Control characters include `\f`, so text inside a PDF cannot forge a page marker.**
- Size limit 50 MB and 500 pages; PdfPig only reads, it runs no scripts.
- **Not covered:** white text on a white background cannot be told apart from white text on a dark banner, so it is read. Invisible-render-mode text is also read, because that is how OCR'd scans store their text. Image-only content is invisible to the system.

## Behaviour on unreadable files
A PDF without any text layer stops the load with `the PDF has no readable text layer ... OCR is not supported`, naming the file. This follows ADR-0008 (a half-ingested folder is worse than a failed one), but it also means **one scanned PDF in a folder blocks the whole ingest** until it is removed or converted. The opt-in option **`ingest <folder> --skip-unreadable`** skips such files and lists them (`Skipped 1 unreadable file(s): - ops/scan.pdf: ...`); the default stays "stop". The option covers read failures only: a broken or unmatched sidecar, a malformed front matter block or any other confidentiality error still stops the ingest, because skipping is about files the system cannot read, not about confidentiality decisions. Files skipped this way that were ingested earlier stay in the store (known limit: removed or unreadable files are not deleted from the store). A mixed PDF (some pages text, some scans) is read without error and the image-only pages are silently missing.

## Verification
- 24 extractor unit tests with PDFs built by PdfPig's writer; chunker, store, migration and citation tests for pages; 4 end-to-end tests with real bge-m3 and SQL Server (heading path, page, table row, sidecar marker, second ingest skips everything, citation `(p. 2)`).
- A PDF produced by a different tool (`reportlab`, with Title/Heading styles, paragraphs, a table, a running header and a `Page n` footer on every page, a section on page 2) was ingested and three questions (paragraph, table cell, second page) were answered correctly with the right page. The first version read the table as separate paragraphs, and the second version, with a 1.2 em cell gap, found only the last two rows because that tool leaves exactly 12 pt between cells; both were fixed after this check (0.9 em), and the final table came out as a correct markdown table.
- An image-only PDF made with the same tool gave the clear error above.
- **Not verified:** PDFs from Word, Chrome, scanners with OCR, or real company documents; right-to-left or vertical text; scientific papers with equations; very large files.

## Next steps (not done)
- OCR (local first; sending page images to a hosted model is a confidentiality decision).
- Report pages that had no text inside an otherwise readable PDF.
