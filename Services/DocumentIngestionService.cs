using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.Embeddings;
using Microsoft.SemanticKernel.Text;
using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public class DocumentIngestionService : IDocumentIngestionService
{
    private static readonly TextChunker.TokenCounter RoughTokenCount = s => Math.Max(1, s.Length / 4);

    private readonly IWebHostEnvironment _env;
    private readonly IOptions<RagOptions> _options;
    private readonly IFileTextExtractor _textExtractor;
    private readonly IConversationRepository _conversations;
    private readonly IDocumentChunkRepository _chunks;
    private readonly ITextEmbeddingGenerationService _embeddings;
    private readonly ILogger<DocumentIngestionService> _logger;

    public DocumentIngestionService(
        IWebHostEnvironment env,
        IOptions<RagOptions> options,
        IFileTextExtractor textExtractor,
        IConversationRepository conversations,
        IDocumentChunkRepository chunks,
        ITextEmbeddingGenerationService embeddings,
        ILogger<DocumentIngestionService> logger)
    {
        _env = env;
        _options = options;
        _textExtractor = textExtractor;
        _conversations = conversations;
        _chunks = chunks;
        _embeddings = embeddings;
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

        var chunkTexts = ChunkText(text, opt);
        _logger.LogInformation("Ingested {StoredAs} (original {Original}) into {Count} chunks for conversation {Id}", storedFileName, originalFileName, chunkTexts.Count, conversation.Id);

        await _conversations.InsertAsync(conversation, cancellationToken).ConfigureAwait(false);

        var batchSize = Math.Max(1, opt.EmbeddingBatchSize);
        var allEmbeddings = new List<ReadOnlyMemory<float>>();
        for (var i = 0; i < chunkTexts.Count; i += batchSize)
        {
            var batch = chunkTexts.Skip(i).Take(batchSize).ToList();
            var embeddings = await _embeddings.GenerateEmbeddingsAsync(batch, cancellationToken: cancellationToken).ConfigureAwait(false);
            allEmbeddings.AddRange(embeddings);
        }

        var entities = new List<DocumentChunkEntity>();
        for (var i = 0; i < chunkTexts.Count; i++)
        {
            var vec = allEmbeddings[i].ToArray();
            entities.Add(new DocumentChunkEntity
            {
                ConversationId = conversation.Id,
                ChunkIndex = i,
                Text = chunkTexts[i],
                Embedding = [.. vec],
                SourceFileName = conversation.SourceFileName
            });
        }

        if (entities.Count > 0)
            await _chunks.InsertManyAsync(entities, cancellationToken).ConfigureAwait(false);

        return conversation.Id;
    }

    private static List<string> ChunkText(string text, RagOptions opt)
    {
        var lines = TextChunker.SplitPlainTextLines(text, opt.ChunkMaxTokens, RoughTokenCount);
        var paragraphs = TextChunker.SplitPlainTextParagraphs(
            lines,
            opt.ChunkMaxTokens,
            opt.ChunkOverlapTokens,
            chunkHeader: "",
            RoughTokenCount);

        var result = paragraphs.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
        if (result.Count > 0)
            return result;

        return [text.Trim()];
    }
}
