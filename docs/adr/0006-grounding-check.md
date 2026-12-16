# ADR-0006: Grounding check and quality escalation (routing rule 7)

- **Status:** Accepted and implemented (2026-12-16). The three decisions at the end were taken as recommended.
- **Date:** 2026-12-16

## Context

ADR-0003 rule 7: if the local answer is not supported by the retrieved chunks, retry once on the hosted model. It was deferred because "supported" was undefined.

What we know from the golden questions: the local 3B model has two failure modes. It usually refuses (safe, 7 of 16), and sometimes it states a value that is not in the documents (earlier: "28 gün" for leave, which exists nowhere in the text). The prompt rules reduced wrong answers to 0 in our runs, but a 16-question set cannot prove it stays 0. The check is a safety net for the unwanted case, not a way to get more answers.

Constraints that already exist and must still hold:
- Confidential chunks never reach the hosted model (ADR-0005, option B). A retry may not break this.
- Hosted quota is limited and a hosted call can fail (fallback to local exists).
- Embeddings stay local (rule 2). The check must not send documents anywhere new.

## Options for "supported by the chunks"

| | Method | Catches | Misses | Cost / risk |
|---|---|---|---|---|
| A | **Value check (no model):** take the numbers, amounts, times and percentages from the answer and require each one in the chunks the answering model saw (or in the question) | invented values like "28 gün" | wrong value that does exist in the text (picked 20 instead of 25 from a bracket table); invented words | free, deterministic, local, safe for confidential documents; false positives when the answer computes a new number |
| B | **Judge model:** ask a model "is this answer fully supported by these documents? yes/no" | both kinds, in theory | a 3B judge is weak and agrees with its own answer; hosted judge costs quota and sends the context to Gemini | one extra call per answer; confidential case cannot use hosted |
| C | **Embedding similarity** answer vs chunks | nothing useful | same topic does not mean same fact | cheap but measures the wrong thing |

## Proposal

Start with **A**, as a small pure class in Core (`GroundingCheck`, no I/O, like `ModelRouter`). Add B later only if the Q2 evaluation set shows wrong answers that A lets through; do not build it on a guess.

### The check

`GroundingCheck.Verify(answer, question, chunks) -> GroundingResult(Supported, UnsupportedValues)`

- Extracts value tokens from the answer: digit sequences with optional decimal part, thousands separators, `%`, currency, `HH:MM`. Number words ("four") are ignored.
- Normalizes both sides before comparing: `31,5` = `31.5`, `100,000` = `100000`, `%7,5` = `7.5%`.
- A value is supported if it appears in the text of the chunks that the answering model actually saw, or in the question (an answer that repeats "5 years" from the question is fine).
- The answer is supported when every extracted value is supported. An answer with no values is supported (the check says nothing about it).
- Known blind spot, documented: a value that exists in the chunks but is the wrong one.

### Where it runs

In `RagAnswerer`, after the model answered and the refusal marker check, before building Sources:

1. `Supported` -> return the answer as today.
2. Not supported and the answer came from the **local** model, and routing allows hosted (quota available, hosted configured, not `SENSITIVE_LOCAL`) -> **one** retry on hosted. The retry sets a new flag on the routing request, `PreviousAnswerUnsupported`; `ModelRouter` (still pure) answers it with reason `UNSUPPORTED_HOSTED`. The hosted prompt is built without withheld chunks, and the hosted answer is checked against those same kept chunks.
3. Not supported and no retry possible, or the hosted answer also fails -> return the fixed not-found message (`Grounded: false`, no sources). Same principle as the golden test: correct or refused, never confidently wrong.

The CLI line shows the escalation, for example `[hosted: UNSUPPORTED_HOSTED]`, and a refusal caused by the check shows `[local: UNSUPPORTED_REFUSED]`, so the user can tell it from a retrieval miss.

Not covered: an answer that came from hosted on the first attempt is checked too (step 3 applies, no second retry).

## Tests (written first)

Pure unit tests for `GroundingCheck`:
- value in chunk -> supported; invented value -> unsupported, and it is named
- decimal comma vs dot, thousands separator, `%` before or after the number, `22:00`
- value only in the question -> supported
- no values in the answer -> supported
- value only in a chunk the model did not see (withheld) -> unsupported

Router tests: unsupported + hosted allowed -> hosted `UNSUPPORTED_HOSTED`; confidential / no quota / no hosted / already hosted -> no retry.

`RagAnswerer` tests with fake chat clients: invented value then hosted correct -> hosted answer, exactly 2 calls; both wrong -> not-found message, no sources; sensitive question -> never a hosted call; confidential chunk text never in the retry messages.

Real data (not new tests, a measurement): run the check over all answers the local model and Gemini gave to the 16 golden questions in both languages. Target: **0 false positives** on the answers that are correct today. If an answer that is correct today fails the check, the extraction rules change, not the data.

## Consequences

- Extra hosted call only on failure, so the quota cost is small; latency is local call plus hosted call in that case.
- A wrong answer that uses a value present in the documents still gets through. We say so in the README instead of claiming grounding is solved.
- Answers that compute a new number (a sum) are refused. Accepted: the prompt tells the model to quote, and a refusal is the safe side.
- The honest limit: today's golden set has 0 wrong answers, so it cannot show the check helping. Its value is shown by the unit tests with injected wrong answers; evidence on real traffic needs the Q2 evaluation set.

## Decisions (taken as recommended)

1. Method A first; a judge model (B) only if measurements ask for it.
2. When the check fails and no retry is possible: refuse with the not-found message.
3. One hosted retry per failed local answer is acceptable for the quota.

## Findings from the implementation

- **First measurement found a false alarm.** The first version only compared digits. The local model answered the Turkish RTO question with "4 saat" while the document says "four hours", and the check called "4" unsupported. A correct answer would have been refused. Fix: a number written as a word in the documents or the question (English and Turkish, 0-99, "twenty-four", "yirmi dört") also supports the digits. The Turkish word "on" (ten) is read only in text that looks Turkish, because in English it is a preposition. Number words in the *answer* are still ignored.
- **Measurement (`GroundingFalsePositiveTests`, real retrieval, raw model answers):** every answer that is correct today passes the check: local model 16 of 16 questions (3 clean runs; 9 correct, 7 model refusals, 0 flagged), Gemini 16 of 16 (all correct). Target was 0 false alarms; reached. This test stays as a regression guard: a change to the extraction rules that refuses a correct answer fails it.
- **Routing details:** the retry uses reason code `UNSUPPORTED_HOSTED`; it never falls back to the local model if hosted fails (the local answer was the problem), and the answerer then refuses. `UNSUPPORTED_BLOCKED` (no hosted, no quota, or best chunk confidential) never calls any model. A refusal by the check shows `UNSUPPORTED_REFUSED` in the CLI line.
- **Check scope:** against the chunks the answering model actually saw. For a hosted answer the withheld confidential chunks are excluded, so a value that exists only in a withheld document is unsupported.
- **Not shown yet on real traffic:** today's golden set has no wrong local answer, so the retry path is proven by unit tests with injected wrong answers, not by a real escalation. Real evidence needs the Q2 evaluation set.
