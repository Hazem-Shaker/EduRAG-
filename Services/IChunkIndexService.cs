namespace RAG.Services;

/// <summary>Chunks text, generates embeddings, and inserts <c>document_chunks</c> for a conversation.</summary>
public interface IChunkIndexService
{
    Task IndexChunksAsync(
        string conversationId,
        IReadOnlyList<string> chunkTexts,
        string sourceLabelForChunks,
        CancellationToken cancellationToken = default);
}
