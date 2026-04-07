namespace RAG.Models;

public class ConversationListItemViewModel
{
    public string Id { get; set; } = "";

    public string Title { get; set; } = "";

    public string Preview { get; set; } = "";

    public DateTime LastActivityAt { get; set; }

    public bool HasNoMessages { get; set; }
}
