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
    public List<EventEntity> Events { get; set; } = [];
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

    /// <summary>
    /// True for an answer given with no AI key, which only repeats what is stored. It is kept so the
    /// conversation reads back whole, and left out of search and of anything quoted later: found
    /// again, it would be the project's own notes turning up a second time as if someone had said them.
    /// </summary>
    public bool ReadBack { get; set; }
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

/// <summary>One thing that happened to a project: a step ticked off, a new next step, a change of status or aim.</summary>
public sealed class EventEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public ProjectEntity Project { get; set; } = null!;

    /// <summary>One of <see cref="EventKinds"/>.</summary>
    public required string Kind { get; set; }

    /// <summary>The step, status or aim as it was after this happened. Empty for a project being started.</summary>
    public string Text { get; set; } = "";

    /// <summary>What it replaced, where something was replaced.</summary>
    public string? Before { get; set; }

    public DateTimeOffset At { get; set; }
}

public static class EventKinds
{
    public const string Started = "started";
    public const string Status = "status";
    public const string Aim = "aim";
    public const string Next = "next";
    public const string Done = "done";
}
