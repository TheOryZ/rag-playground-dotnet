# rag-playground-dotnet

A hands-on playground for building a Retrieval-Augmented Generation (RAG) system in .NET, with a focus on production concerns: clear abstractions, evaluation and observability.

## Stack
- .NET 10, `Microsoft.Extensions.AI` and Microsoft Agent Framework
- SQL Server 2025 native `VECTOR` type for vector search
- Local models through Ollama (`nomic-embed-text`, `llama3.2:3b`), with Google Gemini as an optional second provider

## Sample data
`data/kestrel-haul` contains about 20 synthetic documents for **Kestrel Haul Logistics**, a fictional company. All names, numbers and policies are invented for demonstration and do not describe a real company.

## Status
Work in progress. Architecture decisions are recorded in [`docs/adr`](docs/adr).
