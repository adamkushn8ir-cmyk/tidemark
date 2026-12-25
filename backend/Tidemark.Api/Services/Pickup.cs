using Tidemark.Api.Data;

namespace Tidemark.Api.Services;

/// <summary>One project as the pick-up list sees it.</summary>
/// <param name="QuietDays">Whole days since anything about the project last changed.</param>
/// <param name="Ready">True when a next step is written down, so it can be picked straight up.</param>
/// <param name="Closed">True when the status says it is over or put down on purpose. Listed last, and never suggested.</param>
public sealed record PickupItem(
    Guid Id,
    string Name,
    string Status,
    string NextAction,
    DateTimeOffset LastActivityAt,
    int QuietDays,
    bool Ready,
    bool Closed);

/// <summary>
/// The answer to "what should I pick up?": the projects with a next step written down, the one
/// left longest first.
/// </summary>
/// <remarks>
/// The order is one rule, on purpose. Anything cleverer has to guess at how much a project matters,
/// and the person asking knows that better than their notes do. What they do not know, three weeks
/// on, is which one they have let slide, and that is a fact the dates hold exactly.
/// </remarks>
public static class Pickup
{
    /// <summary>Words in a status that say a project is over, or has been put down on purpose.</summary>
    private static readonly HashSet<string> ClosedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "done", "finished", "complete", "completed", "shipped", "closed", "archived", "cancelled", "canceled",
        "abandoned", "paused", "parked", "hold", "on-hold",
    };

    /// <summary>Words that turn those round. "Nearly done" is a project very much under way.</summary>
    private static readonly HashSet<string> NotQuiteWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "not", "nearly", "almost", "half", "partly", "mostly", "barely", "never", "nowhere", "isn't", "isnt",
    };

    /// <summary>
    /// Read from the status as the user wrote it, since there is no separate switch to forget to
    /// flip. Whatever is left out this way is named wherever the list is shown, so a status that was
    /// misread is seen and not silently missing.
    /// </summary>
    public static bool IsClosed(string status)
    {
        var words = status.Split([' ', ',', '.', '/', ':', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        return words.Any(ClosedWords.Contains) && !words.Any(NotQuiteWords.Contains);
    }

    /// <summary>Open projects with a next step, the one left longest first; then those with none; then the closed.</summary>
    public static List<PickupItem> Order(IEnumerable<ProjectEntity> projects, DateTimeOffset now) =>
    [
        .. projects
            .Select(project => new PickupItem(
                project.Id,
                project.Name,
                project.Status,
                project.NextAction,
                project.LastActivityAt,
                DaysSince(project.LastActivityAt, now),
                project.NextAction.Length > 0,
                IsClosed(project.Status)))
            .OrderBy(item => item.Closed)
            .ThenByDescending(item => item.Ready || item.Closed)
            .ThenBy(item => item.Closed ? default : item.LastActivityAt)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Whole days, counted in 24 hours. The server does not know when the reader's midnight is.</summary>
    public static int DaysSince(DateTimeOffset then, DateTimeOffset now) => Math.Max(0, (int)Math.Floor((now - then).TotalDays));

    public static string Quiet(int days) => days switch
    {
        0 => "touched in the last day",
        1 => "quiet for a day",
        _ => $"quiet for {days} days",
    };

    public static string Ago(int days) => days switch
    {
        0 => "in the last day",
        1 => "a day ago",
        _ => $"{days} days ago",
    };
}
