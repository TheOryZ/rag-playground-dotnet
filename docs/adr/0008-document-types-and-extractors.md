# ADR-0008: Document types: an extractor layer in front of the chunker

- **Status:** Accepted. Word (.docx) implemented; text PDF and images are planned, in that order.
- **Date:** 2026-12-16

## Context
All documents so far were markdown. Companies keep Word, PDF and scanned images. The question was whether other file types need a different architecture.

## Decision
No new pipeline. A small **extractor layer** turns a file into markdown-like text; everything after it (chunker, embeddings, SQL, retrieval, routing, grounding check) is unchanged.

- `IDocumentExtractor { string Extension; string Extract(string path) }` in Core. `DocumentLoader` (the former `MarkdownLoader`) loads `*.md` plus every extension that has an extractor, in stable ordinal order.
- Extractors that need a package live in Infrastructure (`DocxExtractor`, DocumentFormat.OpenXml), so Core stays free of file-format dependencies.
- The output uses `#` headings, `-` list items and `|` tables, because the chunker splits by heading path and keeps a table as one block.
- A file that cannot be read stops the load and names the file (`InvalidOperationException` with the cause kept). A half-ingested folder would be worse than a failed one.
- Office lock files (`~$x.docx`) are skipped.

### Confidentiality marker for files that cannot hold front matter
A Word file has no place for the `---` block of ADR-0005. The marker goes in a **sidecar file** next to the document: `hr/salary.docx.meta` containing the same block:

```
---
confidentiality: confidential
---
```

Fail-closed, as in ADR-0005. All of these stop the load and name the sidecar:
- a typo in the value, an unclosed block, or **no block at all** (a bare `confidentiality: confidential` would otherwise be read as "not confidential");
- a sidecar whose document does not exist (`salery.docx.meta` next to `salary.docx`): a typo in the file name must not leave the document public;
- a sidecar next to a markdown file or an unsupported file type (markdown keeps its marker in its own front matter).

## Word extraction details (`DocxExtractor`)
- Headings are recognised by the style's **built-in name** stored in the file (`heading 1`, `title`), not its id: Turkish Word writes the id `Balk1` but the name stays `heading 1`. A style based on a heading style is a heading too. A numbered heading stays a heading.
- List items (paragraph numbering or a `List ...` style) become `- ` with two spaces of indent per level. The original numbers ("1.", "a)") are not kept.
- Tables become markdown tables (first row is the header); `|` in a cell is escaped.
- **Hidden text is skipped.** A reader cannot see it, so it must not reach the model or the index (wrong information, or an instruction planted for the model). Tracked changes: deleted text is skipped, inserted text is kept.
- The file is opened read-only, macros never run (`.docm` and the old binary `.doc` are not supported), and there is a 25 MB size limit because a docx is a zip from an untrusted source.
- Not read: headers and footers, footnotes, comments, images, charts, SmartArt. Content that exists only there is invisible to the system.

## Verification
- 17 unit tests with real `.docx` files built in the tests; loader tests for extensions, sidecars, lock files and failures.
- End to end with real bge-m3 and SQL Server: question found in a Word document with its heading path (`Depot Facilities Guide > Cafeteria`), a table row found by a question, sidecar marker stored as `Confidential`, second ingest skips every unchanged chunk.
- A file produced by a different tool (`python-docx`, which uses Word's default template, so `Heading 1`, `List Bullet` and a table) was ingested and three questions (heading text, bullet list, table cell) were answered correctly. **Not verified:** files saved by Microsoft Word itself, localized Word versions beyond the style-name reasoning above, very large or damaged files beyond the error path.

## Next steps (not done)
1. **Text PDF** (PdfPig or similar): page numbers should be stored with the chunk for citations, which needs a new column and the same automatic migration as `Confidential`. Table and multi-column layout quality will be worse than Word; needs its own quality tests.
2. **Scanned PDF and images:** OCR or a vision model. Sending a page image to a hosted model is a confidentiality decision; the default should be local.
3. Deleted files are still not removed from the store (known limit of ingestion, unchanged).
