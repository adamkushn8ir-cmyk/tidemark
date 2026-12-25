using Tidemark.Api.Contracts;
using Tidemark.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/search")]
public sealed class SearchController(TidemarkDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Search(SearchRequest request, CancellationToken cancellationToken)
    {
        var query = request.Query?.Trim();
        if (string.IsNullOrWhiteSpace(query)) return Ok(Array.Empty<object>());
        var pattern = $"%{query}%";

        var results = await db.Messages
            .Where(x => (request.ProjectId == null || x.Conversation.ProjectId == request.ProjectId) &&
                        !x.ReadBack &&
                        (EF.Functions.ILike(x.Content, pattern) || EF.Functions.ILike(x.Conversation.Title, pattern)))
            .OrderByDescending(x => x.CreatedAt)
            .Take(200)
            .Select(x => new
            {
                x.Id,
                x.Role,
                x.Content,
                x.CreatedAt,
                ConversationId = x.ConversationId,
                ConversationTitle = x.Conversation.Title,
                ProjectName = x.Conversation.Project == null ? null : x.Conversation.Project.Name,
                Source = x.Conversation.Source
            })
            .ToListAsync(cancellationToken);

        // One line per conversation: the message that matched, or the newest if only the title did.
        return Ok(results
            .GroupBy(x => x.ConversationId)
            .Select(group => group.FirstOrDefault(x => x.Content.Contains(query, StringComparison.OrdinalIgnoreCase)) ?? group.First()));
    }
}
