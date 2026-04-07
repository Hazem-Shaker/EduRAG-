namespace RAG.Models;

public class RagShellViewModel
{
    public IReadOnlyList<ConversationListItemViewModel> Conversations { get; set; } = [];

    public string? ActiveConversationId { get; set; }

    public RagChatViewModel? Chat { get; set; }

    public bool ShowUploadPanel { get; set; }

    public string RequestVerificationToken { get; set; } = "";

    public string? UploadError { get; set; }

    /// <summary>Human-readable max upload size from config (e.g. "50 MB").</summary>
    public string MaxUploadSizeHint { get; set; } = "";
}
