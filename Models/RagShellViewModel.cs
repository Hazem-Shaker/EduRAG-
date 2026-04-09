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

    /// <summary>True when <c>ConnectionStrings:EducationalSql</c> is set (database chat button shown).</summary>
    public bool DatabaseChatAvailable { get; set; }
}
