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

    public ConversationSourceKind SourceKind { get; set; } = ConversationSourceKind.Document;

    /// <summary>Display title: original file name, or e.g. "Educational DB — CatalogName" for SQL chats.</summary>
    public string SourceFileName { get; set; } = "";

    /// <summary>SQL Server catalog/database name when <see cref="SourceKind"/> is <see cref="ConversationSourceKind.SqlDatabase"/>.</summary>
    public string SqlCatalogName { get; set; } = "";

    public string StoredRelativePath { get; set; } = "";

    public List<ChatMessageEntity> Messages { get; set; } = [];
}
