using Tidemark.Api.Contracts;
using Tidemark.Api.Data;
using Tidemark.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/assistant")]
public sealed class AssistantController(TidemarkDbContext db, OpenAiService openAi) : ControllerBase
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
                Source = "tidemark"
            };
            db.Conversations.Add(conversation);
        }

        var userMessage = new MessageEntity
        {
            ConversationId = conversation.Id,
            Role = "user",
            Content = request.Text.Trim()
        };
        db.Messages.Add(userMessage);
        conversation.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var recent = await db.Messages
            .Where(x => x.ConversationId == conversation.Id)
            .OrderByDescending(x => x.CreatedAt)
            .Take(12)
            .OrderBy(x => x.CreatedAt)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var reply = await openAi.ReplyAsync(request.ProjectId, recent, request.Text.Trim(), cancellationToken);
        var assistantMessage = new MessageEntity
        {
            ConversationId = conversation.Id,
            Role = "assistant",
            Content = reply
        };
        db.Messages.Add(assistantMessage);
        conversation.UpdatedAt = assistantMessage.CreatedAt;

        if (request.ProjectId is Guid projectId)
        {
            var project = await db.Projects.SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);
            if (project is not null) project.LastActivityAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(new AssistantMessageResponse(conversation.Id, request.Text.Trim(), reply, assistantMessage.CreatedAt));
    }
}
