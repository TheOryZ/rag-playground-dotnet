-- Chunk storage for RAG (ADR-0002). Requires SQL Server 2025 (native VECTOR type).
-- {{DIMENSIONS}} is replaced with the embedding size (768 for nomic-embed-text, 1024 for bge-m3).
-- Changing the embedding model means a new database (or a migration) and re-embedding.
IF OBJECT_ID(N'dbo.Chunks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Chunks
    (
        Id          bigint        IDENTITY(1,1) NOT NULL CONSTRAINT PK_Chunks PRIMARY KEY,
        SourcePath  nvarchar(400) NOT NULL,
        Category    nvarchar(50)  NOT NULL,
        Heading     nvarchar(400) NOT NULL,
        ChunkIndex  int           NOT NULL,
        Content     nvarchar(max) NOT NULL,
        ContentHash char(64)      NOT NULL,
        Embedding   vector({{DIMENSIONS}}) NOT NULL,
        CONSTRAINT UQ_Chunks_Source_Index UNIQUE (SourcePath, ChunkIndex)
    );
END
