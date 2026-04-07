using MongoDB.Bson;
using MongoDB.Driver;
using RAG.Models.Mongo;

namespace RAG.Services;

public class DocumentChunkRepository : IDocumentChunkRepository
{
    private readonly IMongoCollection<DocumentChunkEntity> _collection;

    public DocumentChunkRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<DocumentChunkEntity>("document_chunks");
    }

    public Task InsertManyAsync(IEnumerable<DocumentChunkEntity> chunks, CancellationToken cancellationToken = default) =>
        _collection.InsertManyAsync(chunks, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<DocumentChunkEntity>> ListByConversationAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        var list = await _collection
            .Find(c => c.ConversationId == conversationId)
            .SortBy(c => c.ChunkIndex)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return list;
    }

    public async Task<IReadOnlyList<DocumentChunkEntity>> VectorSearchAsync(
        string conversationId,
        IReadOnlyList<float> queryVector,
        string indexName,
        string embeddingPath,
        string conversationIdPath,
        int limit,
        int numCandidates,
        CancellationToken cancellationToken = default)
    {
        if (queryVector.Count == 0)
            return [];

        var queryBson = new BsonArray(queryVector.Select(f => new BsonDouble(f)));
        var filter = new BsonDocument(conversationIdPath, conversationId);

        var vectorSearch = new BsonDocument
        {
            { "index", indexName },
            { "path", embeddingPath },
            { "queryVector", queryBson },
            { "numCandidates", numCandidates },
            { "limit", limit },
            { "filter", filter }
        };

        var stage = new BsonDocument("$vectorSearch", vectorSearch);
        var pipeline = new[] { stage };

        var list = await _collection
            .Aggregate<DocumentChunkEntity>(pipeline, cancellationToken: cancellationToken)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return list;
    }
}
