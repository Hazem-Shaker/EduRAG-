using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.Embeddings;
using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public class ChunkIndexService : IChunkIndexService
{
    private readonly IOptions<RagOptions> _options;
    private readonly IDocumentChunkRepository _chunks;
    private readonly ITextEmbeddingGenerationService _embeddings;

    public ChunkIndexService(
        IOptions<RagOptions> options,
        IDocumentChunkRepository chunks,
        ITextEmbeddingGenerationService embeddings)
    {
        _options = options;
        _chunks = chunks;
        _embeddings = embeddings;
    }

    public async Task IndexChunksAsync(
        string conversationId,
        IReadOnlyList<string> chunkTexts,
        string sourceLabelForChunks,
        CancellationToken cancellationToken = default)
    {
        if (chunkTexts.Count == 0)
            return;

        var opt = _options.Value;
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
                ConversationId = conversationId,
                ChunkIndex = i,
                Text = chunkTexts[i],
                Embedding = [.. vec],
                SourceFileName = sourceLabelForChunks
            });
        }

        await _chunks.InsertManyAsync(entities, cancellationToken).ConfigureAwait(false);
    }
}
