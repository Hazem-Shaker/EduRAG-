using RAG.Models.Mongo;

namespace RAG.Services;

public interface IDocumentChunkRepository
{
    Task InsertManyAsync(IEnumerable<DocumentChunkEntity> chunks, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentChunkEntity>> ListByConversationAsync(string conversationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// MongoDB Atlas $vectorSearch (requires a vector index on the embedding path). Scoped to one conversation via filter.
    /// </summary>
    Task<IReadOnlyList<DocumentChunkEntity>> VectorSearchAsync(
        string conversationId,
        IReadOnlyList<float> queryVector,
        string indexName,
        string embeddingPath,
        string conversationIdPath,
        int limit,
        int numCandidates,
        CancellationToken cancellationToken = default);
}
