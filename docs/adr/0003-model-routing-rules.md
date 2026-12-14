# ADR-0003: Model routing rules (local Ollama vs hosted Gemini)

- **Status:** Accepted for rules 1-6 (order confirmed). Rule 7 is deferred until the evaluation set exists. Thresholds are still to be set.
- **Date:** 2026-12-15

## Context
Two providers are available behind `IChatClient`: a free local model (`llama3.2:3b` through Ollama, fast but limited quality, weak in Turkish) and a hosted Gemini model (stronger, but subject to quotas, network and data-handling terms). A routing layer decides which one answers each request.

## Draft rule set (evaluated in order, first match wins)
1. **Sensitivity:** content tagged confidential or containing personal data → **local only**, never sent outside.
2. **Embeddings:** always **local**, so one index uses one embedding model.
3. **Provider health:** local server unavailable or timed out → fall back to hosted (if rule 1 allows). Hosted quota exhausted → local.
4. **Batch or background work** (no user waiting) → **local**.
5. **Language:** non-English question → **hosted** (local small model is weak).
6. **Complexity:** multi-document synthesis, comparison, calculation, tool calls or long context → **hosted**; single-document lookup with a strong retrieval match → **local**.
7. **Quality escalation (deferred, not implemented in the first version):** if the local answer fails a grounding check (answer not supported by retrieved chunks), retry **once** on hosted.

Every decision is logged with a reason code (for example `SENSITIVE_LOCAL`, `ESCALATED_UNGROUNDED`) and traced with OpenTelemetry.

## Open questions
Thresholds (retrieval score, token limits, daily hosted budget), the grounding check method and rule order are to be set and then validated with the evaluation set from Q2.

## Consequences (expected)
- (+) Lower cost and better privacy by default, quality where it matters.
- (−) More moving parts. Rules must be configurable and tested, or routing becomes a source of bugs.
