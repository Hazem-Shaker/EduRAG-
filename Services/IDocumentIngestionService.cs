namespace RAG.Services;

public interface IDocumentIngestionService
{
    Task<string> IngestAsync(IFormFile file, CancellationToken cancellationToken = default);
}
