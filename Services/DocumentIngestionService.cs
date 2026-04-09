using System.Globalization;
using Microsoft.Extensions.Options;
using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public class DocumentIngestionService : IDocumentIngestionService
{
    private readonly IWebHostEnvironment _env;
    private readonly IOptions<RagOptions> _options;
    private readonly IFileTextExtractor _textExtractor;
    private readonly IConversationRepository _conversations;
    private readonly IChunkIndexService _chunkIndex;
    private readonly ILogger<DocumentIngestionService> _logger;

    public DocumentIngestionService(
        IWebHostEnvironment env,
        IOptions<RagOptions> options,
        IFileTextExtractor textExtractor,
        IConversationRepository conversations,
        IChunkIndexService chunkIndex,
        ILogger<DocumentIngestionService> logger)
    {
        _env = env;
        _options = options;
        _textExtractor = textExtractor;
        _conversations = conversations;
        _chunkIndex = chunkIndex;
        _logger = logger;
    }

    public async Task<string> IngestAsync(IFormFile file, CancellationToken cancellationToken = default)
    {
        var opt = _options.Value;
        if (file.Length <= 0)
            throw new InvalidOperationException("The uploaded file is empty.");

        if (file.Length > opt.MaxUploadBytes)
            throw new InvalidOperationException($"File exceeds maximum size of {opt.MaxUploadBytes} bytes.");

        var originalFileName = Path.GetFileName(file.FileName);
        var ext = Path.GetExtension(originalFileName);
        if (!_textExtractor.SupportsExtension(ext))
            throw new NotSupportedException($"File type '{ext}' is not supported. Use .txt, .md, .pdf, or .docx.");

        var baseName = Path.GetFileNameWithoutExtension(originalFileName);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "upload";
        foreach (var c in Path.GetInvalidFileNameChars())
            baseName = baseName.Replace(c, '_');

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        var storedFileName = $"{baseName}_{stamp}{ext}";

        var now = DateTime.UtcNow;
        var conversation = new ConversationEntity
        {
            SourceKind = ConversationSourceKind.Document,
            SourceFileName = originalFileName,
            CreatedAt = now,
            LastActivityAt = now
        };

        var uploadRoot = Path.Combine(_env.ContentRootPath, opt.UploadPath, conversation.Id);
        Directory.CreateDirectory(uploadRoot);

        var fullPath = Path.Combine(uploadRoot, storedFileName);
        await using (var fs = File.Create(fullPath))
        {
            await file.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
        }

        conversation.StoredRelativePath = Path.GetRelativePath(_env.ContentRootPath, fullPath);

        var text = await _textExtractor.ExtractAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("No text could be extracted from the file.");

        var chunkTexts = RagTextChunking.ChunkPlainText(text, opt);
        _logger.LogInformation("Ingested {StoredAs} (original {Original}) into {Count} chunks for conversation {Id}", storedFileName, originalFileName, chunkTexts.Count, conversation.Id);

        await _conversations.InsertAsync(conversation, cancellationToken).ConfigureAwait(false);

        await _chunkIndex.IndexChunksAsync(conversation.Id, chunkTexts, conversation.SourceFileName, cancellationToken).ConfigureAwait(false);

        return conversation.Id;
    }
}
