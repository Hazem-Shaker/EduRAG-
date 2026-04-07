namespace RAG.Models;

public class RagChatViewModel
{
    public string ConversationId { get; set; } = "";

    public string SourceFileName { get; set; } = "";

    public IReadOnlyList<RagChatMessageViewModel> Messages { get; set; } = [];

    public string RequestVerificationToken { get; set; } = "";
}

public class RagChatMessageViewModel
{
    public string Role { get; set; } = "";

    public string Content { get; set; } = "";

    /// <summary>Stored retrieval similarity for assistant replies; null if not persisted (older chats).</summary>
    public IReadOnlyList<double>? SimilarityPercents { get; set; }
}
