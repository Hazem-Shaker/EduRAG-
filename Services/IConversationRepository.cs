using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public interface IConversationRepository
{
    Task<ConversationEntity?> GetByIdAsync(string id, CancellationToken cancellationToken = default);

    Task InsertAsync(ConversationEntity conversation, CancellationToken cancellationToken = default);

    Task AppendMessagesAsync(string conversationId, IReadOnlyList<ChatMessageEntity> messages, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConversationListItemViewModel>> ListSummariesAsync(int limit = 80, CancellationToken cancellationToken = default);

    /// <summary>Most recent conversation that has no user/assistant messages yet (upload done, chat not started).</summary>
    Task<ConversationEntity?> FindFirstEmptyConversationAsync(CancellationToken cancellationToken = default);
}
