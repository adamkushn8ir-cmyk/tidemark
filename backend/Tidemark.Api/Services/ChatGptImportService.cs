using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Tidemark.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Services;

public sealed class ChatGptImportService(TidemarkDbContext db, ILogger<ChatGptImportService> logger)
{
    public async Task<ImportResult> ImportAsync(IFormFile file, CancellationToken cancellationToken)
    {
        await using var source = file.OpenReadStream();
        await using var jsonStream = await OpenConversationJsonAsync(file.FileName, source, cancellationToken);
        using var document = await JsonDocument.ParseAsync(jsonStream, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The ChatGPT conversations file must contain a JSON array.");

        var projects = await db.Projects.ToListAsync(cancellationToken);
        var importedConversations = 0;
        var importedMessages = 0;
        var skipped = 0;

        foreach (var conversationJson in document.RootElement.EnumerateArray())
        {
            try
            {
                var externalId = GetString(conversationJson, "id") ?? GetString(conversationJson, "conversation_id") ?? Guid.NewGuid().ToString("N");
                if (await db.Conversations.AnyAsync(x => x.Source == "chatgpt" && x.ExternalId == externalId, cancellationToken))
                {
                    skipped++;
                    continue;
                }

                var title = GetString(conversationJson, "title") ?? "Untitled ChatGPT conversation";
                var messages = ExtractMessages(conversationJson).OrderBy(x => x.CreatedAt).ToList();
                var combined = title + " " + string.Join(" ", messages.Take(12).Select(x => x.Content));
                var project = MatchProject(projects, combined);

                var conversation = new ConversationEntity
                {
                    ProjectId = project?.Id,
                    Title = title,
                    Source = "chatgpt",
                    ExternalId = externalId,
                    Summary = messages.FirstOrDefault(x => x.Role == "user")?.Content ?? "Imported ChatGPT conversation",
                    StartedAt = GetTimestamp(conversationJson, "create_time") ?? messages.FirstOrDefault()?.CreatedAt ?? DateTimeOffset.UtcNow,
                    UpdatedAt = GetTimestamp(conversationJson, "update_time") ?? messages.LastOrDefault()?.CreatedAt ?? DateTimeOffset.UtcNow
                };

                foreach (var message in messages)
                {
                    conversation.Messages.Add(new MessageEntity
                    {
                        Role = message.Role,
                        Content = message.Content,
                        CreatedAt = message.CreatedAt
                    });
                }

                db.Conversations.Add(conversation);
                importedConversations++;
                importedMessages += messages.Count;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Skipped an unreadable ChatGPT conversation during import.");
                skipped++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new ImportResult(importedConversations, importedMessages, skipped);
    }

    private static async Task<MemoryStream> OpenConversationJsonAsync(string fileName, Stream source, CancellationToken cancellationToken)
    {
        var output = new MemoryStream();
        if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
            var entry = archive.Entries.FirstOrDefault(x => x.Name.Equals("conversations.json", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("The ZIP did not contain conversations.json.");
            await using var entryStream = entry.Open();
            await entryStream.CopyToAsync(output, cancellationToken);
        }
        else
        {
            await source.CopyToAsync(output, cancellationToken);
        }

        output.Position = 0;
        return output;
    }

    private static IEnumerable<ImportedMessage> ExtractMessages(JsonElement conversation)
    {
        if (!conversation.TryGetProperty("mapping", out var mapping) || mapping.ValueKind != JsonValueKind.Object)
            yield break;

        foreach (var node in mapping.EnumerateObject())
        {
            if (!node.Value.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) continue;
            var role = message.TryGetProperty("author", out var author) ? GetString(author, "role") : null;
            if (role is not ("user" or "assistant" or "system" or "tool")) continue;

            if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object) continue;
            var text = ExtractContent(content);
            if (string.IsNullOrWhiteSpace(text)) continue;

            yield return new ImportedMessage(
                role,
                text.Trim(),
                GetTimestamp(message, "create_time") ?? DateTimeOffset.UtcNow);
        }
    }

    private static string ExtractContent(JsonElement content)
    {
        if (content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            var values = new List<string>();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.String) values.Add(part.GetString() ?? "");
                else if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    values.Add(text.GetString() ?? "");
            }
            return string.Join("\n", values.Where(x => !string.IsNullOrWhiteSpace(x)));
        }

        return GetString(content, "text") ?? "";
    }

    private static ProjectEntity? MatchProject(IEnumerable<ProjectEntity> projects, string text)
    {
        var lower = text.ToLowerInvariant();
        return projects.FirstOrDefault(project =>
            lower.Contains(project.Name.ToLowerInvariant()) ||
            lower.Contains(project.Slug.Replace('-', ' ')));
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTimeOffset? GetTimestamp(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var unixSeconds))
            return DateTimeOffset.FromUnixTimeMilliseconds((long)(unixSeconds * 1000));
        if (value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed;
        return null;
    }

    private sealed record ImportedMessage(string Role, string Content, DateTimeOffset CreatedAt);
}

public sealed record ImportResult(int Conversations, int Messages, int Skipped);
