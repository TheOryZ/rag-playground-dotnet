# rag-playground-dotnet

A hands-on playground for building a Retrieval-Augmented Generation (RAG) system in .NET, with a focus on production concerns: clear abstractions, evaluation and observability.

## Stack
- .NET 10, `Microsoft.Extensions.AI` and Microsoft Agent Framework
- SQL Server 2025 native `VECTOR` type for vector search
- Local models through Ollama (`bge-m3` for embeddings, `llama3.2:3b` for answers), with Google Gemini as an optional second provider

## Sample data
`data/kestrel-haul` contains 26 synthetic documents (24 internal, 2 confidential: 24 markdown, 1 Word, 1 PDF) for **Kestrel Haul Logistics**, a fictional company. All names, numbers and policies are invented for demonstration and do not describe a real company. The Word and PDF files (`operations/depot-facilities-guide.docx`, `customer/parcel-locker-guide.pdf`) are produced by `tools/generate-sample-documents.py` (python-docx and reportlab, not saved by Microsoft Word or Acrobat), so they can be regenerated.

## Run it
Requirements: .NET 10 SDK, SQL Server 2025 (native `VECTOR` type), Ollama with `bge-m3` and `llama3.2:3b` (`ollama pull bge-m3`, `ollama pull llama3.2:3b`).

```
dotnet run --project src/RagPlayground.Cli -- ingest data/kestrel-haul
dotnet run --project src/RagPlayground.Cli -- ask "What is the fuel surcharge?"
dotnet run --project src/RagPlayground.Cli -- ask            # interactive
```
Settings live in `src/RagPlayground.Cli/appsettings.json`; override with environment variables such as `RAG_Database__ConnectionString`. Use `127.0.0.1` for Ollama, not `localhost` (IPv6 resolution on Windows).

## Known limitations
- The small local model (3B) sometimes refuses or misreads questions that need reasoning over several cases, in English and in Turkish ([ADR-0003](docs/adr/0003-model-routing-rules.md)).
- Turkish questions retrieve English documents thanks to the multilingual embedding model ([ADR-0004](docs/adr/0004-embedding-model-bge-m3.md)). Fixed messages and labels follow the question's language (Turkish or English) using a small heuristic: a very short Turkish question without Turkish letters or typical words is treated as English.
- The local 3B chat model answers 12 of 24 golden questions (12 in English, 12 in Turkish; measured on 2026-12-17 with the Word and PDF questions included) correctly and refuses most of the rest; it must never answer wrongly, which `RagAnswerGoldenTests` checks. Questions whose answer is a table row in the Word or PDF file (parking zone B, large locker) are refused even when the right chunk is retrieved and the rows are rewritten as sentences, so this is a model limit, not a table-format problem ([docs/experiments/table-format.md](docs/experiments/table-format.md)); the Gemini result for the new questions has not been measured yet (free-tier daily quota used up). Questions about ranges ("after 5 years") and some Turkish questions about English documents are refused. Measured in [ADR-0003](docs/adr/0003-model-routing-rules.md); a stronger model through routing is the planned fix. Turkish questions work better when the documents are Turkish too (12 -> 18 of 24 correct answers, [docs/experiments/turkish-documents.md](docs/experiments/turkish-documents.md)); `data/kestrel-haul-tr` holds the 8 translated documents used for that experiment.
- **Windows + Ollama, many calls in a row:** the Ollama server opens a new connection to its model process for every request, and Windows keeps those sockets in `TIME_WAIT` for minutes. One full test run opened about 12,000 connections to a single port (of about 16,000 available), so after several runs in a row some Ollama calls fail with `connectex: Only one usage of each socket address ...` and a few integration tests fail within milliseconds. It is not a code error. Waiting did not help in our case; unloading the model through the API (`curl http://127.0.0.1:11434/api/embed -d "{\"model\":\"bge-m3\",\"keep_alive\":0}"`, same for the chat model) makes Ollama start a new model process on a new port. Lowering `TcpTimedWaitDelay` in the Windows registry also helps but changes a system setting, so it was not done here.
- FAQ documents (`**Question?** answer` paragraphs) are chunked one entry per chunk, so a question about one entry is not diluted by the others. Before this, each FAQ file was a single multi-topic chunk and the parcel-size and pickup-point questions ranked 5th (see [docs/experiments/turkish-synonyms.md](docs/experiments/turkish-synonyms.md)).
- **Grounding check (routing rule 7, [ADR-0006](docs/adr/0006-grounding-check.md)):** every number, amount, percentage and time in an answer must appear in the chunks the answering model saw (or in the question); formats like `31,5` / `31.5` and words like "four hours" are treated as equal. A local answer that fails is retried once on the hosted model (never for confidential questions); if that is not possible or also fails, the answer is replaced by the not-found message (`[local: UNSUPPORTED_REFUSED]`). Limits: it cannot catch a wrong value that exists in the documents (for example the wrong row of a table), and an answer that computes a new number is refused. On the golden questions it never refused a correct answer (local 16/16, Gemini 16/16 checked).
- **Document types:** Markdown, Word (`.docx`) and PDF with a text layer are read; the data folder may mix them. A Word file is converted to markdown-like text (headings, lists, tables) before chunking. Hidden text is skipped, macros never run, headers/footers/footnotes/comments/images are not read, and there is a 25 MB limit ([ADR-0008](docs/adr/0008-document-types-and-extractors.md)). A PDF is read for text, headings (by font size), simple tables and page numbers; the Sources list then shows `file.pdf (p. 2)`. Scanned PDFs and images are not supported (a PDF without text stops the ingest with a clear error; `ingest <folder> --skip-unreadable` skips and lists such files instead, [ADR-0009](docs/adr/0009-pdf-text-extraction-and-pages.md)).
- "Sources" lists documents whose best chunk scores within 0.10 of the best chunk (`Answering:SourceScoreWindow`, measured in [docs/experiments/source-window.md](docs/experiments/source-window.md)). It is a relevance heuristic, not a citation by the model, and can still list a loosely related document.
- Changing the embedding model requires a new database and re-ingestion.
- Prompt-injection defences lower the risk but do not remove it.

## Sales data and the agent
With a Gemini key (`RAG_Gemini__ApiKey`), questions that need the hosted model, and questions that match no document, are answered by one Microsoft Agent Framework agent ([ADR-0010](docs/adr/0010-sales-agent.md)). It has two kinds of tools: `SearchDocuments` (the document search; confidential chunks are removed inside the tool) and three read-only sales tools (`GetSalesTotal`, `SalesByRegion`, `TopCustomers`) over synthetic sales tables. The model only picks a tool and its parameters; there is no free-form SQL. Answers are checked against what the tools returned and refused otherwise.

```
dotnet run --project src/RagPlayground.Cli -- seed-sales      # create and fill the synthetic sales tables (1,200 orders, 25 customers)
dotnet run --project src/RagPlayground.Cli -- ask "What were the total sales in Germany in March 2026?"
dotnet run --project src/RagPlayground.Cli -- ask "What is the fuel surcharge, and what were the total sales in Germany in March 2026?"
```
The CLI prints one `[tool] ...` line per tool call, then the sources (`sales database (GetSalesTotal)` for sales figures) and the route (`[hosted: AGENT_HOSTED]`). Without a key nothing changes: sales questions get the "not found" message. Another 24 document questions (EN and TR, ten documents not in the golden set), 6 missing-topic questions and one prompt-injection attempt were also run on real Gemini (`GeminiExtraQuestionsTests`): 24 of 24 correct, all 6 missing-topic questions refused, the injection attempt refused. Measured on real Gemini: 14 of 14 sales and mixed questions correct, 23 of 24 document questions, 6 of 6 unrelated questions refused ([docs/experiments/sales-agent.md](docs/experiments/sales-agent.md), one run per question). Each agent question costs about two to three hosted requests. The sales data is sent to the hosted model on purpose in this playground; in a real company it would stay local (ADR-0007).

## Web UI and the review workflow
A small local web app (chat page and admin page), see [ADR-0011](docs/adr/0011-web-ui-and-review-workflow.md). It listens on `127.0.0.1` only.

```
set RAG_Admin__Password=choose-a-password
dotnet run --project src/RagPlayground.Web
```
The web app does not create the database schema: run the CLI `ingest` command once first (it creates the tables). Open `http://127.0.0.1:5088` (chat) and `http://127.0.0.1:5088/admin.html` (admin). Without `RAG_Admin__Password` the admin page stays closed. A program reads environment variables only when it starts, so after setting the variable open a **new** terminal (or restart Visual Studio) before starting the server. Run it with `dotnet run --project` (the content root must be the project folder). Uploads and review state go to the git-ignored `uploads/` folder next to the project.

An uploaded `.md`, `.docx` or `.pdf` goes through a Microsoft Agent Framework workflow: a rule-based scanner (no model, nothing leaves the machine) looks for ID numbers, IBANs, salary and disciplinary wording and personal contact data. A clean document is stored and embedded. A document that looks sensitive waits for your decision (mark confidential, store as is, reject); the question is saved in a checkpoint file, so it survives a restart. If a file cannot be read or the saved state is missing or corrupt, the document is **not** stored. The scanner is a safety net, not a confidentiality control: the marker below stays the rule. On the synthetic dataset it flags exactly the two confidential documents with no false alarms, but the rules were tuned on that data ([docs/experiments/review-scanner.md](docs/experiments/review-scanner.md)).

## Status
Work in progress. Architecture decisions are recorded in [`docs/adr`](docs/adr).

## Model routing

Each answer goes through `ModelRoutingChatClient`, which picks the local (Ollama) or a hosted model by rule: confidential documents (`Routing:ConfidentialCategories`, `Routing:ConfidentialSources`) never leave the machine, then provider health and quota, batch work, language and complexity ([ADR-0003](docs/adr/0003-model-routing-rules.md)). The hosted model is Gemini through MEAI (`Google.GenAI`). It is optional: set the API key as the environment variable `RAG_Gemini__ApiKey` (never in the repository) to enable it; without a key every answer uses the local model. After each answer the CLI prints `[local|hosted: REASON_CODE]`. If confidential documents appear among the retrieved chunks only as lower-ranked results, they are withheld from the hosted model and the CLI says so; if the best match is confidential, everything stays local. Free-tier limits could not be confirmed from the official documentation, so `Routing:HostedDailyRequestLimit` is a conservative guess and a failing hosted call falls back to the local model. Gemini answered all 16 golden questions correctly, the local model 9 of 16 (see ADR-0003). Thresholds are first guesses and will be validated with the Q2 evaluation set.

**Data privacy:** documents are sent to Google when the hosted model is chosen. This repository only contains synthetic data. Before using real company documents, check the terms of the Gemini plan you use (free-tier terms can differ from paid ones) and list confidential categories in `Routing:ConfidentialCategories`.

## Marking a document confidential

The owner of a document decides, in the document itself. Start the markdown file with:

```
---
confidentiality: confidential
---
```

Files that cannot hold a block (Word) use a sidecar file next to them, `salary.docx.meta`, with the same block. A sidecar with a typo, without a `---` block or without a matching document stops ingestion, so a typo in the file name cannot make a confidential document public. Documents without the block are `internal`. Anything other than `confidential` or `internal` (for example a typo like `confidencial`), an unclosed block or a duplicated key stops ingestion with an error naming the file, so a typo cannot silently make a confidential document public. The marker is stored with every chunk, and routing never sends a confidential chunk to the hosted model ([ADR-0005](docs/adr/0005-confidentiality-marker.md)). `Routing:ConfidentialCategories` and `Routing:ConfidentialSources` still work as an extra safety net and are empty by default. The dataset has two confidential documents: `hr/salary-bands.md` and `hr/disciplinary-case-log.md` (invented figures and cases).

