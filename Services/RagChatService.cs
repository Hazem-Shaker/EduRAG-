using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Embeddings;
using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public class RagChatService : IRagChatService
{
    private readonly IOptions<RagOptions> _options;
    private readonly IConversationRepository _conversations;
    private readonly IDocumentChunkRepository _chunks;
    private readonly IChatCompletionService _chat;
    private readonly ITextEmbeddingGenerationService _embeddings;
    private readonly ILogger<RagChatService> _logger;

    public RagChatService(
        IOptions<RagOptions> options,
        IConversationRepository conversations,
        IDocumentChunkRepository chunks,
        IChatCompletionService chat,
        ITextEmbeddingGenerationService embeddings,
        ILogger<RagChatService> logger)
    {
        _options = options;
        _conversations = conversations;
        _chunks = chunks;
        _chat = chat;
        _embeddings = embeddings;
        _logger = logger;
    }

    public async Task<RagChatResult> SendAsync(string conversationId, string userMessage, CancellationToken cancellationToken = default)
    {
        var opt = _options.Value;
        var conversation = await _conversations.GetByIdAsync(conversationId, cancellationToken).ConfigureAwait(false);
        if (conversation == null)
            throw new InvalidOperationException("Conversation was not found.");

        if (string.IsNullOrWhiteSpace(userMessage))
            throw new InvalidOperationException("Message cannot be empty.");

        var queryEmbeddings = await _embeddings.GenerateEmbeddingsAsync([userMessage.Trim()], cancellationToken: cancellationToken).ConfigureAwait(false);
        var queryMemory = queryEmbeddings[0];
        var queryVector = queryMemory.ToArray();

        var scoredChunks = await RetrieveScoredChunksAsync(conversationId, queryMemory, queryVector, opt, cancellationToken).ConfigureAwait(false);
        var similarityPercents = scoredChunks.Select(s => Math.Round(s.Score * 100.0, 1)).ToList();

        var contextBlocks = scoredChunks.Select(s => s.Text).ToList();
        var contextText = contextBlocks.Count == 0
            ? "(No retrieved chunks — answer from general knowledge if needed, and say context was empty.)"
            : string.Join("\n\n---\n\n", contextBlocks.Select((c, i) => $"[Chunk {i + 1}]\n{c}"));

        var systemPrompt =
            "You are a helpful assistant. Use the following excerpts from the user's uploaded document when they are relevant. " +
            "If the answer is not in the context, say so and answer generally if appropriate.\n\n" +
            "Context:\n" + contextText;

        var historyMessages = TruncateHistory(conversation.Messages, opt);

        var history = new ChatHistory();
        history.AddSystemMessage(systemPrompt);
        foreach (var m in historyMessages)
        {
            if (m.Role.Equals("user", StringComparison.OrdinalIgnoreCase))
                history.AddUserMessage(m.Content);
            else if (m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase))
                history.AddAssistantMessage(m.Content);
        }

        history.AddUserMessage(userMessage.Trim());

        var reply = await _chat.GetChatMessageContentAsync(history, cancellationToken: cancellationToken).ConfigureAwait(false);
        var assistantText = reply.Content ?? string.Empty;

        var toStore = new List<ChatMessageEntity>
        {
            new() { Role = "user", Content = userMessage.Trim(), Timestamp = DateTime.UtcNow },
            new()
            {
                Role = "assistant",
                Content = assistantText,
                Timestamp = DateTime.UtcNow,
                SimilarityPercents = similarityPercents.Count > 0 ? similarityPercents : null
            }
        };

        await _conversations.AppendMessagesAsync(conversationId, toStore, cancellationToken).ConfigureAwait(false);

        return new RagChatResult { Reply = assistantText, SimilarityPercents = similarityPercents };
    }

    private readonly record struct ScoredChunk(string Text, float Score);

    private async Task<List<ScoredChunk>> RetrieveScoredChunksAsync(
        string conversationId,
        ReadOnlyMemory<float> queryMemory,
        float[] queryVector,
        RagOptions opt,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(opt.AtlasVectorSearchIndex))
        {
            try
            {
                if (opt.VectorSearchNumDimensions > 0 && queryVector.Length != opt.VectorSearchNumDimensions)
                {
                    _logger.LogWarning(
                        "Query embedding length {Actual} does not match Rag:VectorSearchNumDimensions {Expected}; Atlas index expects cosine search on that width.",
                        queryVector.Length,
                        opt.VectorSearchNumDimensions);
                }

                var numCandidates = Math.Max(opt.VectorSearchNumCandidates, opt.TopK * 20);
                var hits = await _chunks.VectorSearchAsync(
                    conversationId,
                    queryVector,
                    opt.AtlasVectorSearchIndex!,
                    opt.VectorSearchEmbeddingPath,
                    opt.VectorSearchConversationIdPath,
                    opt.TopK,
                    numCandidates,
                    cancellationToken).ConfigureAwait(false);

                var qSpan = queryMemory.Span;
                var atlasScored = new List<ScoredChunk>();
                foreach (var c in hits)
                {
                    if (string.IsNullOrWhiteSpace(c.Text))
                        continue;
                    var score = c.Embedding.Count == 0
                        ? 0f
                        : CosineSimilarity(qSpan, CollectionsMarshal.AsSpan(c.Embedding));
                    atlasScored.Add(new ScoredChunk(c.Text, score));
                }

                atlasScored = atlasScored.OrderByDescending(x => x.Score).Take(opt.TopK).ToList();
                if (atlasScored.Count > 0)
                    return atlasScored;

                _logger.LogWarning("Atlas $vectorSearch returned no chunks; falling back to in-memory cosine similarity.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Atlas $vectorSearch failed; falling back to in-memory cosine similarity.");
            }
        }

        var storedChunks = await _chunks.ListByConversationAsync(conversationId, cancellationToken).ConfigureAwait(false);
        return SelectTopKScored(storedChunks, queryMemory, opt.TopK);
    }

    private static List<ScoredChunk> SelectTopKScored(IReadOnlyList<DocumentChunkEntity> chunks, ReadOnlyMemory<float> query, int k)
    {
        if (chunks.Count == 0 || k <= 0)
            return [];

        var q = query.Span;
        var scored = new List<(DocumentChunkEntity Chunk, float Score)>();
        foreach (var c in chunks)
        {
            if (c.Embedding.Count == 0)
                continue;
            scored.Add((c, CosineSimilarity(q, CollectionsMarshal.AsSpan(c.Embedding))));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(k)
            .Select(x => new ScoredChunk(x.Chunk.Text ?? "", x.Score))
            .Where(x => !string.IsNullOrWhiteSpace(x.Text))
            .ToList();
    }

    private static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length || a.Length == 0)
            return 0f;

        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i];
            var y = b[i];
            dot += x * y;
            na += x * x;
            nb += y * y;
        }

        var denom = Math.Sqrt(na) * Math.Sqrt(nb);
        return denom < 1e-12 ? 0f : (float)(dot / denom);
    }

    private static List<ChatMessageEntity> TruncateHistory(IReadOnlyList<ChatMessageEntity> messages, RagOptions opt)
    {
        var list = messages.Where(m =>
            m.Role.Equals("user", StringComparison.OrdinalIgnoreCase) ||
            m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)).ToList();

        while (list.Count > opt.MaxHistoryMessages)
            list.RemoveAt(0);

        while (list.Count > 0)
        {
            var total = list.Sum(m => m.Content.Length);
            if (total <= opt.MaxHistoryChars)
                break;
            list.RemoveAt(0);
        }

        return list;
    }
}
