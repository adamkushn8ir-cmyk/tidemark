using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Tidemark.Api.Tests;

/// <summary>The API with an AI key set, and a stand-in where the AI service would be. Nothing leaves the machine.</summary>
public sealed class KeyedFixture : ApiFixture
{
    public StandInAi Ai { get; } = new();

    protected override string AiKey => "test-ai-key";

    protected override void Replace(IServiceCollection services) => services.AddSingleton<IHttpClientFactory>(Ai);
}

/// <summary>Keeps what it was sent, and answers as it has been told to.</summary>
public sealed class StandInAi : HttpMessageHandler, IHttpClientFactory
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Says { get; set; } = "";

    public List<(Uri Address, string? Authorization, string Body)> Received { get; } = [];

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Received.Add((request.RequestUri!, request.Headers.Authorization?.ToString(), await request.Content!.ReadAsStringAsync(cancellationToken)));

        var body = JsonSerializer.Serialize(new { output = new[] { new { content = new[] { new { type = "output_text", text = Says } } } } });
        return new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

public sealed class WithAnAiKeyTests(KeyedFixture fixture) : IClassFixture<KeyedFixture>
{
    private readonly HttpClient _client = fixture.SignedIn();

    [Fact]
    public async Task TheModelIsGivenTheProjectItsHistoryAndTheOtherProjects_AndItsAnswerIsKept()
    {
        var van = await AddAsync("Van conversion", "Fit the insulation");
        await AddAsync("Learn the piano", "Left hand of the minuet");
        await _client.PostAsJsonAsync($"/api/projects/{van}/notes", new { content = "Plywood is 12 mm, not 9." });
        fixture.Clock.Pass(TimeSpan.FromDays(4));
        await _client.PostAsJsonAsync($"/api/projects/{van}/done", new { next = "Cut the floor panels" });
        fixture.Clock.Pass(TimeSpan.FromDays(23));

        fixture.Ai.Says = "You fitted the insulation 23 days ago. Next is the floor.";
        fixture.Ai.Received.Clear();
        var reply = await SayAsync(van, "Where did I get to?");

        Assert.Equal("You fitted the insulation 23 days ago. Next is the floor.", reply.GetProperty("assistantText").GetString());

        var (address, authorization, body) = Assert.Single(fixture.Ai.Received);
        Assert.Equal("https://api.openai.com/v1/responses", address.ToString());
        Assert.Equal("Bearer test-ai-key", authorization);

        var sent = JsonDocument.Parse(body).RootElement;
        var input = sent.GetProperty("input").GetString()!;
        Assert.False(sent.GetProperty("store").GetBoolean());

        // The project as it stands, what happened and how long ago, and the question.
        Assert.Contains("Selected project: Van conversion", input, StringComparison.Ordinal);
        Assert.Contains("Next action: Cut the floor panels", input, StringComparison.Ordinal);
        Assert.Contains("Last touched: 23 days ago", input, StringComparison.Ordinal);
        Assert.Contains("- Plywood is 12 mm, not 9.", input, StringComparison.Ordinal);
        Assert.Contains("(23 days ago): ticked off \"Fit the insulation\"", input, StringComparison.Ordinal);
        Assert.Contains("(27 days ago): started", input, StringComparison.Ordinal);
        Assert.EndsWith("user: Where did I get to?", input.TrimEnd(), StringComparison.Ordinal);

        // A question about the van goes out with the van and nothing else.
        Assert.DoesNotContain("piano", input, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("minuet", input, StringComparison.OrdinalIgnoreCase);

        var conversation = await _client.GetFromJsonAsync<JsonElement>($"/api/conversations/{reply.GetProperty("conversationId").GetGuid()}");
        Assert.Equal(
            ["Where did I get to?", "You fitted the insulation 23 days ago. Next is the floor."],
            conversation.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("content").GetString()));
    }

    [Fact]
    public async Task OnlyAQuestionAboutWhichProjectToPickUp_IsSentTheOtherProjects()
    {
        var patio = await AddAsync("Lay the patio", "Order the sand");
        await AddAsync("Restring the guitar", "Buy strings");
        fixture.Clock.Pass(TimeSpan.FromDays(6));
        fixture.Ai.Says = "The patio.";
        fixture.Ai.Received.Clear();

        await SayAsync(patio, "What should I pick up?");

        var input = JsonDocument.Parse(Assert.Single(fixture.Ai.Received).Body).RootElement.GetProperty("input").GetString()!;
        Assert.Contains("Projects under way, the one left longest first:", input, StringComparison.Ordinal);
        Assert.Contains("- Lay the patio: Active, quiet for 6 days. Next: Order the sand", input, StringComparison.Ordinal);
        Assert.Contains("- Restring the guitar: Active, quiet for 6 days. Next: Buy strings", input, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheAiServiceFails_TheQuestionIsKept_AndThePersonIsToldPlainly()
    {
        var id = await AddAsync("Fix the gate", "Find the hinges");
        fixture.Ai.Status = HttpStatusCode.InternalServerError;

        try
        {
            var reply = await SayAsync(id, "What's next?");

            Assert.Equal("The AI service did not answer. Your message is saved, so you can try again in a moment.", reply.GetProperty("assistantText").GetString());

            var conversation = await _client.GetFromJsonAsync<JsonElement>($"/api/conversations/{reply.GetProperty("conversationId").GetGuid()}");
            Assert.Equal("What's next?", conversation.GetProperty("messages")[0].GetProperty("content").GetString());
        }
        finally
        {
            fixture.Ai.Status = HttpStatusCode.OK;
        }
    }

    [Fact]
    public async Task AVoiceCallIsSetUpWithTheSameProjectContext_AndTheKeyStaysOnTheServer()
    {
        var id = await AddAsync("Build the shed", "Lay the base");
        fixture.Ai.Says = "v=0";
        fixture.Ai.Received.Clear();

        using var offer = new StringContent("v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\n", Encoding.UTF8, "application/sdp");
        using var response = await _client.PostAsync($"/api/realtime/session?projectId={id}", offer);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/sdp", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("test-ai-key", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var (address, authorization, body) = Assert.Single(fixture.Ai.Received);
        Assert.Equal("https://api.openai.com/v1/realtime/calls", address.ToString());
        Assert.Equal("Bearer test-ai-key", authorization);
        Assert.Contains("Selected project: Build the shed", body, StringComparison.Ordinal);
        Assert.Contains("Next action: Lay the base", body, StringComparison.Ordinal);
        Assert.Contains("Projects under way, the one left longest first:", body, StringComparison.Ordinal);
    }

    private async Task<Guid> AddAsync(string name, string nextAction)
    {
        var response = await _client.PostAsJsonAsync("/api/projects", new { name, nextAction });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> SayAsync(Guid projectId, string text)
    {
        var response = await _client.PostAsJsonAsync("/api/assistant/message", new { projectId, text });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
