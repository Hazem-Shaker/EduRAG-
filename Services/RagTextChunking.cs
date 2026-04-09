using Microsoft.SemanticKernel.Text;
using RAG.Models;

namespace RAG.Services;

/// <summary>Shared plain-text chunking for file ingest and SQL schema ingest.</summary>
public static class RagTextChunking
{
    private static readonly TextChunker.TokenCounter RoughTokenCount = s => Math.Max(1, s.Length / 4);

    public static List<string> ChunkPlainText(string text, RagOptions opt)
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
