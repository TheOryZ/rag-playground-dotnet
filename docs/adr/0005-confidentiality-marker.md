# ADR-0005: Confidentiality is a property of the document, not of its folder

Status: accepted (2026-12-16)

## Context
Routing (ADR-0003) must never send confidential text to the hosted model. It first treated a whole category (`hr`) as confidential. Reviewing the five HR documents showed that none contains personal data: they are policies (leave, working hours, expenses, onboarding, remote work). "HR" is a topic, "confidential" is a sensitivity. The category rule kept harmless policies local, where the 3B model refuses many questions, and it still would not catch a confidential document stored in another folder.

## Decision
- A markdown document can start with a front matter block `confidentiality: confidential` (or `internal`, the default). The loader reads and removes it, the chunker copies it to every chunk, SQL stores it in `Chunks.Confidential` (existing tables get the column automatically; old rows count as internal until ingested again).
- The marker is part of the chunk hash for confidential chunks, so changing only the marker stores the chunks again; internal chunks hash exactly as before and are not embedded again.
- **Fail closed on typos:** an unknown value, an unclosed block, a line without `:` or a duplicated key raises an error that names the file. Ingestion stops rather than guessing.
- `ModelRouter` treats a chunk as confidential if its marker is set, or (extra safety net) its category or source is in `Routing:ConfidentialCategories` / `Routing:ConfidentialSources`, which are now empty by default.
- The dataset gets two confidential synthetic documents (`hr/salary-bands.md`, `hr/disciplinary-case-log.md`) and the five policy documents stay internal.

## Verification
Unit tests for the parser, loader, chunker, store (round trip and migration from the old schema) and router. End-to-end tests use the real retrieval with fake chat models: five salary/bonus/disciplinary questions in English and Turkish route `SENSITIVE_LOCAL` with zero hosted calls, and for all 16 golden questions no confidential text or source path is in the messages the hosted model receives.

## Consequences and limits
- (+) The owner of a document decides; the rule survives folder moves.
- (+) The five policy documents can now go to the hosted model (the Turkish leave and rest questions that the local model refuses can be answered by Gemini).
- (-) A new confidential document without the marker is treated as internal. The marker must be added by whoever writes the document; there is no automatic detection of personal data.
- (-) The front matter is not part of the embedded text, so a question about "who may read this document" cannot find it.

## Update (2026-12-18)
Uploads through the web admin page now pass a review gate that scans for sensitive content and asks a human before storing, see [ADR-0011](0011-web-ui-and-review-workflow.md). The marker is still the rule; the scan is a safety net with false alarms and misses.
