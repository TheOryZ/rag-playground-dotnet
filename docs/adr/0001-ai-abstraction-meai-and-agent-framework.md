# ADR-0001: Use Microsoft.Extensions.AI and Microsoft Agent Framework for AI integration

- **Status:** Accepted
- **Date:** 2026-12-15
- **Deciders:** Kadir Turan

## Context
The playground needs to call chat and embedding models from more than one provider (local Ollama and a hosted model) without coupling application code to a vendor SDK. It also needs a path to tool calling and, later, multi-step agent behaviour.

Options in the .NET ecosystem:
- **Microsoft.Extensions.AI (MEAI):** thin abstractions (`IChatClient`, `IEmbeddingGenerator`, `AIFunction`) with a middleware pipeline for logging, caching and OpenTelemetry.
- **Microsoft Agent Framework (MAF):** agent and workflow framework built on top of MEAI. Reached 1.0 in April 2026 and is positioned by Microsoft as the successor to Semantic Kernel and AutoGen.
- **Semantic Kernel (SK):** earlier orchestration framework with its own `Kernel` and plugin model.

The author has hands-on experience with MEAI and MAF for chat and tool calling, and none with SK.

## Decision
- Application code depends on **MEAI abstractions** only. Providers are swapped behind `IChatClient` and `IEmbeddingGenerator`.
- **MAF is added only where agent behaviour is needed** (tool calling, multi-step flows). The core retrieve-then-answer path stays plain MEAI, because it does not need an agent.
- **Semantic Kernel is not used.**

## Alternatives considered
- **Semantic Kernel:** mature, but it introduces its own concepts (`Kernel`, plugins) that overlap with MEAI, and Microsoft points new work to MAF. Existing SK projects remain supported, which makes SK a reasonable choice for migrations but not for a new project.
- **Calling provider SDKs directly:** least abstraction, but every provider switch touches application code and cross-cutting concerns (tracing, retries) must be built by hand.

## Consequences
- (+) Providers can be swapped or mixed, which the model routing decision (ADR-0003) relies on.
- (+) Cross-cutting concerns are added as middleware instead of scattered through the code.
- (+) One mental model: MAF builds on MEAI, so nothing learned is thrown away.
- (−) MEAI and MAF are young and APIs still move. Package versions are pinned and upgraded deliberately.
- (−) Fewer community samples than SK for some scenarios.
- (−) Ollama and Gemini connectors vary in maturity. Behaviour differences (tool calling, streaming) must be covered by tests rather than assumed.

## Update 2026-12-16: Gemini adapter

Gemini is connected through Google's official `Google.GenAI` package (2.5.0), whose `AsIChatClient` returns an MEAI `IChatClient`. Community adapters (`Google_GenerativeAI.Microsoft`, `Mscc.GenerativeAI.Microsoft`, `GeminiDotnet.Extensions.AI`) exist but the official one was preferred. It is built against `Microsoft.Extensions.AI.Abstractions` 10.6.0 while this project uses 11.1.0; a real call and the golden-question run work, but a binary incompatibility in a less common code path (tool calls, streaming) cannot be ruled out.

