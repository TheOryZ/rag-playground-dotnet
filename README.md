# rag-playground-dotnet

A hands-on playground for building a Retrieval-Augmented Generation (RAG) system in .NET, with a focus on production concerns: clear abstractions, evaluation and observability.

## Stack
- .NET 10, `Microsoft.Extensions.AI` and Microsoft Agent Framework
- SQL Server 2025 native `VECTOR` type for vector search
- Local models through Ollama (`bge-m3` for embeddings, `llama3.2:3b` for answers), with Google Gemini as an optional second provider

## Sample data
`data/kestrel-haul` contains 22 synthetic documents for **Kestrel Haul Logistics**, a fictional company. All names, numbers and policies are invented for demonstration and do not describe a real company.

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
- The local 3B chat model answers about 9 of 16 golden questions (8 in English, 8 in Turkish) correctly and refuses most of the rest; it must never answer wrongly, which `RagAnswerGoldenTests` checks. Questions about ranges ("after 5 years") and some Turkish questions about English documents are refused. Measured in [ADR-0003](docs/adr/0003-model-routing-rules.md); a stronger model through routing is the planned fix. Turkish questions work better when the documents are Turkish too (12 -> 18 of 24 correct answers, [docs/experiments/turkish-documents.md](docs/experiments/turkish-documents.md)); `data/kestrel-haul-tr` holds the 8 translated documents used for that experiment.
- "Sources" lists documents whose best chunk scores within 0.10 of the best chunk (`Answering:SourceScoreWindow`, measured in [docs/experiments/source-window.md](docs/experiments/source-window.md)). It is a relevance heuristic, not a citation by the model, and can still list a loosely related document.
- Changing the embedding model requires a new database and re-ingestion.
- Prompt-injection defences lower the risk but do not remove it.

## Status
Work in progress. Architecture decisions are recorded in [`docs/adr`](docs/adr).

## Model routing

Each answer goes through `ModelRoutingChatClient`, which picks the local (Ollama) or a hosted model by rule: confidential documents (`Routing:ConfidentialCategories`, `Routing:ConfidentialSources`) never leave the machine, then provider health and quota, batch work, language and complexity ([ADR-0003](docs/adr/0003-model-routing-rules.md)). The hosted model is Gemini through MEAI (`Google.GenAI`). It is optional: set the API key as the environment variable `RAG_Gemini__ApiKey` (never in the repository) to enable it; without a key every answer uses the local model. After each answer the CLI prints `[local|hosted: REASON_CODE]`. If confidential documents appear among the retrieved chunks only as lower-ranked results, they are withheld from the hosted model and the CLI says so; if the best match is confidential, everything stays local. Free-tier limits could not be confirmed from the official documentation, so `Routing:HostedDailyRequestLimit` is a conservative guess and a failing hosted call falls back to the local model. Gemini answered all 16 golden questions correctly, the local model 9 of 16 (see ADR-0003). Thresholds are first guesses and will be validated with the Q2 evaluation set.

**Data privacy:** documents are sent to Google when the hosted model is chosen. This repository only contains synthetic data. Before using real company documents, check the terms of the Gemini plan you use (free-tier terms can differ from paid ones) and list confidential categories in `Routing:ConfidentialCategories`.

