using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tidemark.Api.Contracts;
using Tidemark.Api.Data;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/projects")]
public sealed partial class ProjectsController(TidemarkDbContext db, TimeProvider time) : ControllerBase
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

        var now = time.GetUtcNow();
        var project = new ProjectEntity { Name = name, Slug = slug, CreatedAt = now, LastActivityAt = now };
        project.Events.Add(new EventEntity { Kind = EventKinds.Started, At = now });

        // A project is new, so nothing it starts with is a change. Only the next step is recorded,
        // because how long a step has been waiting is counted from the day it was set.
        if (Apply(project, request.Summary, request.Status, request.CurrentObjective, request.NextAction, now, record: false) is { } problem)
            return BadRequest(new { error = problem });
        if (project.NextAction.Length > 0)
            project.Events.Add(new EventEntity { Kind = EventKinds.Next, Text = project.NextAction, At = now });

        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/projects/{project.Id}", new { project.Id });
    }

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ProjectUpdateRequest request, CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (project is null) return NotFound();

        var now = time.GetUtcNow();
        if (Apply(project, request.Summary, request.Status, request.CurrentObjective, request.NextAction, now, record: true) is { } problem)
            return BadRequest(new { error = problem });

        project.LastActivityAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Ticks the next step off and, in the same breath, says what comes after it. The two belong
    /// together: a project with its step done and nothing to follow is the state this app exists to
    /// prevent, so the question is asked at the one moment the answer is fresh.
    /// </summary>
    [HttpPost("{id:guid}/done")]
    public async Task<IActionResult> StepDone(Guid id, StepDoneRequest request, CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (project is null) return NotFound();
        if (project.NextAction.Length == 0)
            return BadRequest(new { error = "There is no next step to tick off." });

        var now = time.GetUtcNow();
        var next = request.Next?.Trim() ?? "";

        db.Events.Add(new EventEntity { ProjectId = id, Kind = EventKinds.Done, Text = project.NextAction, At = now });
        if (next.Length > 0)
            db.Events.Add(new EventEntity { ProjectId = id, Kind = EventKinds.Next, Text = next, Before = project.NextAction, At = now });

        project.NextAction = next;
        project.LastActivityAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>Everything that has happened to the project, newest first: steps, changes and notes.</summary>
    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(x => x.Id == id, cancellationToken)) return NotFound();

        var events = await db.Events
            .Where(x => x.ProjectId == id)
            .Select(x => new HistoryLine(x.Kind, x.Text, x.Before, x.At))
            .ToListAsync(cancellationToken);

        // Notes are read from where they live, not copied into the history, so a note that is
        // deleted is gone from here too.
        var notes = await db.Notes
            .Where(x => x.ProjectId == id)
            .Select(x => new HistoryLine("note", x.Content, null, x.CreatedAt))
            .ToListAsync(cancellationToken);

        // A step ticked off and the step that follows it share a moment. The newer state reads first.
        return Ok(events.Concat(notes)
            .OrderByDescending(x => x.At)
            .ThenByDescending(x => x.Kind == EventKinds.Next)
            .Take(HistoryLines));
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
        var project = await db.Projects.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (project is null) return NotFound();

        var note = new NoteEntity { ProjectId = id, Content = content, CreatedAt = time.GetUtcNow() };
        db.Notes.Add(note);
        project.LastActivityAt = note.CreatedAt;
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/projects/{id}/notes/{note.Id}", new { note.Id, note.Content, note.CreatedAt });
    }

    [HttpDelete("{id:guid}/notes/{noteId:guid}")]
    public async Task<IActionResult> DeleteNote(Guid id, Guid noteId, CancellationToken cancellationToken) =>
        await db.Notes.Where(x => x.Id == noteId && x.ProjectId == id).ExecuteDeleteAsync(cancellationToken) == 0
            ? NotFound()
            : NoContent();

    private const int HistoryLines = 200;

    private sealed record HistoryLine(string Kind, string Text, string? Before, DateTimeOffset At);

    /// <summary>Sets what was sent, and writes down each of status, aim and next step that came out different.</summary>
    private string? Apply(ProjectEntity project, string? summary, string? status, string? objective, string? next, DateTimeOffset now, bool record)
    {
        if (status?.Trim().Length > 80) return "Keep the status to 80 characters or fewer.";

        var before = (project.Status, project.CurrentObjective, project.NextAction);

        project.Summary = summary?.Trim() ?? project.Summary;
        project.Status = string.IsNullOrWhiteSpace(status) ? project.Status : status.Trim();
        project.CurrentObjective = objective?.Trim() ?? project.CurrentObjective;
        project.NextAction = next?.Trim() ?? project.NextAction;

        if (!record) return null;

        void Changed(string kind, string was, string value)
        {
            // Added to the table itself. Reached through a project already loaded, a row with its
            // id set would be taken for one that exists and updated, not inserted.
            if (was != value) db.Events.Add(new EventEntity { ProjectId = project.Id, Kind = kind, Text = value, Before = was, At = now });
        }

        Changed(EventKinds.Status, before.Status, project.Status);
        Changed(EventKinds.Aim, before.CurrentObjective, project.CurrentObjective);
        Changed(EventKinds.Next, before.NextAction, project.NextAction);
        return null;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex SlugSeparator();
}
