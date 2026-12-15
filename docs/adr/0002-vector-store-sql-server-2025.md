# ADR-0002: Use SQL Server 2025 native vectors as the vector store

- **Status:** Accepted
- **Date:** 2026-12-15
- **Deciders:** Kadir Turan

## Context
The RAG pipeline needs to store document chunks with embeddings and run similarity search. The development machine already runs a SQL Server 2025 instance (Developer Edition), which provides the native `VECTOR` data type and the `VECTOR_DISTANCE` function. The alternative is PostgreSQL with the `pgvector` extension, which would add a Docker dependency.

The dataset is small (about 20 documents, a few hundred chunks), and the project is a public learning and portfolio repository.

## Decision
Store chunks and embeddings in **SQL Server 2025** using `VECTOR(n)` columns and exact search with `VECTOR_DISTANCE`. The vector store sits behind an interface (`IChunkStore`) so another implementation can be added.

Approximate vector indexes are **not used initially**. At this scale exact search is fast enough, and index features are newer and should be evaluated against current documentation before adoption.

## Alternatives considered
- **PostgreSQL + pgvector:** very common in the AI ecosystem and mature, with approximate indexes. Rejected for now: needs a Docker container and a second database technology for little benefit at this size.
- **Dedicated vector databases:** unnecessary operational overhead for this scale.

## Consequences
- (+) No extra infrastructure; T-SQL and EF Core/ADO.NET skills carry over; relational data and vectors live together (metadata filters in one query).
- (+) The `IChunkStore` interface allows adding a pgvector implementation later as a comparison, which can become an article.
- (−) Vector-index support in SQL Server is younger, so large-scale behaviour is untested here.
- (−) Embedding dimension is fixed in the column type. Changing the embedding model (for example `nomic-embed-text`, 768 dimensions) requires a migration and re-embedding.
- (−) Public readers need SQL Server 2025 to run the project. Setup notes belong in the README.
- (verified) `Microsoft.Data.SqlClient` 8.0.0 passes vectors natively through `Microsoft.Data.SqlTypes.SqlVector<float>` with `SqlDbType.Vector`; no JSON `CAST` workaround is needed. Cosine similarity is computed as `1 - VECTOR_DISTANCE('cosine', ...)`.
