using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tidemark.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Services;

public sealed class OpenAiService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    TidemarkDbContext db,
    ILogger<OpenAiService> logger)
{
    public async Task<string> ReplyAsync(Guid? projectId, IReadOnlyList<MessageEntity> recentMessages, string userText, CancellationToken cancellationToken)
    {
        var project = projectId is null
            ? null
            : await db.Projects.AsNoTracking().Include(x => x.Notes).SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);

        var apiKey = configuration["OpenAI:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return BuildDemoReply(project, userText);
        }

        var history = string.Join("\n", recentMessages.Select(x => $"{x.Role}: {x.Content}"));
        var projectContext = project is null ? "No project is currently selected." : Describe(project);

        var requestBody = new
        {
            model = configuration["OpenAI:ResponsesModel"] ?? "gpt-5.6",
            store = false,
            instructions = TidemarkPrompt,
            input = $"""
                    {projectContext}

                    Conversation so far, ending with the message to answer:
                    {history}
                    """
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Add("X-Client-Request-Id", Guid.NewGuid().ToString());
        request.Content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");

        var client = httpClientFactory.CreateClient();
        using var response = await client.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("OpenAI Responses request failed with {Status}: {Body}", response.StatusCode, json);
            return "The AI service did not answer. Your message is saved, so you can try again in a moment.";
        }

        return ExtractOutputText(json) ?? "The AI service sent back an empty answer.";
    }

    public string BuildRealtimeInstructions(ProjectEntity? selectedProject, IReadOnlyCollection<ProjectEntity> projects)
    {
        var projectIndex = string.Join("\n", projects.Select(x => $"- {x.Name}: {x.Status}. Next: {x.NextAction}"));
        var selected = selectedProject is null
            ? "No project is selected."
            : Describe(selectedProject);

        return $"""
               {TidemarkPrompt}

               {selected}

               Known project index:
               {projectIndex}

               You can read this project context but not change it. Never claim that you changed files, sent messages, or performed an external action.
               """;
    }

    private static string? ExtractOutputText(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var item in output.EnumerateArray())
        {
            if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
            foreach (var part in content.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    return text.GetString();
            }
        }

        return null;
    }

    /// <summary>Answers from what is stored, so the app is useful before any API key is added.</summary>
    private static string BuildDemoReply(ProjectEntity? project, string userText)
    {
        if (project is null)
            return "No API key is set, so I can only read back stored projects. Choose one and ask where it stands.";

        var lines = new List<string> { $"{project.Name} is at: {project.Status}." };
        if (project.CurrentObjective.Length > 0) lines.Add($"Aim: {project.CurrentObjective}");
        if (project.NextAction.Length > 0) lines.Add($"Next: {project.NextAction}");

        var words = userText.ToLowerInvariant()
            .Split([' ', '?', '.', ',', '!', '\'', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Length > 3)
            .ToHashSet();
        var related = project.Notes
            .Where(note => words.Any(word => note.Content.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .Select(note => note.Content)
            .ToList();
        if (related.Count > 0) lines.Add("From your notes: " + string.Join(" ", related));

        lines.Add("(Read from what you've stored. Add an OpenAI API key for real answers.)");
        return string.Join("\n", lines);
    }

    private static string Describe(ProjectEntity project)
    {
        var notes = project.Notes.Count == 0
            ? "none"
            : string.Join("\n", project.Notes.OrderByDescending(x => x.CreatedAt).Take(40).Select(x => $"- {x.Content}"));

        return $"""
               Selected project: {project.Name}
               Status: {project.Status}
               Summary: {project.Summary}
               Current objective: {project.CurrentObjective}
               Next action: {project.NextAction}
               Notes the user has saved:
               {notes}
               """;
    }

    private const string TidemarkPrompt = """
        You are Tidemark, a personal assistant that keeps track of the user's projects.
        Write in plain, concise British English. Be direct and useful.
        Do not flatter. Point out weak assumptions respectfully.
        Separate stored project facts from guesses, and say which is which.
        When asked for a briefing, lead with where the project stands, then the main blocker and the next step.
        Never claim you changed, sent or completed anything outside this conversation.
        """;
}
