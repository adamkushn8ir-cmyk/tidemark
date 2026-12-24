using Tidemark.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(TidemarkDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] Guid? projectId, CancellationToken cancellationToken)
    {
        var projects = await db.Projects
            .OrderByDescending(x => x.LastActivityAt)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Slug,
                x.Summary,
                x.Status,
                x.CurrentObjective,
                x.NextAction,
                x.LastActivityAt,
                ConversationCount = x.Conversations.Count
            })
            .ToListAsync(cancellationToken);

        var selectedId = projectId ?? projects.FirstOrDefault()?.Id;
        var selected = projects.FirstOrDefault(x => x.Id == selectedId) ?? projects.FirstOrDefault();

        var recent = await db.Conversations
            .Where(x => selected == null || x.ProjectId == selected.Id)
            .OrderByDescending(x => x.UpdatedAt)
            .Take(8)
            .Select(x => new
            {
                x.Id,
                x.Title,
                x.Source,
                x.Summary,
                x.UpdatedAt,
                MessageCount = x.Messages.Count
            })
            .ToListAsync(cancellationToken);

        var notes = await db.Notes
            .Where(x => selected != null && x.ProjectId == selected.Id)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.Content, x.CreatedAt })
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            system = new
            {
                aiConfigured = !string.IsNullOrWhiteSpace(HttpContext.RequestServices.GetRequiredService<IConfiguration>()["OpenAI:ApiKey"])
            },
            projects,
            selectedProject = selected,
            notes,
            recentConversations = recent
        });
    }
}
