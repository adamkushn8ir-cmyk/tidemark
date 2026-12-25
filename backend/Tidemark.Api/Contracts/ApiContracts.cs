namespace Tidemark.Api.Contracts;

public sealed record AssistantMessageRequest(Guid? ProjectId, Guid? ConversationId, string Text);
public sealed record AssistantMessageResponse(Guid ConversationId, string UserText, string AssistantText, DateTimeOffset CreatedAt);
public sealed record ProjectCreateRequest(string Name, string? Summary, string? Status, string? CurrentObjective, string? NextAction);
public sealed record ProjectUpdateRequest(string? Summary, string? Status, string? CurrentObjective, string? NextAction);
public sealed record NoteRequest(string Content);
public sealed record SearchRequest(string Query, Guid? ProjectId);
public sealed record StepDoneRequest(string? Next);
