using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RAG.Models;
using RAG.Models.Mongo;
using RAG.Services;

namespace RAG.Controllers;

public class RagController : Controller
{
    private readonly IDocumentIngestionService _ingestion;
    private readonly IRagChatService _ragChat;
    private readonly IConversationRepository _conversations;
    private readonly IAntiforgery _antiforgery;
    private readonly IOptions<RagOptions> _ragOptions;

    public RagController(
        IDocumentIngestionService ingestion,
        IRagChatService ragChat,
        IConversationRepository conversations,
        IAntiforgery antiforgery,
        IOptions<RagOptions> ragOptions)
    {
        _ingestion = ingestion;
        _ragChat = ragChat;
        _conversations = conversations;
        _antiforgery = antiforgery;
        _ragOptions = ragOptions;
    }

    private string MaxUploadSizeHint()
    {
        var bytes = Math.Max(1L, _ragOptions.Value.MaxUploadBytes);
        return bytes >= 1_048_576
            ? $"{bytes / 1_048_576} MB"
            : $"{Math.Max(1L, bytes / 1024)} KB";
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? id, CancellationToken cancellationToken)
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        var token = tokens.RequestToken ?? "";
        var convs = await _conversations.ListSummariesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(id))
        {
            return View("Shell", new RagShellViewModel
            {
                Conversations = convs,
                ActiveConversationId = null,
                Chat = null,
                ShowUploadPanel = true,
                RequestVerificationToken = token,
                MaxUploadSizeHint = MaxUploadSizeHint()
            });
        }

        var conversation = await _conversations.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (conversation == null)
            return RedirectToRoute("rag_index");

        var chatVm = new RagChatViewModel
        {
            ConversationId = conversation.Id,
            SourceFileName = conversation.SourceFileName,
            RequestVerificationToken = token,
            Messages = conversation.Messages.Select(MapMessage).ToList()
        };

        return View("Shell", new RagShellViewModel
        {
            Conversations = convs,
            ActiveConversationId = conversation.Id,
            Chat = chatVm,
            ShowUploadPanel = false,
            RequestVerificationToken = token,
            MaxUploadSizeHint = MaxUploadSizeHint()
        });
    }

    /// <summary>Always show the upload screen so each new chat starts with a file.</summary>
    [HttpGet]
    public IActionResult New() => RedirectToRoute("rag_index");

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(52_428_800)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken cancellationToken)
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        var token = tokens.RequestToken ?? "";
        var convs = await _conversations.ListSummariesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        async Task<IActionResult> UploadFailedAsync(string message)
        {
            ModelState.AddModelError(string.Empty, message);
            return View("Shell", new RagShellViewModel
            {
                Conversations = convs,
                ActiveConversationId = null,
                Chat = null,
                ShowUploadPanel = true,
                RequestVerificationToken = token,
                UploadError = message,
                MaxUploadSizeHint = MaxUploadSizeHint()
            });
        }

        if (file == null || file.Length == 0)
            return await UploadFailedAsync("Choose a file to upload.").ConfigureAwait(false);

        try
        {
            var newId = await _ingestion.IngestAsync(file, cancellationToken).ConfigureAwait(false);
            return RedirectToRoute("rag_index", new { id = newId });
        }
        catch (Exception ex)
        {
            return await UploadFailedAsync(ex.Message).ConfigureAwait(false);
        }
    }

    [HttpGet]
    public Task<IActionResult> Chat(string id, CancellationToken cancellationToken) =>
        Task.FromResult<IActionResult>(RedirectToRoute("rag_index", new { id }));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send([FromForm] string? conversationId, [FromForm] string? message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
            return Json(new { ok = false, error = "Missing conversation id." });

        if (string.IsNullOrWhiteSpace(message))
            return Json(new { ok = false, error = "Message is required." });

        try
        {
            var result = await _ragChat.SendAsync(conversationId, message, cancellationToken).ConfigureAwait(false);
            return Json(new { ok = true, reply = result.Reply, similarityPercents = result.SimilarityPercents });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    private static RagChatMessageViewModel MapMessage(ChatMessageEntity m) =>
        new()
        {
            Role = m.Role,
            Content = m.Content,
            SimilarityPercents = m.SimilarityPercents
        };
}
