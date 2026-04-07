namespace RAG.Models;

/// <summary>Assistant reply plus retrieval similarity (cosine → 0–100%) for each chunk sent to the model.</summary>
public sealed class RagChatResult
{
    public string Reply { get; init; } = "";

    /// <summary>Similarity percentage per retrieved chunk (same order as used in context), rounded to one decimal.</summary>
    public IReadOnlyList<double> SimilarityPercents { get; init; } = [];
}
