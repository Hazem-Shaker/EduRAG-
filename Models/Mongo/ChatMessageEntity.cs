using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace RAG.Models.Mongo;

public class ChatMessageEntity
{
    [BsonRepresentation(BsonType.String)]
    public string Role { get; set; } = "";

    public string Content { get; set; } = "";

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>Cosine similarity (0–100%) per retrieved chunk for this turn; null for user messages or legacy documents.</summary>
    [BsonIgnoreIfNull]
    public List<double>? SimilarityPercents { get; set; }
}
