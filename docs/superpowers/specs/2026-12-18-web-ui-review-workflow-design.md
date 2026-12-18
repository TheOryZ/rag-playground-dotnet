# Web UI with a document review workflow (MAF) — design

- **Status:** Approved by Kadir (2026-12-18). Plan: `docs/superpowers/plans/2026-12-18-web-ui-review-workflow.md`.
- **Owner:** Kadir Turan. Builder: Claude.
- **Related:** [ADR-0005](../../adr/0005-confidentiality-marker.md), [ADR-0008](../../adr/0008-document-types-and-extractors.md), [ADR-0010](../../adr/0010-sales-agent.md).

## Intent and why
Two goals, in this order:
1. **A small web front door** to the playground: a chat page and an authorised admin page where a file can be uploaded and embedded.
2. **Try a Microsoft Agent Framework (MAF) workflow for real** (branching, human approval, checkpoint). Kadir's article says these were "not tried yet"; the project continues after publication and this is the first of them.

The workflow solves a real gap: confidentiality depends on the document owner adding a marker (ADR-0005: "no automatic detection of personal data"). A web upload makes that gap easier to hit, so the upload goes through a **review gate**: the document is scanned by code, and if it looks sensitive but is not marked, a human decides before it is stored.

## Goals
- Chat page: ask a question, see the answer, the sources, the route line (`[local|hosted: REASON]`) and `[tool]` lines. Same behaviour as the CLI `ask` (reuses `QuestionService`).
- Admin page (password): upload `md`, `docx`, `pdf`; see the scan result; approve or reject pending reviews; documents that pass are embedded and searchable.
- Review gate as a MAF workflow with a `RequestPort` for the human decision and a **persisted checkpoint**, so a pending review survives a server restart.
- Measured: how many of the 26 dataset documents the scanner flags, and which flags are false alarms (reported, not hidden).

## Non-goals
- Not for use beyond `localhost`. No internet exposure, no multi-user accounts, no roles.
- No model-based classification of sensitivity (personal data is not sent to any model for scanning).
- No document deletion/editing UI, no re-ingest UI, no chat history/memory (each question independent, as today).
- No front-end framework or build chain.

## Anti-goals (a failure even if it "works")
- A document that looks sensitive being stored without a human decision.
- The admin password, session token or any key appearing in the repository, logs, URLs or output.
- An uploaded file name reaching the file system path unchanged (path traversal), or an uploaded file ending up in the committed dataset.
- Claiming the scanner is a confidentiality control. It is a safety net; the marker stays the rule.

## Constraints
- Local only: Kestrel binds to `127.0.0.1`; requests whose `Host` is not `localhost`/`127.0.0.1` are rejected.
- Public repo: synthetic data only; uploads live in a git-ignored folder.
- Admin password from `RAG_Admin__Password` (environment). **Not set → admin endpoints answer 503 and the page says so** (fail closed). Never printed.
- Existing decisions stand: local model stays `llama3.2:3b`; routing and confidentiality rules unchanged; MAF package versions verified on nuget.org before adding (`Microsoft.Agents.AI.Workflows`: owners, licence, 1.29.0 stable listed — to be re-checked when added).
- Test first; the existing suite stays green.

## Approaches considered
**How the workflow keeps its state while waiting for a human** (the one real architecture choice; the user's pick is A):
- **A. MAF checkpoint + `RequestPort`, stored in files (chosen).** Upload starts the workflow; if the scan is suspicious it emits a request and stops; the pending request is in the checkpoint; the admin page lists pending reviews; the decision resumes the workflow from the checkpoint. Tests the real MAF features; survives restarts. Risk: the checkpoint storage API is not yet tried. **Task 0 is a characterization test** (as in the sales agent): start, pause on a `RequestPort`, restore from a file-based checkpoint in a new workflow instance, answer, finish.
- **B. In-memory only.** Simplest; pending reviews lost on restart; checkpoint not tried. **Fallback** if the characterization test shows A is not practical; the reason would go into the ADR.
- **C. Own SQL `PendingReviews` table, two-step run.** Robust, but does not use `RequestPort`, so it would not test the article's promise.

**What the workflow covers:** only the gate (read, scan, decide, apply), and the existing `IngestionService` runs unchanged as the last step. Rewriting the whole ingestion as a workflow was rejected (risk without benefit); model-assisted classification was deferred (needs sending sensitive text to a model).

**UI technology (my call):** ASP.NET Core minimal API plus static HTML and vanilla JavaScript. No Node. Blazor would also work and is more than this needs.

## Design

### Slices (sequential; each ends with tests and a push decision by Kadir)
1. **S1 Web host and chat.** New project `src/RagPlayground.Web` (references Infrastructure, uses `AddRagPlayground`). `POST /api/ask` → `{answer, grounded, sources, route, toolLines}`. Static page `wwwroot/index.html`. Binds to 127.0.0.1, Host check.
2. **S2 Admin: login and upload.** `POST /api/admin/login` (password, constant-time compare, in-memory random session token in an `HttpOnly; SameSite=Strict` cookie), POST endpoints also require a custom header (CSRF). `POST /api/admin/documents` (multipart): extension allow-list (`.md`, `.docx`, `.pdf`), size limit (configurable, default 10 MB), stored under a server-generated name in `uploads/` (git-ignored), original name kept only as a display label. Until S3 exists the upload only **stages** the file (no embedding), so nothing unreviewed is ever stored. S2 and S3 are therefore pushed together; S1 can be pushed alone.
3. **S3 Review workflow.** MAF workflow `DocumentReview` replaces the plain gate.

### Review workflow (S3)
Executors: `ReadAndScan` (code: extract text with the existing extractors, run the scanner) → branch: **clean** → `Apply`; **suspicious** → `RequestReview` (`RequestPort`, payload: label, flagged signals with short excerpts) → decision → `Apply` / `Reject`.
- Decisions: **mark confidential** (writes the marker: front matter for `.md`, sidecar `.meta` for other types, per ADR-0005/0008), **store as is** (explicit human decision, recorded), **reject** (staged file deleted).
- `Apply` runs the existing `IngestionService` for the uploaded document(s) and reports chunks stored.
- A scan or read failure holds the document (fail closed); it is never stored on error.
- Non-interactive/automated callers: a suspicious document is never auto-approved; it stays pending.
- Checkpoints are stored under `uploads/.checkpoints/` (git-ignored).

### Scanner (rule-based, no model)
Signals, each with a name and an excerpt for the human: national ID number (11 digits with the TR checksum), IBAN (mod-97 checksum), salary/bonus wording near a currency amount (EN and TR), disciplinary/termination wording (EN and TR), personal e-mail/phone patterns. Any signal → suspicious. A document already marked `confidential` is clean for the gate (the owner decided). Rules are calibrated on **synthetic** data only, and the measurement (flags on the 26 dataset documents, with the two confidential ones temporarily treated as unmarked) is written to `docs/experiments/review-scanner.md`, including false alarms and misses. The scanner does not replace the marker.

### Admin API additions (S3)
`GET /api/admin/reviews` (pending list), `POST /api/admin/reviews/{id}/decision` (`confidential` | `asIs` | `reject`). Review ids are server-generated, unguessable GUIDs.

## What is left to the builder
- Exact checkpoint storage type and file layout (decided after Task 0).
- Source path of uploaded documents must not collide with the dataset (for example prefix `uploads/`); the builder picks the mechanism and tests it.
- For `.md` uploads that already carry a front matter block, how to merge the marker without breaking the strict parser (ADR-0005 fail-closed on duplicates).
- Page layout and wording (English UI strings; Turkish answers come from the model as today).
- Exact scanner patterns beyond the signal list above, within the rule "false alarms are acceptable, silent misses of the dataset's confidential documents are not".

## Risks and known unknowns
- Checkpoint API is unverified (Task 0). Fallback B.
- The scanner will have false alarms and misses; the measurement and the human gate are the answer, not a promise of detection.
- Single local admin password is the whole authorisation model; fine for localhost, not for anything else (stated in the ADR).
- Web layer adds a new project and a new attack surface (upload); covered by tests for traversal, extension, size, missing password, wrong password, missing CSRF header, wrong Host.
