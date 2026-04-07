namespace RAG.Services;

public interface IFileTextExtractor
{
    bool SupportsExtension(string extension);

    Task<string> ExtractAsync(string fullPath, CancellationToken cancellationToken = default);
}
