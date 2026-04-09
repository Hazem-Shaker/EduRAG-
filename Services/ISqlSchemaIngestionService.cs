namespace RAG.Services;

public interface ISqlSchemaIngestionService
{
    /// <summary>Creates a conversation, indexes INFORMATION_SCHEMA metadata as chunks, returns conversation id.</summary>
    Task<string> IngestSchemaAsync(CancellationToken cancellationToken = default);
}
