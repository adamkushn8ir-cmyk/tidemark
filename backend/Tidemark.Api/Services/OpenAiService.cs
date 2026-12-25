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
    TimeProvider time,
    ILogger<OpenAiService> logger)
{
    /// <summary>How many earlier messages are read when looking for what was said about a subject.</summary>
    private const int PastMessagesRead = 300;

    /// <summary>An answer, and whether it only reads back what is stored.</summary>
    public sealed record Reply(string Text, bool ReadBack);

    public async Task<Reply> ReplyAsync(
        Guid? projectId,
        Guid conversationId,
        IReadOnlyList<MessageEntity> recentMessages,
        string userText,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var project = projectId is null
            ? null
            : await db.Projects.AsNoTracking().Include(x => x.Notes).Include(x => x.Events).AsSplitQuery()
                .SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);
        var pickup = Pickup.Order(await db.Projects.AsNoTracking().ToListAsync(cancellationToken), now);

        var apiKey = configuration["OpenAI:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var past = project is null ? [] : await PastLinesAsync(project.Id, conversationId, userText, cancellationToken);
            return new Reply(StoredAnswers.Reply(project, pickup, past, userText, now), ReadBack: true);
        }

        var history = string.Join("\n", recentMessages.Select(x => $"{x.Role}: {x.Content}"));
        // The other projects go out only with a question that is about them. A question about the
        // van is answered from the van alone, and nothing else is sent anywhere.
        var projectContext = project is null || StoredAnswers.AsksAcrossProjects(userText)
            ? (project is null ? "No project is currently selected." : Describe(project, now)) + "\n\n" + DescribeAll(pickup, now)
            : Describe(project, now) + "\n\n" + Today(now);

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
            return new Reply("The AI service did not answer. Your message is saved, so you can try again in a moment.", ReadBack: true);
        }

        return ExtractOutputText(json) is { } text
            ? new Reply(text, ReadBack: false)
            : new Reply("The AI service sent back an empty answer.", ReadBack: true);
    }

    public string BuildRealtimeInstructions(ProjectEntity? selectedProject, IReadOnlyCollection<ProjectEntity> projects)
    {
        var now = time.GetUtcNow();
        var selected = selectedProject is null
            ? "No project is selected."
            : Describe(selectedProject, now);

        return $"""
               {TidemarkPrompt}

               {selected}

               {DescribeAll(Pickup.Order(projects, now), now)}

               You can read this project context but not change it. Never claim that you changed files, sent messages, or performed an external action.
               """;
    }

    /// <summary>
    /// What earlier conversations in the project said that shares a word with the question. The
    /// conversation being had is left out, and so is anything that only read the project back.
    /// </summary>
    private async Task<List<PastLine>> PastLinesAsync(Guid projectId, Guid conversationId, string question, CancellationToken cancellationToken)
    {
        var patterns = StoredAnswers.ContentWords(question).Take(6).Select(word => $"%{word}%").ToArray();

        if (patterns.Length == 0)
        {
            return [];
        }

        return await db.Messages
            .AsNoTracking()
            .Where(x => x.Conversation.ProjectId == projectId
                && x.ConversationId != conversationId
                && (x.Role == "user" || x.Role == "assistant")
                && !x.ReadBack
                && patterns.Any(pattern => EF.Functions.ILike(x.Content, pattern)))
            .OrderByDescending(x => x.CreatedAt)
            .Take(PastMessagesRead)
            .Select(x => new PastLine(x.ConversationId, x.Conversation.Title, x.CreatedAt, x.Content))
            .ToListAsync(cancellationToken);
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

    private static string Describe(ProjectEntity project, DateTimeOffset now)
    {
        var notes = project.Notes.Count == 0
            ? "none"
            : string.Join("\n", project.Notes.OrderByDescending(x => x.CreatedAt).Take(40).Select(x => $"- {x.Content}"));

        // The model is given the dates, never asked to work them out: it is told how long ago each thing was.
        var history = project.Events.Count == 0
            ? "none recorded"
            : string.Join("\n", project.Events
                .OrderByDescending(x => x.At)
                .Take(30)
                .Select(x => $"- {StoredAnswers.Day(x.At, now)} ({Pickup.Ago(Pickup.DaysSince(x.At, now))}): {StoredAnswers.Describe(x)}"));

        return $"""
               Selected project: {project.Name}
               Status: {project.Status}
               Summary: {project.Summary}
               Current objective: {project.CurrentObjective}
               Next action: {(project.NextAction.Length > 0 ? project.NextAction : "none set")}
               Last touched: {Pickup.Ago(Pickup.DaysSince(project.LastActivityAt, now))}
               Notes the user has saved:
               {notes}
               What has happened, newest first:
               {history}
               """;
    }

    /// <summary>Every project still under way, the one left longest first, for "what should I pick up?".</summary>
    private static string DescribeAll(IReadOnlyList<PickupItem> pickup, DateTimeOffset now)
    {
        var open = pickup.Where(x => !x.Closed).ToList();
        var projects = open.Count == 0
            ? "none"
            : string.Join("\n", open.Select(x =>
                $"- {x.Name}: {x.Status}, {Pickup.Quiet(x.QuietDays)}. Next: {(x.Ready ? x.NextAction : "none set")}"));

        return $"""
               {Today(now)}
               Projects under way, the one left longest first:
               {projects}
               """;
    }

    private static string Today(DateTimeOffset now) =>
        $"Today is {now.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}.";

    private const string TidemarkPrompt = """
        You are Tidemark, a personal assistant that keeps track of the user's projects.
        Write in plain, concise British English. Be direct and useful.
        Do not flatter. Point out weak assumptions respectfully.
        Separate stored project facts from guesses, and say which is which.
        When asked for a briefing, lead with where the project stands, then the main blocker and the next step.
        Never claim you changed, sent or completed anything outside this conversation.
        """;
}
