using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tidemark.Api.Data;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/conversations")]
public sealed class ConversationsController(TidemarkDbContext db) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Title,
                x.Source,
                x.ProjectId,
                Messages = x.Messages
                    .Where(m => m.Role == "user" || m.Role == "assistant")
                    .OrderBy(m => m.CreatedAt)
                    .Select(m => new { m.Role, m.Content, m.CreatedAt })
            })
            .SingleOrDefaultAsync(cancellationToken);

        return conversation is null ? NotFound() : Ok(conversation);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await db.Conversations.Where(x => x.Id == id).ExecuteDeleteAsync(cancellationToken) == 0 ? NotFound() : NoContent();
}
