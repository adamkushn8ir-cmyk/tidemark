using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tidemark.Api.Data;

namespace Tidemark.Api.Tests;

/// <summary>
/// Drives the real API over HTTP against a real PostgreSQL, named by TIDEMARK_TEST_POSTGRES.
/// </summary>
public sealed class ApiFixture : WebApplicationFactory<Program>
{
    public const string Key = "test-access-key";

    private readonly string _database = $"tidemark_test_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var server = Environment.GetEnvironmentVariable("TIDEMARK_TEST_POSTGRES")
            ?? throw new InvalidOperationException(
                "Set TIDEMARK_TEST_POSTGRES, for example: Host=localhost;Port=56132;Username=tidemark;Password=...");

        builder.UseSetting("ConnectionStrings:Tidemark", $"{server};Database={_database}");
        builder.UseSetting("Tidemark:AccessKey", Key);
        builder.UseSetting("OpenAI:ApiKey", "");
    }

    public HttpClient SignedIn()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Tidemark-Key", Key);
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        using (var scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<TidemarkDbContext>().Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();
    }
}

public sealed class ApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private readonly HttpClient _client = fixture.SignedIn();

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task WithoutTheRightKey_NothingIsServed(string? key)
    {
        using var client = fixture.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Tidemark-Key", key);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
    }

    [Fact]
    public async Task AProject_CanBeAddedUpdatedAndDeleted()
    {
        var id = await AddProjectAsync("Paint the shed");

        var update = await _client.PatchAsJsonAsync($"/api/projects/{id}", new { status = "Under way", nextAction = "Buy brushes" });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);

        var project = (await DashboardAsync(id)).GetProperty("selectedProject");
        Assert.Equal("Under way", project.GetProperty("status").GetString());
        Assert.Equal("Buy brushes", project.GetProperty("nextAction").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/projects/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/projects/{id}")).StatusCode);
    }

    [Fact]
    public async Task TwoProjects_CannotShareAName()
    {
        await AddProjectAsync("Learn the piano");

        var second = await _client.PostAsJsonAsync("/api/projects", new { name = "learn  the PIANO" });

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task ANote_BelongsToItsProject_AndIsUsedInAnswers()
    {
        var id = await AddProjectAsync("Plan the trip");
        var other = await AddProjectAsync("Something else");
        var added = await _client.PostAsJsonAsync($"/api/projects/{id}/notes", new { content = "The ferry leaves from Dover." });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        Assert.Equal(1, (await DashboardAsync(id)).GetProperty("notes").GetArrayLength());
        Assert.Equal(0, (await DashboardAsync(other)).GetProperty("notes").GetArrayLength());

        var reply = await SayAsync(id, null, "Which ferry was it?");
        Assert.Contains("The ferry leaves from Dover.", reply.GetProperty("assistantText").GetString());
    }

    [Fact]
    public async Task AConversation_CarriesOnAndCanBeReopenedAndSearched()
    {
        var id = await AddProjectAsync("Write a song");
        var first = await SayAsync(id, null, "Where are we with the chorus?");
        var conversationId = first.GetProperty("conversationId").GetGuid();
        var second = await SayAsync(id, conversationId, "And the zitherbridge?");

        Assert.Equal(conversationId, second.GetProperty("conversationId").GetGuid());

        var conversation = await _client.GetFromJsonAsync<JsonElement>($"/api/conversations/{conversationId}");
        Assert.Equal(
            ["user", "assistant", "user", "assistant"],
            conversation.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("role").GetString()));

        var search = await _client.PostAsJsonAsync("/api/search", new { query = "zitherbridge" });
        var hit = Assert.Single((await search.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(conversationId, hit.GetProperty("conversationId").GetGuid());
    }

    [Fact]
    public async Task CarryingOnAConversationThatIsGone_IsAPlainNotFound()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/assistant/message",
            new { conversationId = Guid.NewGuid(), text = "Hello?" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportedHistory_IsFiledUnderTheProjectItMentions_AndOnlyOnce(bool zipped)
    {
        var name = $"Orchard {(zipped ? "north" : "south")}";
        var id = await AddProjectAsync(name);
        var json = $$"""
            [{
              "id": "chat-{{zipped}}", "title": "About {{name}}", "create_time": 1767225600, "update_time": 1767225700,
              "mapping": {
                "b": { "message": { "author": { "role": "assistant" }, "create_time": 1767225602, "content": { "parts": ["Plant in autumn."] } } },
                "a": { "message": { "author": { "role": "user" }, "create_time": 1767225601, "content": { "parts": ["When do I plant?"] } } },
                "root": { "message": null }
              }
            }]
            """;

        var first = await ImportAsync(json, zipped);
        Assert.Equal(1, first.GetProperty("conversations").GetInt32());
        Assert.Equal(2, first.GetProperty("messages").GetInt32());

        var again = await ImportAsync(json, zipped);
        Assert.Equal(0, again.GetProperty("conversations").GetInt32());
        Assert.Equal(1, again.GetProperty("skipped").GetInt32());

        var filed = Assert.Single((await DashboardAsync(id)).GetProperty("recentConversations").EnumerateArray());
        Assert.Equal($"About {name}", filed.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"an\": \"object\"}")]
    public async Task AFileThatIsNotAnExport_IsRefusedPolitely(string content)
    {
        using var response = await PostFileAsync(Encoding.UTF8.GetBytes(content), "conversations.json");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ChatGPT export", await response.Content.ReadAsStringAsync());
    }

    private async Task<Guid> AddProjectAsync(string name)
    {
        var response = await _client.PostAsJsonAsync("/api/projects", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private Task<JsonElement> DashboardAsync(Guid projectId) =>
        _client.GetFromJsonAsync<JsonElement>($"/api/dashboard?projectId={projectId}");

    private async Task<JsonElement> SayAsync(Guid projectId, Guid? conversationId, string text)
    {
        var response = await _client.PostAsJsonAsync("/api/assistant/message", new { projectId, conversationId, text });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> ImportAsync(string json, bool zipped)
    {
        var bytes = Encoding.UTF8.GetBytes(json);

        if (zipped)
        {
            using var buffer = new MemoryStream();
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var entry = archive.CreateEntry("export/conversations.json").Open();
                entry.Write(bytes);
            }

            bytes = buffer.ToArray();
        }

        using var response = await PostFileAsync(bytes, zipped ? "export.zip" : "conversations.json");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<HttpResponseMessage> PostFileAsync(byte[] bytes, string fileName)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", fileName } };
        return await _client.PostAsync("/api/import/chatgpt", form);
    }
}
