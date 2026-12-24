using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tidemark.Api.Contracts;
using Tidemark.Api.Data;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/projects")]
public sealed partial class ProjectsController(TidemarkDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(ProjectCreateRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 180)
            return BadRequest(new { error = "Give the project a name of up to 180 characters." });

        var slug = SlugSeparator().Replace(name.ToLowerInvariant(), "-").Trim('-');
        if (slug.Length == 0) slug = Guid.NewGuid().ToString("N");
        if (await db.Projects.AnyAsync(x => x.Slug == slug, cancellationToken))
            return Conflict(new { error = "There is already a project with that name." });

        var project = new ProjectEntity { Name = name, Slug = slug };
        if (Apply(project, request.Summary, request.Status, request.CurrentObjective, request.NextAction) is { } problem)
            return BadRequest(new { error = problem });

        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/projects/{project.Id}", new { project.Id });
    }

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ProjectUpdateRequest request, CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (project is null) return NotFound();
        if (Apply(project, request.Summary, request.Status, request.CurrentObjective, request.NextAction) is { } problem)
            return BadRequest(new { error = problem });

        project.LastActivityAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>Removes the project and its notes. Its conversations are kept, no longer filed under it.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await db.Projects.Where(x => x.Id == id).ExecuteDeleteAsync(cancellationToken) == 0 ? NotFound() : NoContent();

    [HttpPost("{id:guid}/notes")]
    public async Task<IActionResult> AddNote(Guid id, NoteRequest request, CancellationToken cancellationToken)
    {
        var content = request.Content?.Trim();
        if (string.IsNullOrEmpty(content) || content.Length > 2000)
            return BadRequest(new { error = "A note needs between 1 and 2,000 characters." });
        if (!await db.Projects.AnyAsync(x => x.Id == id, cancellationToken)) return NotFound();

        var note = new NoteEntity { ProjectId = id, Content = content };
        db.Notes.Add(note);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/projects/{id}/notes/{note.Id}", new { note.Id, note.Content, note.CreatedAt });
    }

    [HttpDelete("{id:guid}/notes/{noteId:guid}")]
    public async Task<IActionResult> DeleteNote(Guid id, Guid noteId, CancellationToken cancellationToken) =>
        await db.Notes.Where(x => x.Id == noteId && x.ProjectId == id).ExecuteDeleteAsync(cancellationToken) == 0
            ? NotFound()
            : NoContent();

    private static string? Apply(ProjectEntity project, string? summary, string? status, string? objective, string? next)
    {
        if (status?.Trim().Length > 80) return "Keep the status to 80 characters or fewer.";

        project.Summary = summary?.Trim() ?? project.Summary;
        project.Status = string.IsNullOrWhiteSpace(status) ? project.Status : status.Trim();
        project.CurrentObjective = objective?.Trim() ?? project.CurrentObjective;
        project.NextAction = next?.Trim() ?? project.NextAction;
        return null;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex SlugSeparator();
}
