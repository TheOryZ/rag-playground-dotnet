# ADR-0004: Use bge-m3 as the embedding model

- **Status:** Accepted
- **Date:** 2026-12-16
- **Deciders:** Kadir Turan
- **Supersedes:** the embedding choice implied in ADR-0002 (nomic-embed-text, 768 dimensions)

## Context
Users ask questions in Turkish while the documents are in English. With `nomic-embed-text` the right document was in the top 5 for only 3 of 8 Turkish questions and no score threshold could separate answerable from unrelated questions. The measurements are in `docs/experiments/turkish-retrieval.md`.

## Decision
Use **bge-m3** (multilingual, 1024 dimensions) through Ollama. Configuration: `Ollama:EmbeddingModel = bge-m3`, `Ollama:EmbeddingDimensions = 1024`, `Retrieval:MinScore = 0.45`.

| Measured on 8 answerable + 3 unrelated questions | hit@1 | hit@5 | score gap |
|---|---|---|---|
| nomic-embed-text, Turkish question | 2/8 | 3/8 | -0.028 |
| nomic-embed-text, Turkish question translated by llama3.2:3b | 7/8 | 7/8 | +0.107 |
| **bge-m3, Turkish question** | **7/8** | **8/8** | **+0.212** |
| bge-m3, English question | 8/8 | 8/8 | +0.224 |

## Alternatives considered
- **Keep nomic-embed-text and translate the question to English first.** Similar hit rate but about 300 ms more per question, and the local 3B translator sometimes answered instead of translating and invented facts. A stronger hosted translator was not tested.
- **Translate the documents to Turkish.** Doubles the document set and does not help English questions.

## Consequences
- (+) One model serves both languages, no extra model call at query time, and it also scored better on English questions here.
- (+) A readable error appears when the database was built for another vector size (`EnsureSchemaAsync` compares the column size).
- (−) Vectors are 1024-dimensional (about 1.33x storage) and ingestion took about twice as long (5.7 s vs 2.8 s for 22 documents).
- (−) Changing the embedding model always means a new database and re-ingestion, and the score threshold must be recalibrated (the scales differ: midpoint about 0.45 for bge-m3, about 0.54 for nomic).
- (−) The evidence is small (11 questions, Turkish wording not yet reviewed by a native speaker). It must be rechecked with the larger Q2 evaluation set.
- (−) The best-scoring chunk of a question is not always the one with the answer (Turkish "maximum parcel weight" ranked 4th), so `TopK = 4` stays.
