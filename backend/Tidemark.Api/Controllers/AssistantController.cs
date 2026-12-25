using Tidemark.Api.Contracts;
using Tidemark.Api.Data;
using Tidemark.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/assistant")]
public sealed class AssistantController(TidemarkDbContext db, OpenAiService openAi, TimeProvider time) : ControllerBase
{
    [HttpPost("message")]
    public async Task<ActionResult<AssistantMessageResponse>> Message(
        AssistantMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            return BadRequest(new { error = "Message text is required." });

        if (request.ProjectId is Guid wanted && !await db.Projects.AnyAsync(x => x.Id == wanted, cancellationToken))
            return NotFound(new { error = "That project no longer exists." });

        ConversationEntity? conversation;
        if (request.ConversationId is Guid conversationId)
        {
            conversation = await db.Conversations
                .SingleOrDefaultAsync(x => x.Id == conversationId, cancellationToken);
            if (conversation is null) return NotFound(new { error = "That conversation no longer exists." });
        }
        else
        {
            conversation = new ConversationEntity
            {
                ProjectId = request.ProjectId,
                Title = request.Text.Trim().Length > 80 ? request.Text.Trim()[..80] : request.Text.Trim(),
                Source = "tidemark",
                StartedAt = time.GetUtcNow()
            };
            db.Conversations.Add(conversation);
        }

        var userMessage = new MessageEntity
        {
            ConversationId = conversation.Id,
            Role = "user",
            Content = request.Text.Trim(),
            CreatedAt = time.GetUtcNow()
        };
        db.Messages.Add(userMessage);
        conversation.UpdatedAt = userMessage.CreatedAt;
        await db.SaveChangesAsync(cancellationToken);

        var recent = await db.Messages
            .Where(x => x.ConversationId == conversation.Id)
            .OrderByDescending(x => x.CreatedAt)
            .Take(12)
            .OrderBy(x => x.CreatedAt)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var reply = await openAi.ReplyAsync(request.ProjectId, conversation.Id, recent, request.Text.Trim(), cancellationToken);
        var assistantMessage = new MessageEntity
        {
            ConversationId = conversation.Id,
            Role = "assistant",
            Content = reply.Text,
            ReadBack = reply.ReadBack,

            // Always after the question, even when the two land within one tick of the clock.
            CreatedAt = Later(time.GetUtcNow(), userMessage.CreatedAt)
        };
        db.Messages.Add(assistantMessage);
        conversation.UpdatedAt = assistantMessage.CreatedAt;

        // Asking about a project is not working on it. Only a change to the project counts as
        // touching it, or asking "what should I pick up?" would move the project it was asked from.
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new AssistantMessageResponse(conversation.Id, request.Text.Trim(), reply.Text, assistantMessage.CreatedAt));
    }

    private static DateTimeOffset Later(DateTimeOffset now, DateTimeOffset than) => now > than ? now : than.AddMilliseconds(1);
}
