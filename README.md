# rag-playground-dotnet

A hands-on playground for building a Retrieval-Augmented Generation (RAG) system in .NET, with a focus on production concerns: clear abstractions, evaluation and observability.

## Stack
- .NET 10, `Microsoft.Extensions.AI` and Microsoft Agent Framework
- SQL Server 2025 native `VECTOR` type for vector search
- Local models through Ollama (`nomic-embed-text`, `llama3.2:3b`), with Google Gemini as an optional second provider

## Sample data
`data/kestrel-haul` contains 22 synthetic documents for **Kestrel Haul Logistics**, a fictional company. All names, numbers and policies are invented for demonstration and do not describe a real company.

## Run it
Requirements: .NET 10 SDK, SQL Server 2025 (native `VECTOR` type), Ollama with `nomic-embed-text` and `llama3.2:3b` (`ollama pull ...`).

```
dotnet run --project src/RagPlayground.Cli -- ingest data/kestrel-haul
dotnet run --project src/RagPlayground.Cli -- ask "What is the fuel surcharge?"
dotnet run --project src/RagPlayground.Cli -- ask            # interactive
```
Settings live in `src/RagPlayground.Cli/appsettings.json`; override with environment variables such as `RAG_Database__ConnectionString`. Use `127.0.0.1` for Ollama, not `localhost` (IPv6 resolution on Windows).

## Known limitations
- The small local model (3B) refuses or misreads some questions that need reasoning over several cases, and the embedding model does not retrieve English documents from Turkish questions. Both are measured and discussed in [ADR-0003](docs/adr/0003-model-routing-rules.md).
- Prompt-injection defences lower the risk but do not remove it.

## Status
Work in progress. Architecture decisions are recorded in [`docs/adr`](docs/adr).
