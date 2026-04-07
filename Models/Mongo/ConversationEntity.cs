using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace RAG.Models.Mongo;

public class ConversationEntity
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Updated on each new message; used for sidebar ordering.</summary>
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;

    public string SourceFileName { get; set; } = "";

    public string StoredRelativePath { get; set; } = "";

    public List<ChatMessageEntity> Messages { get; set; } = [];
}
