using Tidemark.Api.Services;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/import")]
public sealed class ImportController(ChatGptImportService importer) : ControllerBase
{
    [HttpPost("chatgpt")]
    [RequestSizeLimit(250_000_000)]
    public async Task<IActionResult> ImportChatGpt(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length == 0) return BadRequest(new { error = "Select a non-empty JSON or ZIP file." });
        if (!file.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            !file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "Only a ChatGPT export ZIP or conversations.json is supported." });

        try
        {
            return Ok(await importer.ImportAsync(file, cancellationToken));
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            return BadRequest(new { error = "That file is not a ChatGPT export this version can read." });
        }
    }
}
