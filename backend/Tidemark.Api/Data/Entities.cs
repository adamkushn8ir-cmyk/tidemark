namespace Tidemark.Api.Data;

public sealed class ProjectEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public string Summary { get; set; } = "";
    public string Status { get; set; } = "Active";
    public string CurrentObjective { get; set; } = "";
    public string NextAction { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastActivityAt { get; set; } = DateTimeOffset.UtcNow;
    public List<ConversationEntity> Conversations { get; set; } = [];
    public List<NoteEntity> Notes { get; set; } = [];
}

public sealed class ConversationEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public ProjectEntity? Project { get; set; }
    public required string Title { get; set; }
    public string Source { get; set; } = "tidemark";
    public string? ExternalId { get; set; }
    public string Summary { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<MessageEntity> Messages { get; set; } = [];
}

public sealed class MessageEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public ConversationEntity Conversation { get; set; } = null!;
    public required string Role { get; set; }
    public required string Content { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Something worth remembering about a project, in the user's own words.</summary>
public sealed class NoteEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public ProjectEntity Project { get; set; } = null!;
    public required string Content { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
