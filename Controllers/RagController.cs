using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using RAG.Models;
using RAG.Models.Mongo;
using RAG.Services;

namespace RAG.Controllers;

public class RagController : Controller
{
    private readonly IDocumentIngestionService _ingestion;
    private readonly ISqlSchemaIngestionService _sqlSchemaIngestion;
    private readonly IRagChatService _ragChat;
    private readonly IConversationRepository _conversations;
    private readonly IAntiforgery _antiforgery;
    private readonly IOptions<RagOptions> _ragOptions;
    private readonly IConfiguration _configuration;

    public RagController(
        IDocumentIngestionService ingestion,
        ISqlSchemaIngestionService sqlSchemaIngestion,
        IRagChatService ragChat,
        IConversationRepository conversations,
        IAntiforgery antiforgery,
        IOptions<RagOptions> ragOptions,
        IConfiguration configuration)
    {
        _ingestion = ingestion;
        _sqlSchemaIngestion = sqlSchemaIngestion;
        _ragChat = ragChat;
        _conversations = conversations;
        _antiforgery = antiforgery;
        _ragOptions = ragOptions;
        _configuration = configuration;
    }

    private bool DatabaseChatAvailable() =>
        !string.IsNullOrWhiteSpace(_configuration.GetConnectionString("EducationalSql"));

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
                MaxUploadSizeHint = MaxUploadSizeHint(),
                DatabaseChatAvailable = DatabaseChatAvailable()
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
            MaxUploadSizeHint = MaxUploadSizeHint(),
            DatabaseChatAvailable = DatabaseChatAvailable()
        });
    }

    /// <summary>Show new-chat screen (document upload or database).</summary>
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
                MaxUploadSizeHint = MaxUploadSizeHint(),
                DatabaseChatAvailable = DatabaseChatAvailable()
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StartDatabaseChat(CancellationToken cancellationToken)
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        var token = tokens.RequestToken ?? "";
        var convs = await _conversations.ListSummariesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        async Task<IActionResult> FailedAsync(string message)
        {
            return View("Shell", new RagShellViewModel
            {
                Conversations = convs,
                ActiveConversationId = null,
                Chat = null,
                ShowUploadPanel = true,
                RequestVerificationToken = token,
                UploadError = message,
                MaxUploadSizeHint = MaxUploadSizeHint(),
                DatabaseChatAvailable = DatabaseChatAvailable()
            });
        }

        if (!DatabaseChatAvailable())
            return await FailedAsync("Database chat is not available. Set ConnectionStrings:EducationalSql in appsettings.Secrets.json.").ConfigureAwait(false);

        try
        {
            var newId = await _sqlSchemaIngestion.IngestSchemaAsync(cancellationToken).ConfigureAwait(false);
            return RedirectToRoute("rag_index", new { id = newId });
        }
        catch (Exception ex)
        {
            return await FailedAsync(ex.Message).ConfigureAwait(false);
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
