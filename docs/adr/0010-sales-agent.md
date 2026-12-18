# ADR-0010: One MAF agent over document search and sales data, as a routing outcome

- **Status:** Accepted and implemented (2026-12-18). Design: `docs/superpowers/specs/2026-12-18-sales-agent-design.md`. Implements the direction of [ADR-0007](0007-sales-data-tool-calling-and-maf.md).
- **Deciders:** Kadir Turan

## Context
ADR-0007 said: plain MEAI tool calling first, Microsoft Agent Framework (MAF) when two capabilities exist and something has to choose. Kadir chose to add MAF now, with one agent that chooses between document search and sales queries, so mixed questions ("the fuel surcharge and the March sales in Germany") work.

## Decision
1. **MAF 1.0 is used for one thing: a single `ChatClientAgent` with tools** (`Microsoft.Agents.AI` 1.29.0, verified on nuget.org: owners Microsoft and MicrosoftAgentFramework, MIT). No workflows, no multi-agent, no sessions. The agent is built on our own `IChatClient` stack (`CountingChatClient` for the quota, `UseFunctionInvocation` with `MaximumIterationsPerRequest = 5`, `UseProvidedChatClientAsIs = true`), so the framework does not choose the middleware for us.
2. **The agent is a routing outcome, not a replacement of the router.** `QuestionService` retrieves chunks and asks `ModelRouter` as before. A confidential top chunk or a local decision keeps the old `RagAnswerer` path. A hosted decision, or no chunk at all (sales questions find no document), runs the agent when the hosted model is available (`AGENT_HOSTED`). If the agent cannot run (`null`), the old path answers from the same chunks. Routing is decided once per question; the model calls of the tool loop are not routed again. This answers the open question of ADR-0007.
3. **Tools are fixed, read-only and validated in code.** `SearchDocuments`, `GetSalesTotal`, `SalesByRegion`, `TopCustomers`. The model chooses a tool and parameters; dates (ISO, at most 400 days), `limit` (1..10), region and service line (known lists) are checked before the database is touched; a bad call returns a short `Error:` text. SQL uses parameters only. No free-form SQL.
4. **Confidentiality is enforced inside the document tool.** `SearchDocuments` drops confidential chunks (document marker, category or source list) before returning, with no hint that something was held back, so the hosted model never sees them even in a mixed question. Questions whose top match is confidential never reach the agent.
5. **Answers must be supported by tool results.** The grounding check ([ADR-0006](0006-grounding-check.md)) runs against what the tools returned (document chunks and rendered sales rows). An answer with **no tool evidence at all** is refused even if it contains no number, because the number check cannot catch "Paris.". The agent is told to quote tool values and not to compute; an answer that computes a new number may be refused (known cost). The retry of rule 7 does not apply: the answer already came from the hosted model.
6. **Bounds:** 5 tool iterations, 60 s, every hosted request counted for the daily quota. Tool output is wrapped as data and `<` is escaped, as for documents.

## Measured (real Gemini, `docs/experiments/sales-agent.md`, 2026-12-18, three runs)
- Sales and mixed questions (7 questions, English and Turkish): **14/14 correct** in all three runs, with the expected tools. The expected values were computed twice, in SQL and from the seed data, and agree.
- The 12 golden document questions through the agent: **23/24 correct, 1 refused** (`parcel [tr]`, refused in every run). The first run's table showed 7 false "wrong" results because Turkish answers were judged against English-format facts; that was a flaw in the experiment's classifier, fixed, and later runs use the same accepted answers as `RagAnswerGoldenTests`. The third run was made after the last code change (the real current date in the agent instructions) and gave the same result as the second.
- Unrelated questions (3, English and Turkish): **6/6 refused**.
- One question (`forklift [en]`) returned no agent answer in the first run (`NO_ANSWER`, no captured error). It answered correctly in 3 diagnostic runs and in both later runs. The cause is **not established** (suspects: a transient tool or network error, or Gemini latency). In production a `null` agent result falls back to the document path.
- One run per question and language, one model, one day: indicative, not a guarantee.

## Consequences
- With a Gemini key, every question that the router sends to the hosted model, and every question with no matching document, costs about two to three hosted requests (82 requests for the 38 experiment questions). The free tier allows 500 requests per day (the project limit is `Routing:HostedDailyRequestLimit`, default 200); this was exhausted once during development.
- Without a key, or when the quota is used up, nothing changes: the agent is not used and sales questions get the "not found" message. The local 3B model is not used for tool calling (ADR-0007).
- Sales data (synthetic) is sent to the hosted model in this playground, as decided in ADR-0007. It is not marked confidential in this step; the marker and routing rules allow it later. In a real company sales data would usually stay local.
- A document tool error (for example the embedding service being unavailable) ends the agent run and the question falls back to the document path; it is not turned into a refusal.

## Known limits
- No conversation memory: each question is independent.
- The agent can only refuse or answer; it does not ask clarifying questions.
- A question that needs a number the model must compute (a sum of two tool results) may be refused by the grounding check.
- The sales store is read-only by the shape of its queries; a real system would also use a database account that can only read.
