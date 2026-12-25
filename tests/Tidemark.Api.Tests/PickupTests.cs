using System.Net.Http.Json;
using System.Text.Json;

namespace Tidemark.Api.Tests;

/// <summary>"What should I pick up?", asked of the list and asked in conversation.</summary>
public sealed class PickupTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private readonly HttpClient _client = fixture.SignedIn();

    [Fact]
    public async Task TheProjectLeftLongestComesFirst_ThoseWithNoNextStepComeLast_AndAskingIsNotTouching()
    {
        var day = TimeSpan.FromDays(1);

        var van = await AddAsync("Van conversion", "Insulated", "Cut the floor panels");
        fixture.Clock.Pass(10 * day);
        var piano = await AddAsync("Learn the piano", "Grade 1", "Left hand of the minuet");
        fixture.Clock.Pass(2 * day);
        var loft = await AddAsync("Clear the loft", "Not started", nextAction: null);
        var fence = await AddAsync("Paint the fence", "Finished in May", "Nothing");
        var welsh = await AddAsync("Learn Welsh", "On hold until spring", "Lesson 4");
        fixture.Clock.Pass(18 * day);

        var mine = await MineAsync(van, piano, loft);

        // Finished and on hold come after everything else, marked, whatever their dates.
        var all = await MineAsync(van, piano, loft, fence, welsh);
        Assert.Equal(["Van conversion", "Learn the piano", "Clear the loft"], all.Take(3).Select(Name));
        Assert.Equal([false, false, false, true, true], all.Select(item => item.GetProperty("closed").GetBoolean()));
        Assert.Equal([30, 20, 18], mine.Select(item => item.GetProperty("quietDays").GetInt32()));
        Assert.Equal([true, true, false], mine.Select(item => item.GetProperty("ready").GetBoolean()));

        // Asked in conversation, with no AI key, it is the same list in the same order.
        var said = await SayAsync(piano, "What should I pick up?");
        Assert.StartsWith("Pick up ", said, StringComparison.Ordinal);
        Assert.True(said.IndexOf("Van conversion: quiet for 30 days. Next: Cut the floor panels", StringComparison.Ordinal)
            < said.IndexOf("- Learn the piano: quiet for 20 days. Next: Left hand of the minuet", StringComparison.Ordinal));
        Assert.Contains("Clear the loft", said[said.IndexOf("No next step set:", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.EndsWith("Left out as finished or on hold: Learn Welsh, Paint the fence.", said, StringComparison.Ordinal);

        // Asking moved nothing. The piano was asked from and is still 20 days quiet.
        Assert.Equal([30, 20, 18], (await MineAsync(van, piano, loft)).Select(item => item.GetProperty("quietDays").GetInt32()));

        // A note is a change. The van drops down the list and the piano is now the one to pick up.
        await _client.PostAsJsonAsync($"/api/projects/{van}/notes", new { content = "Plywood is 12 mm, not 9." });
        Assert.Equal(["Learn the piano", "Van conversion", "Clear the loft"], (await MineAsync(van, piano, loft)).Select(Name));

        // Giving the loft a next step makes it something that can be picked up.
        await _client.PatchAsJsonAsync($"/api/projects/{loft}", new { nextAction = "Borrow the ladder" });
        Assert.All(await MineAsync(van, piano, loft), item => Assert.True(item.GetProperty("ready").GetBoolean()));
    }

    private static string Name(JsonElement item) => item.GetProperty("name").GetString()!;

    /// <summary>The list, narrowed to this test's projects: the database also holds the example one.</summary>
    private async Task<List<JsonElement>> MineAsync(params Guid[] ids) =>
        [.. (await _client.GetFromJsonAsync<JsonElement>("/api/pickup")).EnumerateArray().Where(item => ids.Contains(item.GetProperty("id").GetGuid()))];

    private async Task<Guid> AddAsync(string name, string status, string? nextAction)
    {
        var response = await _client.PostAsJsonAsync("/api/projects", new { name, status, nextAction });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<string> SayAsync(Guid projectId, string text)
    {
        var response = await _client.PostAsJsonAsync("/api/assistant/message", new { projectId, text });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("assistantText").GetString()!;
    }
}
