using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tidemark.Api.Data;
using Tidemark.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/realtime")]
public sealed class RealtimeController(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    TidemarkDbContext db,
    OpenAiService openAi,
    ILogger<RealtimeController> logger) : ControllerBase
{
    [HttpPost("session")]
    [Consumes("application/sdp", "text/plain")]
    public async Task<IActionResult> CreateSession([FromQuery] Guid? projectId, CancellationToken cancellationToken)
    {
        var apiKey = configuration["OpenAI:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            return Problem("OPENAI_API_KEY is not configured on the server.", statusCode: 503);

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var offerSdp = await reader.ReadToEndAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(offerSdp)) return BadRequest("An SDP offer is required.");

        var projects = await db.Projects.AsNoTracking().Include(x => x.Notes).Include(x => x.Events).AsSplitQuery()
            .OrderByDescending(x => x.LastActivityAt).ToListAsync(cancellationToken);
        var selectedProject = projectId is null ? null : projects.FirstOrDefault(x => x.Id == projectId);
        var session = new
        {
            type = "realtime",
            model = configuration["OpenAI:RealtimeModel"] ?? "gpt-realtime-2.1",
            output_modalities = new[] { "audio" },
            audio = new
            {
                input = new
                {
                    transcription = new { model = "gpt-4o-mini-transcribe" },
                    turn_detection = new
                    {
                        type = "semantic_vad",
                        eagerness = configuration["OpenAI:RealtimeVadEagerness"] ?? "low",
                        create_response = true,
                        interrupt_response = true
                    }
                },
                output = new
                {
                    voice = configuration["OpenAI:RealtimeVoice"] ?? "cedar"
                }
            },
            instructions = openAi.BuildRealtimeInstructions(selectedProject, projects)
        };

        using var form = new MultipartFormDataContent();
        var sdpContent = new StringContent(offerSdp, Encoding.UTF8);
        sdpContent.Headers.ContentType = new MediaTypeHeaderValue("application/sdp");
        form.Add(sdpContent, "sdp");
        form.Add(new StringContent(JsonSerializer.Serialize(session), Encoding.UTF8, "application/json"), "session");

        using var upstream = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/realtime/calls");
        upstream.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        upstream.Headers.Add("OpenAI-Safety-Identifier", "tidemark-owner");
        upstream.Content = form;

        var client = httpClientFactory.CreateClient();
        using var response = await client.SendAsync(upstream, cancellationToken);
        var answer = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("Realtime session creation failed with {Status}: {Body}", response.StatusCode, answer);
            return Problem("Realtime voice session creation failed.", statusCode: (int)response.StatusCode);
        }

        return Content(answer, "application/sdp", Encoding.UTF8);
    }
}
