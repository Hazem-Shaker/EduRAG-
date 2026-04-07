using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace RAG.Models.Mongo;

public class DocumentChunkEntity
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [BsonRepresentation(BsonType.String)]
    public string ConversationId { get; set; } = "";

    public int ChunkIndex { get; set; }

    public string Text { get; set; } = "";

    [BsonElement("embedding")]
    public List<float> Embedding { get; set; } = [];

    public string SourceFileName { get; set; } = "";
}
