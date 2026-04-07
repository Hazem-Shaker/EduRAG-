using MongoDB.Driver;
using RAG.Models.Mongo;

namespace RAG.Services;

public class MongoIndexInitializer : IHostedService
{
    private readonly IMongoDatabase _db;
    private readonly ILogger<MongoIndexInitializer> _logger;

    public MongoIndexInitializer(IMongoDatabase db, ILogger<MongoIndexInitializer> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var chunks = _db.GetCollection<DocumentChunkEntity>("document_chunks");
        var chunkKeys = Builders<DocumentChunkEntity>.IndexKeys.Ascending(x => x.ConversationId);
        try
        {
            await chunks.Indexes.CreateOneAsync(
                new CreateIndexModel<DocumentChunkEntity>(
                    chunkKeys,
                    new CreateIndexOptions { Name = "idx_document_chunks_conversationId" }),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not create document_chunks index (it may already exist).");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
