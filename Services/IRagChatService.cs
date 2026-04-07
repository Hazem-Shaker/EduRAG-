using RAG.Models;

namespace RAG.Services;

public interface IRagChatService
{
    Task<RagChatResult> SendAsync(string conversationId, string userMessage, CancellationToken cancellationToken = default);
}
