using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tidemark.Api.Data;

namespace Tidemark.Api.Tests;

/// <summary>
/// What happened to a project, and when. The history is only worth having if it is complete and
/// says nothing that did not happen, so half of this is about what is not written down.
/// </summary>
public sealed class HistoryTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private readonly HttpClient _client = fixture.SignedIn();

    [Fact]
    public async Task EveryChangeIsWrittenDownWithWhatItReplaced_AndNothingIsWrittenForWhatStayedTheSame()
    {
        var id = await AddAsync("Paint the shed");
        Assert.Equal(["started"], (await HistoryAsync(id)).Select(Kind));

        await PatchAsync(id, new { status = "Under way", nextAction = "Buy brushes" });

        var history = await HistoryAsync(id);
        Assert.Equal(["next", "status", "started"], history.Select(Kind));
        Assert.Equal(("Buy brushes", ""), (Text(history[0]), Before(history[0])));
        Assert.Equal(("Under way", "Active"), (Text(history[1]), Before(history[1])));

        // The page sends every field on every save. Saving twice is not two changes.
        await PatchAsync(id, new { status = "Under way", nextAction = "Buy brushes", summary = "The one by the gate.", currentObjective = "" });
        Assert.Equal(3, (await HistoryAsync(id)).Count);

        await PatchAsync(id, new { currentObjective = "Done before the rain." });
        var aim = (await HistoryAsync(id))[0];
        Assert.Equal(("aim", "Done before the rain.", ""), (Kind(aim), Text(aim), Before(aim)));
    }

    [Fact]
    public async Task AProjectStartedWithItsNextStep_HasThatStepInItsHistory_AndNothingElseCountsAsAChange()
    {
        var created = await _client.PostAsJsonAsync("/api/projects", new { name = "Fix the gate", status = "Planning", nextAction = "Find the hinges" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var history = await HistoryAsync(id);

        Assert.Equal(["next", "started"], history.Select(Kind));
        Assert.Equal("Find the hinges", Text(history[0]));
    }

    [Fact]
    public async Task TickingAStepOff_RecordsIt_AndSetsWhatComesNext()
    {
        var id = await AddAsync("Hang the door");
        await PatchAsync(id, new { nextAction = "Plane the edge" });

        var done = await _client.PostAsJsonAsync($"/api/projects/{id}/done", new { next = "  Fit the hinges " });
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);

        var history = await HistoryAsync(id);
        Assert.Equal(["next", "done", "next", "started"], history.Select(Kind));
        Assert.Equal(("Fit the hinges", "Plane the edge"), (Text(history[0]), Before(history[0])));
        Assert.Equal("Plane the edge", Text(history[1]));
        Assert.Equal("Fit the hinges", await NextStepAsync(id));

        // Ticked off with nothing to follow: the step is recorded and the project has no next step.
        await _client.PostAsJsonAsync($"/api/projects/{id}/done", new { });
        Assert.Equal(("done", "Fit the hinges"), (Kind((await HistoryAsync(id))[0]), Text((await HistoryAsync(id))[0])));
        Assert.Equal("", await NextStepAsync(id));

        // And then there is nothing left to tick.
        var again = await _client.PostAsJsonAsync($"/api/projects/{id}/done", new { next = "Paint it" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("no next step", await again.Content.ReadAsStringAsync());
        Assert.Equal("", await NextStepAsync(id));
    }

    [Fact]
    public async Task ANote_IsPartOfTheHistory_UntilItIsDeleted()
    {
        var id = await AddAsync("Plan the trip");
        var added = await _client.PostAsJsonAsync($"/api/projects/{id}/notes", new { content = "The ferry leaves from Dover." });
        var noteId = (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var top = (await HistoryAsync(id))[0];
        Assert.Equal(("note", "The ferry leaves from Dover."), (Kind(top), Text(top)));

        await _client.DeleteAsync($"/api/projects/{id}/notes/{noteId}");

        Assert.Equal(["started"], (await HistoryAsync(id)).Select(Kind));
    }

    [Fact]
    public async Task ADeletedProject_TakesItsHistoryWithIt()
    {
        var id = await AddAsync("Sell the bike");
        await PatchAsync(id, new { nextAction = "Take photos" });

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/projects/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/projects/{id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync($"/api/projects/{id}/done", new { })).StatusCode);

        using var scope = fixture.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<TidemarkDbContext>().Events.AnyAsync(entry => entry.ProjectId == id));
    }

    private static string Kind(JsonElement line) => line.GetProperty("kind").GetString()!;

    private static string Text(JsonElement line) => line.GetProperty("text").GetString()!;

    private static string? Before(JsonElement line) => line.GetProperty("before").GetString();

    private async Task<Guid> AddAsync(string name)
    {
        var response = await _client.PostAsJsonAsync("/api/projects", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task PatchAsync(Guid id, object fields) =>
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PatchAsJsonAsync($"/api/projects/{id}", fields)).StatusCode);

    private async Task<List<JsonElement>> HistoryAsync(Guid id) =>
        [.. (await _client.GetFromJsonAsync<JsonElement>($"/api/projects/{id}/history")).EnumerateArray()];

    private async Task<string?> NextStepAsync(Guid id) =>
        (await _client.GetFromJsonAsync<JsonElement>($"/api/dashboard?projectId={id}")).GetProperty("selectedProject").GetProperty("nextAction").GetString();
}

/// <summary>
/// An install from before the history existed has no table for it. Starting the new version must
/// add one without touching what is there.
/// </summary>
public sealed class UpgradeTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task AnOlderInstall_GetsTheSameTableANewOneDoes_KeepsItsProjects_AndEachGetsItsStartingLine()
    {
        using var client = fixture.SignedIn();
        var created = await client.PostAsJsonAsync("/api/projects", new { name = "Restore the dinghy" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TidemarkDbContext>();
        var asNew = await ShapeAsync(db);
        var startedOn = (await db.Projects.SingleAsync(project => project.Id == id)).CreatedAt;

        // Back to how an older install looks: projects, no history table, and answers given without
        // a key saved like any other message, each ending with the line they all used to end with.
        var conversation = new ConversationEntity { ProjectId = id, Title = "Where did I get to?" };
        db.Conversations.Add(conversation);
        db.Messages.AddRange(
            new MessageEntity { ConversationId = conversation.Id, Role = "user", Content = "Where did I get to with the varnish?" },
            new MessageEntity { ConversationId = conversation.Id, Role = "assistant", Content = "Restore the dinghy is at: Active.\n(Read from what you've stored. Add an OpenAI API key for real answers.)" },
            new MessageEntity { ConversationId = conversation.Id, Role = "assistant", Content = "Two coats of varnish, sanded between." });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""DROP TABLE "Events" """);
        await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "Messages" DROP COLUMN "ReadBack" """);

        await DatabaseBootstrapper.UpgradeAsync(db);
        await DatabaseBootstrapper.UpgradeAsync(db);

        Assert.Equal(asNew, await ShapeAsync(db));

        var line = Assert.Single(await db.Events.Where(entry => entry.ProjectId == id).ToListAsync());
        Assert.Equal((EventKinds.Started, startedOn), (line.Kind, line.At));
        Assert.Equal(await db.Projects.CountAsync(), await db.Events.CountAsync());

        // The old stored answer is marked as one. What a model wrote, and what the user wrote, are not.
        db.ChangeTracker.Clear();
        Assert.Equal(
            [false, true, false],
            (await db.Messages.Where(message => message.ConversationId == conversation.Id).ToListAsync())
                .OrderBy(message => message.Content.Contains("coats") ? 2 : message.Role == "user" ? 0 : 1)
                .Select(message => message.ReadBack));

        // And it works: a step can be set, ticked off and read back.
        await client.PatchAsJsonAsync($"/api/projects/{id}", new { nextAction = "Strip the varnish" });
        await client.PostAsJsonAsync($"/api/projects/{id}/done", new { next = "Sand the hull" });
        var history = await client.GetFromJsonAsync<JsonElement>($"/api/projects/{id}/history");
        Assert.Equal(["next", "done", "next", "started"], history.EnumerateArray().Select(entry => entry.GetProperty("kind").GetString()));
    }

    /// <summary>
    /// The history table's columns, its indexes and what happens to it when a project is deleted,
    /// and the columns of the messages table, which gained one.
    /// </summary>
    private static async Task<List<string>> ShapeAsync(TidemarkDbContext db)
    {
        var shape = await db.Database.SqlQueryRaw<string>(
            """
            SELECT column_name || ' ' || data_type || ' ' || is_nullable || ' ' || coalesce(character_maximum_length::text, '-') AS "Value"
            FROM information_schema.columns WHERE table_name IN ('Events', 'Messages')
            UNION ALL
            SELECT indexdef FROM pg_indexes WHERE tablename = 'Events'
            UNION ALL
            SELECT conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = '"Events"'::regclass
            """).ToListAsync();

        return [.. shape.Order(StringComparer.Ordinal)];
    }
}
