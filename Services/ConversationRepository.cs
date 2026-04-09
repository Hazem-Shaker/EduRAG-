using MongoDB.Driver;
using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public class ConversationRepository : IConversationRepository
{
    private readonly IMongoCollection<ConversationEntity> _collection;

    public ConversationRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<ConversationEntity>("conversations");
    }

    public async Task<ConversationEntity?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
        await _collection.Find(c => c.Id == id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public Task InsertAsync(ConversationEntity conversation, CancellationToken cancellationToken = default) =>
        _collection.InsertOneAsync(conversation, cancellationToken: cancellationToken);

    public async Task AppendMessagesAsync(string conversationId, IReadOnlyList<ChatMessageEntity> messages, CancellationToken cancellationToken = default)
    {
        if (messages.Count == 0)
            return;

        var update = Builders<ConversationEntity>.Update
            .PushEach(c => c.Messages, messages)
            .Set(c => c.LastActivityAt, DateTime.UtcNow);
        await _collection.UpdateOneAsync(c => c.Id == conversationId, update, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConversationListItemViewModel>> ListSummariesAsync(int limit = 80, CancellationToken cancellationToken = default)
    {
        var all = await _collection.Find(FilterDefinition<ConversationEntity>.Empty).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ordered = all
            .OrderByDescending(c => c.CreatedAt)
            .Take(limit)
            .Select(c =>
            {
                var msgs = c.Messages ?? [];
                var last = msgs.Count > 0 ? msgs[^1] : null;
                var preview = last != null
                    ? (last.Content.Length > 72 ? last.Content[..72] + "…" : last.Content)
                    : "Waiting for first message…";
                var sort = c.LastActivityAt == default ? c.CreatedAt : c.LastActivityAt;
                var defaultTitle = c.SourceKind == ConversationSourceKind.SqlDatabase
                    ? "Educational database"
                    : "Chat";
                return new ConversationListItemViewModel
                {
                    Id = c.Id,
                    Title = string.IsNullOrWhiteSpace(c.SourceFileName) ? defaultTitle : c.SourceFileName,
                    Preview = preview.ReplaceLineEndings(" "),
                    LastActivityAt = sort,
                    HasNoMessages = msgs.Count == 0
                };
            })
            .ToList();
        return ordered;
    }

    public async Task<ConversationEntity?> FindFirstEmptyConversationAsync(CancellationToken cancellationToken = default)
    {
        var emptyFilter = Builders<ConversationEntity>.Filter.Size(c => c.Messages, 0);
        var list = await _collection.Find(emptyFilter).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (list.Count == 0)
            return null;
        return list
            .OrderByDescending(c => c.LastActivityAt == default ? c.CreatedAt : c.LastActivityAt)
            .First();
    }
}
