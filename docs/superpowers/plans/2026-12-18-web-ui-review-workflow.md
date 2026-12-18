# Web UI and Document Review Workflow Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A localhost web app (chat page + password-protected admin page) where an uploaded document passes a MAF review workflow (rule-based scan, human approval through a `RequestPort`, persisted checkpoint) before it is embedded.

**Architecture:** New project `src/RagPlayground.Web` (ASP.NET Core minimal API + static HTML/JS) on top of `AddRagPlayground`. Core gets a pure `SensitivityScanner`. Infrastructure gets upload staging, a marker writer and the MAF workflow `DocumentReview` whose last step runs the existing `IngestionService` unchanged. Task 0 characterizes the unverified MAF Workflows/checkpoint API first; if A is impractical the plan falls back to B (in-memory pending state) by ruling.

**Tech Stack:** .NET 10, ASP.NET Core minimal API, `Microsoft.Agents.AI.Workflows` (version verified on nuget.org in Task 0), xUnit, `Microsoft.AspNetCore.Mvc.Testing` (version verified when added), vanilla HTML/JS.

**Spec:** `docs/superpowers/specs/2026-12-18-web-ui-review-workflow-design.md` (approved).

## Global Constraints
- Server binds only to `127.0.0.1`; requests whose `Host` is not `localhost` or `127.0.0.1` get 400.
- Admin password only from `RAG_Admin__Password` (config key `Admin:Password`). Not set → every `/api/admin/*` endpoint answers 503. The password, session token and any key never appear in the repo, logs, URLs or output.
- Uploads: allow-list `.md`, `.docx`, `.pdf`; limit `Web:MaxUploadBytes` (default 10485760); server-generated file names; original name kept only as a sanitized display label; all upload data under `uploads/` (add to `.gitignore`).
- Uploaded documents are ingested with source path prefix `uploads/` (a dataset document never has that prefix).
- The scanner never calls a model; sensitive text is never sent anywhere. Excerpts shown to the admin mask digits of ID numbers and IBANs (keep the last 2 characters).
- Existing behaviour stays: routing, confidentiality (ADR-0005/0008), `QuestionService`, CLI. Full suite stays green. Never push; Kadir decides.
- Test first (watch each test fail). Windows quirk: after many Ollama calls socket exhaustion can flake; unload models (`keep_alive: 0` for bge-m3, llama3.2:3b, nomic-embed-text), wait ~20 s, rerun the failing subset.
- Commit trailers: `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>` and `Claude-Session: https://claude.ai/code/session_01TswSRbjBZJ5tohM8bfRzQV`.
- Test command base: `dotnet test tests/RagPlayground.Tests --filter "FullyQualifiedName~<Class>"`.

## Review Focus
Failure modes the spec implies but the tests below might not exercise by themselves; each has a test in the task named in brackets.
1. A suspicious document must never be stored without an explicit decision, including when the checkpoint file is missing/corrupt or the server restarts [Task 5].
2. A confidential document that is already marked (front matter / sidecar) must not be re-asked or downgraded; `StoreAsIs` on an already confidential one must not remove the marker [Task 4, 5].
3. Upload name tricks: `..\x.md`, absolute paths, a name with a double extension (`a.md.exe`), an empty name, a very long name, reserved Windows names (`CON.md`) [Task 3].
4. Admin endpoints without password configured, with a wrong password, without the CSRF header, with a foreign `Host`, and after cookie loss all fail closed [Task 7, 8].
5. A `.docx`/`.pdf` that cannot be read (taranmış/bozuk) is held with a reason, never stored, never crashes the request [Task 5, 8].

---

### Task 0: Characterize the MAF Workflows API and decide A or B
**Files:**
- Modify: `src/RagPlayground.Infrastructure/RagPlayground.Infrastructure.csproj` (add package)
- Create: `tests/RagPlayground.Tests/Workflows/WorkflowCharacterizationTests.cs`
- Create: `docs/superpowers/plans/2026-12-18-web-ui-review-workflow-task0-findings.md` (verified API names, decision A or B)

**Interfaces:** Produces the verified names for: executor base class and handler, edge/branch methods of `WorkflowBuilder`, `RequestPort` creation and wiring, the run/stream entry points, how a `RequestInfoEvent` payload is read and answered, `CheckpointManager` creation including **a file-backed or custom store** and how to resume with pending requests re-emitted. Later tasks use only what this file records.

- [ ] **Step 1:** Verify the package on nuget.org (owners Microsoft/MicrosoftAgentFramework, licence MIT, version 1.29.0 stable listed) and add `Microsoft.Agents.AI.Workflows` 1.29.0 to Infrastructure. Run `dotnet list package --vulnerable --include-transitive`; expected: no findings. Docs (read-only hints, unverified): `Executor<TIn,TOut>.HandleAsync(msg, IWorkflowContext, ct)`, `CheckpointManager.CreateInMemory()`, `InProcessExecution.RunStreamingAsync(workflow, input, checkpointManager)`, `StreamingRun.WatchStreamAsync()`, `ResumeStreamingAsync(workflow, checkpointInfo, checkpointManager)`, `RequestPort`, `RequestInfoEvent`. Read the Learn pages "requests and responses" and the HITL page and inspect the package's public types (reflection or the XML docs) to fill gaps.
- [ ] **Step 2: Write failing characterization tests** (names fixed): `Branching_RoutesByCondition` (clean string → one executor, "SSN" string → other), `RequestPort_PausesAndResumesInSameRun` (emits a request, the test answers it, workflow finishes with the answer in its output), `Checkpoint_InMemory_ResumesInNewRunWithPendingRequest` (pause on a request, take the checkpoint, build a **new** workflow instance, resume from the checkpoint, the pending request is re-emitted, answer it, finish), `Checkpoint_PersistsToDisk_AcrossManagerInstances` (same as before but the checkpoint is written to a temp folder by a file-backed or custom store and read by a **new** manager instance).
- [ ] **Step 3:** Run them; expected: FAIL (compile or assertion). Make them pass by exploring the real API.
- [ ] **Step 4:** Write the findings file: exact names/signatures that worked, what did not, and the ruling: **A** if the fourth test passes (file-backed or custom store usable), otherwise **B** (state kept in memory; ledger ruling and note for ADR-0011; Task 5 uses an in-memory manager and the "restart" test is replaced by a documented limit).
- [ ] **Step 5:** Run `dotnet test tests/RagPlayground.Tests --filter "FullyQualifiedName~WorkflowCharacterization"`; Expected: all 4 pass (or 3 + documented B). Commit.

### Task 1: SensitivityScanner (pure code)
**Files:**
- Create: `src/RagPlayground.Core/Review/SensitivityScanner.cs`
- Test: `tests/RagPlayground.Tests/Review/SensitivityScannerTests.cs`

**Interfaces:**
- Produces: `public sealed record SensitivitySignal(string Name, string Excerpt);` `public sealed record ScanResult(IReadOnlyList<SensitivitySignal> Signals) { public bool IsSuspicious => Signals.Count > 0; }` `public static class SensitivityScanner { public static ScanResult Scan(string text); }`
- Signal names (fixed strings): `national-id`, `iban`, `salary-amount`, `disciplinary-wording`, `personal-contact`.

- [ ] **Step 1: Write failing tests** (all synthetic values): `NationalId_WithValidChecksum_IsFlagged` (use a generated valid 11-digit TR number computed in the test by the public checksum rule), `NationalId_WithInvalidChecksum_IsNotFlagged`, `Iban_Valid_IsFlagged` (a published example IBAN used in documentation, DE89 3704 0044 0532 0130 00) and `Iban_BadChecksum_IsNotFlagged`, `SalaryWording_NearAmount_IsFlagged_English_And_Turkish` ("Band 4 salary: 68,000 EUR", "maaş: 45.000 TL"), `SalaryWord_WithoutAmount_IsNotFlagged` ("salary review process"), `DisciplinaryWording_IsFlagged_English_And_Turkish` ("disciplinary", "warning issued to employee", "disiplin soruşturması", "işten çıkarma"), `PersonalContact_PersonalEmailOrPhone_IsFlagged` (gmail/hotmail address, `+90 5xx` mobile pattern), `CleanPolicyText_ReturnsNoSignals`, `Excerpts_MaskIdAndIbanDigits_AndAreShort` (excerpt ≤ 80 chars; only the last 2 characters of an ID/IBAN remain), `EmptyText_ReturnsNoSignals`.
- [ ] **Step 2:** Run; Expected: FAIL (type not defined).
- [ ] **Step 3: Implement** the five rules with `Regex` (compiled, with a match timeout) and the two checksums (TR ID rule, IBAN mod-97). One signal entry per rule kind at most per distinct excerpt, cap 10 signals per document (the human sees a summary, not a flood).
- [ ] **Step 4:** Run; Expected: PASS. Commit.

### Task 2: Scanner measured on the dataset
**Files:**
- Create: `tests/RagPlayground.Tests/Review/ScannerDatasetTests.cs`
- Create: `docs/experiments/review-scanner.md`

**Interfaces:** Consumes `SensitivityScanner.Scan`, `DocumentLoader.LoadDirectory` (existing; extractors list as in `ServiceCollectionExtensions`).

- [ ] **Step 1: Write failing test** `Dataset_ScannerFlags_TheTwoConfidentialDocuments_AndTheMeasuredFalseAlarmsAreExactlyTheDocumentedSet`: load `data/kestrel-haul` (26 documents), scan each document's text **ignoring** its marker; assert that `hr/salary-bands.md` and `hr/disciplinary-case-log.md` are flagged, and that the set of flagged internal documents equals a `static readonly string[] KnownFalseAlarms` in the test (initially empty so the test fails and prints the real list).
- [ ] **Step 2:** Run; read the printed list of flagged documents with their signal names and excerpts. Judge each by reading the document: false alarm or true sensitive content.
- [ ] **Step 3:** If a confidential document is **not** flagged, fix the scanner rules (add a Task 1 test first). Put the real false alarms into `KnownFalseAlarms`; tune rules only when a false alarm is clearly a rule defect, not to hide it.
- [ ] **Step 4:** Write `docs/experiments/review-scanner.md`: counts (documents, flagged, true, false alarms, misses), each false alarm with the signal that caused it, the limits (synthetic data, English and Turkish only, patterns not a guarantee). Run the test; Expected: PASS. Commit.

### Task 3: Upload staging
**Files:**
- Create: `src/RagPlayground.Infrastructure/Review/UploadStaging.cs`
- Test: `tests/RagPlayground.Tests/Review/UploadStagingTests.cs`
- Modify: `.gitignore` (add `uploads/`)

**Interfaces:**
- Produces: `public sealed record StagedUpload(Guid Id, string Label, string StagedPath, string Extension);` `public sealed class UploadRejectedException(string reason) : Exception(reason);` `public sealed class UploadStaging(string root, long maxBytes) { public Task<StagedUpload> StageAsync(Stream content, string originalName, CancellationToken ct); public void Delete(StagedUpload upload); }` Files go to `<root>/staging/<guid><ext>`; `Label` is the sanitized base name (no path parts, control characters removed, ≤ 80 chars).

- [ ] **Step 1: Write failing tests:** `Stages_MarkdownWithServerGeneratedName`; `Rejects_UnsupportedExtension` (`.exe`, `.md.exe`, `.txt`, no extension); `Rejects_TooLarge` (stops reading beyond `maxBytes`, nothing left on disk); `Traversal_Names_AreNeutralised` (`..\..\x.md`, `/etc/x.md`, `C:\x.md`: staged file is inside `staging/` and `Label` is `x`); `ReservedWindowsName_And_EmptyName_AreRejectedOrRenamedSafely` (`CON.md`, `.md`, whitespace); `LongName_IsTruncatedInLabel_NotInPath`; `Delete_RemovesTheFile`.
- [ ] **Step 2:** Run; Expected: FAIL. **Step 3:** Implement (copy with a byte counter; extension taken from the sanitized name only after the allow-list check; delete the partial file on any failure). **Step 4:** Run; Expected: PASS. Commit.

### Task 4: Confidentiality marker writer
**Files:**
- Create: `src/RagPlayground.Infrastructure/Review/ConfidentialityMarker.cs`
- Test: `tests/RagPlayground.Tests/Review/ConfidentialityMarkerTests.cs`

**Interfaces:**
- Consumes: `DocumentLoader.LoadDirectory`, `FrontMatter` (ADR-0005/0008 formats: front matter block `confidentiality: confidential` for `.md`; sidecar `<file>.meta` with the same block for other types).
- Produces: `public static class ConfidentialityMarker { public static void MarkConfidential(string filePath); public static bool IsMarkedConfidential(string filePath); }`

- [ ] **Step 1: Write failing tests:** `Markdown_WithoutFrontMatter_GetsMarkerAndLoaderReadsConfidential`; `Markdown_WithFrontMatter_MarkerIsMergedAndLoaderReadsConfidential` (e.g. an existing `title:` key keeps working; `confidentiality: internal` is replaced, not duplicated: the strict parser would reject duplicates); `Docx_And_Pdf_GetSidecar` (round trip through `DocumentLoader` with the real extractors; fixtures: copy `data/kestrel-haul/operations/depot-facilities-guide.docx` and `customer/parcel-locker-guide.pdf` to a temp folder); `AlreadyMarked_IsIdempotent_AndNeverDowngrades`; `IsMarkedConfidential_ReadsMarkdownAndSidecar`.
- [ ] **Step 2:** Run; FAIL. **Step 3:** Implement. **Step 4:** Run; PASS. Commit.

### Task 5: DocumentReview workflow
**Files:**
- Create: `src/RagPlayground.Infrastructure/Review/DocumentReviewService.cs` (+ executor classes in `Review/Workflow/` as needed)
- Test: `tests/RagPlayground.Tests/Review/DocumentReviewServiceTests.cs`

**Interfaces:**
- Consumes: Task 0 findings (API names, checkpoint store decision), `SensitivityScanner`, `UploadStaging`, `ConfidentialityMarker`, `IngestionService` (existing; ingest root = `<uploadsRoot>/approved`, documents copied to `<uploadsRoot>/approved/uploads/<guid><ext>` so the source path is `uploads/<guid><ext>`).
- Produces:
```csharp
public enum ReviewDecision { MarkConfidential, StoreAsIs, Reject }
public enum ReviewStatus { Stored, Pending, Rejected, Held }
public sealed record PendingReview(Guid Id, string Label, IReadOnlyList<SensitivitySignal> Signals);
public sealed record ReviewOutcome(Guid Id, ReviewStatus Status, string Label, int Chunks, string? Reason);
public interface IDocumentReviewService
{
    Task<ReviewOutcome> SubmitAsync(Stream content, string originalName, CancellationToken ct);
    Task<IReadOnlyList<PendingReview>> ListPendingAsync(CancellationToken ct);
    Task<ReviewOutcome> DecideAsync(Guid id, ReviewDecision decision, CancellationToken ct);
}
```
`Chunks` is the number of chunks stored (0 unless `Stored`). `Reason` explains `Held` (unreadable file, scan error) and `Rejected`.

- [ ] **Step 1: Write failing tests** with a fake `IChunkStore` and fake embedder (existing fakes in `tests/.../Fakes`; check names there first), a temp uploads root, extractors for docx/pdf: `CleanMarkdown_IsStoredWithoutAskingAnyone`; `SensitiveMarkdown_IsPending_AndNothingIsStored` (store has zero chunks, `ListPendingAsync` returns it with signals); `Decide_MarkConfidential_StoresWithConfidentialFlag` (chunks carry `Confidential = true`); `Decide_StoreAsIs_StoresAsInternal_AndIsExplicit`; `Decide_Reject_DeletesStagedFile_AndStoresNothing`; `AlreadyConfidentialMarkdown_IsStoredWithoutAsking`; `AlreadyConfidential_StoreAsIs_KeepsTheMarker`; `UnreadableDocx_IsHeld_WithReason_AndNothingStored`; `DecideTwice_SecondCallFails_WithoutSideEffects`; `UnknownId_Fails`; **`PendingReview_SurvivesNewServiceInstance`** (new service instance with the same uploads root lists the pending review and a decision completes it; under ruling B this test is replaced by `PendingReviews_AreLostOnRestart_DocumentedLimit` and the ADR states it); **`CorruptOrMissingCheckpoint_NeverStoresTheDocument`** (delete/garble the checkpoint, then `DecideAsync` must fail or hold, and the store stays empty).
- [ ] **Step 2:** Run; FAIL. **Step 3:** Implement the workflow per the spec (`ReadAndScan` → branch → `RequestReview` via `RequestPort` → `Apply`/`Reject`) with `IDocumentReviewService` as the facade, checkpoints under `<uploadsRoot>/.checkpoints/`, executor ids stable. **Step 4:** Run; PASS. Commit.

### Task 6: Web host and chat endpoint (S1)
**Files:**
- Create: `src/RagPlayground.Web/RagPlayground.Web.csproj`, `Program.cs`, `appsettings.json`, `wwwroot/index.html`
- Modify: `RagPlayground.slnx` (add project); `tests/RagPlayground.Tests/RagPlayground.Tests.csproj` (project reference to Web, `Microsoft.AspNetCore.Mvc.Testing` after verifying version on nuget.org; verify with `dotnet list package --vulnerable --include-transitive`)
- Test: `tests/RagPlayground.Tests/Web/ChatEndpointTests.cs`

**Interfaces:**
- Consumes: `AddRagPlayground(configuration)`, `QuestionService`, `Answer` (fields as in `RagAnswerer`: text, grounded, sources, route, `ToolLines`; read the record before coding).
- Produces: `POST /api/ask` body `{ "question": string }` → 200 `{ "answer": string, "grounded": bool, "sources": string[], "route": string, "toolLines": string[] }`; blank question → 400; `public partial class Program` for tests; Kestrel URL `http://127.0.0.1:5088` (config `Urls`); middleware rejecting foreign `Host` with 400.

- [ ] **Step 1: Write failing tests** with `WebApplicationFactory<Program>` and a fake `QuestionService` dependency (replace the registration; if `QuestionService` is not mockable, introduce `IQuestionService` in Core with `QuestionService` implementing it and register that; the CLI keeps working): `Ask_ReturnsAnswerSourcesAndRoute`; `Ask_BlankQuestion_Is400`; `ForeignHost_Is400` (send `Host: evil.example`); `RootPage_ServesChatHtml`; `Server_BindsOnlyToLoopback` (the configured URL list contains only `127.0.0.1`/`localhost`).
- [ ] **Step 2:** Run; FAIL. **Step 3:** Implement; chat page: textarea, send button, answer area, sources list, route line, tool lines; text inserted with `textContent` (never `innerHTML`, answers are untrusted text). **Step 4:** Run; PASS. Smoke test by hand: `dotnet run --project src/RagPlayground.Web`, open the page, ask one dataset question. Commit. **S1 can be pushed here if Kadir asks.**

### Task 7: Admin authentication
**Files:**
- Create: `src/RagPlayground.Web/Admin/AdminAuth.cs`
- Modify: `src/RagPlayground.Web/Program.cs`
- Test: `tests/RagPlayground.Tests/Web/AdminAuthTests.cs`

**Interfaces:**
- Produces: `POST /api/admin/login` body `{ "password": string }` → 204 + cookie `rag_admin` (`HttpOnly; SameSite=Strict; Path=/`, random 32-byte token held in memory, expires after 2 hours) or 401; `POST /api/admin/logout`; an endpoint filter `RequireAdmin` for `/api/admin/*` that returns 503 if no password is configured, 401 without a valid cookie, 403 for non-GET requests without header `X-Rag-Admin: 1`. Password compare via `CryptographicOperations.FixedTimeEquals` on hashes of equal length.

- [ ] **Step 1: Write failing tests:** `NoPasswordConfigured_AllAdminEndpoints_Return503`; `WrongPassword_Is401_NoCookie`; `RightPassword_SetsHttpOnlyStrictCookie`; `AdminEndpoint_WithoutCookie_Is401`; `PostWithoutCsrfHeader_Is403`; `Logout_InvalidatesTheToken`; `PasswordNeverAppearsInResponses` (login failure body does not echo it; no `Set-Cookie` contains it); `RepeatedWrongPasswords_AreDelayedOrLimited` (after 5 failures within a minute: 429).
- [ ] **Step 2:** Run; FAIL. **Step 3:** Implement. **Step 4:** Run; PASS. Commit.

### Task 8: Admin upload, reviews and pages
**Files:**
- Create: `src/RagPlayground.Web/Admin/AdminEndpoints.cs`, `wwwroot/admin.html`
- Modify: `src/RagPlayground.Web/Program.cs` (register `UploadStaging`, `IDocumentReviewService`; config `Web:MaxUploadBytes`, `Web:UploadsRoot` default `uploads`)
- Test: `tests/RagPlayground.Tests/Web/AdminEndpointsTests.cs`

**Interfaces:**
- Consumes: Task 3, 5, 7.
- Produces (all behind `RequireAdmin`): `POST /api/admin/documents` (multipart field `file`) → 200 `ReviewOutcome` JSON; 400 `{error}` for `UploadRejectedException`; 413 over the size limit. `GET /api/admin/reviews` → `PendingReview[]`. `POST /api/admin/reviews/{id}/decision` body `{ "decision": "confidential" | "asIs" | "reject" }` → 200 `ReviewOutcome`; unknown id 404; second decision 409.

- [ ] **Step 1: Write failing tests** with a fake `IDocumentReviewService`: `Upload_Clean_ReturnsStored`; `Upload_Sensitive_ReturnsPending`; `Upload_BadExtension_Is400_AndNothingStaged`; `Upload_TooLarge_Is413`; `Upload_TraversalName_StaysInsideUploads` (real `UploadStaging` with a temp folder); `Reviews_ListsPending`; `Decision_Confidential_CallsServiceAndReturnsOutcome`; `Decision_Unknown_Is404`; `Decision_Twice_Is409`; `Upload_UnreadableDocument_ReturnsHeldWithReason_NotA500`; `AllAdminRoutes_Require_Auth` (each route without cookie → 401, without password → 503).
- [ ] **Step 2:** Run; FAIL. **Step 3:** Implement endpoints; admin page: login form, upload form, result panel, pending list with three buttons per item (mark confidential / store as is / reject) and the signals with masked excerpts; all text via `textContent`; CSRF header on every POST. **Step 4:** Run; PASS. Commit.

### Task 9: Real end-to-end test (SQL Server and Ollama)
**Files:**
- Create: `tests/RagPlayground.Tests/Integration/ReviewWorkflowEndToEndTests.cs`

**Interfaces:** Consumes `RetrievalEndToEndFixture` (real SQL Server test DB and real bge-m3 embeddings), the real `DocumentReviewService`, `Retriever`, `ModelRouter`.

- [ ] **Step 1: Write failing tests:** `CleanUpload_BecomesSearchable` (upload a synthetic policy paragraph about a made-up topic, retrieve by a question about it, top source is `uploads/...`); `SensitiveUpload_IsNotSearchableUntilDecided_ThenConfidentialRoutesLocal` (before the decision retrieval finds nothing from it; after `MarkConfidential`, the chunk has the marker and a question about it routes `SENSITIVE_LOCAL` with zero hosted calls using a fake hosted client); `Reject_LeavesNothing`; `Upload_DoesNotCollideWithDatasetSources` (no stored source path from the upload equals a dataset document path).
- [ ] **Step 2:** Run (models loaded); FAIL → implement any glue found missing → PASS. **Step 3:** Run the **full suite** (Gemini-named tests excluded: `--filter "FullyQualifiedName!~Gemini"`, models unloaded first; see Global Constraints for socket flakes); Expected: all pass. Commit.

### Task 10: Docs and final checks
**Files:**
- Create: `docs/adr/0011-web-ui-and-review-workflow.md`
- Modify: `README.md` (new section "Web UI and the review workflow": how to run, password variable, what the scanner is and is not), `docs/adr/0005-confidentiality-marker.md` (update note: scan gate for uploads, marker still the rule)

- [ ] **Step 1:** ADR-0011: context, decision (A or B per Task 0, with the finding), the localhost/password model and its limits, scanner limits with the measured numbers from `docs/experiments/review-scanner.md`, what was **not** tried (model-assisted classification, multi-user auth, delete UI). State clearly which MAF features were really exercised (executors, branching, `RequestPort`, checkpoint) and which were not.
- [ ] **Step 2:** Secret scan: `git diff main... | grep -n "AIza\|Admin__Password"`; Expected: no real values (the variable *name* may appear in docs). Run the whole suite once more; Expected: all pass.
- [ ] **Step 3:** Commit. Report to Kadir; do not push.
