# Article plan: RAG chunking strategies, measured instead of guessed

**Status:** outline only. The article is written after the experiments below have real numbers.
**Target:** Medium (full article), LinkedIn (short summary). **Timing:** after the eval set exists (Q2); the baseline chunker from Task 1 is the starting point.

## Thesis
Chunking is the cheapest RAG setting to change and one of the most expensive to get wrong. Most advice gives defaults ("500 tokens, 10-20% overlap"). This article tests a few defaults on one small, known dataset and reports what actually changed.

## Outline
1. **The problem in one example:** a sentence cut in half ("receive" / "24 working days") and the question that no single chunk can answer.
2. **Strategies compared**
   - Fixed-size characters (baseline, the naive way)
   - Paragraph-aware (pack whole paragraphs up to a limit)
   - Structure-aware (split on markdown headings first, then paragraphs) - what this project uses
   - Overlap: 0 / 100 / 160 characters, applied only inside oversized paragraphs
   - Heading prefix on every chunk (contextual chunking) on/off
3. **How I measured:** 30-50 golden questions on the synthetic Kestrel Haul dataset; metrics: hit@k (is the right chunk in the top k?), chunks produced, average chunk length, duplicate results in top k.
4. **Results:** one table, then what surprised me (including anything that did *not* help).
5. **What I would use and why**, plus the limits of this experiment (tiny dataset, one embedding model, characters instead of tokens).
6. **Code:** link to the repo; the chunker is ~100 lines.

## Rules for this article
- Only report numbers I actually measured; no borrowed benchmarks presented as mine.
- No company data: the dataset is synthetic and says so.
- Show at least one failure (a question the best strategy still got wrong).
