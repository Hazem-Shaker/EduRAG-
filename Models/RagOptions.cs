namespace RAG.Models;

public class RagOptions
{
    public const string SectionName = "Rag";

    public string UploadPath { get; set; } = "Data/Uploads";

    public long MaxUploadBytes { get; set; } = 50 * 1024 * 1024;

    public int ChunkMaxTokens { get; set; } = 512;

    public int ChunkOverlapTokens { get; set; } = 64;

    public int TopK { get; set; } = 5;

    public int MaxHistoryMessages { get; set; } = 40;

    public int MaxHistoryChars { get; set; } = 24_000;

    public int EmbeddingBatchSize { get; set; } = 64;

    /// <summary>
    /// Atlas Vector Search index name on <c>document_chunks</c> (e.g. <c>vector_index</c>). Leave empty to load all chunks and rank in-process.
    /// Cosine similarity and <see cref="VectorSearchNumDimensions"/> are defined on the Atlas index, not in the query.
    /// </summary>
    public string? AtlasVectorSearchIndex { get; set; }

    /// <summary>
    /// Must match the Atlas vector index <c>numDimensions</c> (e.g. 1536 for <c>text-embedding-3-small</c>). Used for validation/logging only.
    /// </summary>
    public int VectorSearchNumDimensions { get; set; } = 1536;

    /// <summary>
    /// Candidate pool size for $vectorSearch (Atlas recommends ≥ 20 × limit). Ignored when <see cref="AtlasVectorSearchIndex"/> is not set.
    /// </summary>
    public int VectorSearchNumCandidates { get; set; } = 150;

    /// <summary>
    /// BSON field path for embeddings in <c>document_chunks</c> (must match the vector field path in the Atlas index, e.g. <c>embedding</c>).
    /// </summary>
    public string VectorSearchEmbeddingPath { get; set; } = "embedding";

    /// <summary>
    /// BSON field path for conversation id in filters (must match stored documents).
    /// </summary>
    public string VectorSearchConversationIdPath { get; set; } = "ConversationId";
}
