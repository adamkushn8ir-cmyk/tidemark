using System.Globalization;
using System.Text.RegularExpressions;
using Tidemark.Api.Data;

namespace Tidemark.Api.Services;

/// <summary>Something said in an earlier conversation about the project.</summary>
public sealed record PastLine(Guid ConversationId, string ConversationTitle, DateTimeOffset At, string Content);

/// <summary>
/// Answers from what is stored, with no AI behind it: where a project stands, what is next, what has
/// been ticked off, when it was last touched, what the notes and earlier conversations say about a
/// subject, and which project to pick up.
/// </summary>
/// <remarks>
/// Every line of every answer is something the user wrote down, or a date. Nothing is inferred and
/// nothing is reworded, which is what makes this safe to run without a model: it cannot be wrong
/// about a project in any way the project's own record is not.
/// </remarks>
public static partial class StoredAnswers
{
    private const int NotesShown = 3;
    private const int PastLinesShown = 2;
    private const int StepsShown = 5;
    private const int SnippetLength = 220;

    /// <summary>Words that shape a question and say nothing about its subject.</summary>
    private static readonly HashSet<string> EmptyWords = new(StringComparer.Ordinal)
    {
        "what", "when", "where", "which", "about", "have", "with", "this", "that", "does", "were", "been", "from",
        "they", "them", "there", "here", "would", "could", "should", "project", "next", "step", "steps", "done",
        "last", "time", "tell", "know", "said", "decide", "decided", "think", "much", "many", "long", "still",
        "just", "into", "your", "mine", "going", "doing", "again", "remind", "anything", "something", "thing",
        "things", "note", "notes", "noted", "wrote", "write", "mention", "mentioned", "remember", "want", "need",
    };

    public static string Reply(
        ProjectEntity? project,
        IReadOnlyList<PickupItem> pickup,
        IReadOnlyList<PastLine> past,
        string question,
        DateTimeOffset now)
    {
        var words = Words(question);
        var asked = " " + string.Join(' ', words) + " ";

        if (project is null || AsksAcrossProjects(question))
        {
            return PickUp(pickup);
        }

        var lines = new List<string>();

        if (words.Exists(word => word is "done" or "finished" or "completed" or "achieved" or "progress") || asked.Contains(" so far ") || asked.Contains(" how far "))
        {
            lines.AddRange(TickedOff(project, now));
        }
        else if (asked.Contains(" how long ") || (words.Contains("when") && words.Exists(word => word is "last" or "touch" or "touched" or "work" or "worked" or "look" or "looked")))
        {
            lines.Add(LastTouched(project, now));
        }
        else if (words.Contains("next") || asked.Contains(" what now ") || asked.Contains(" what do i do ") || asked.Contains(" what should i do ") || asked.Contains(" to do "))
        {
            lines.AddRange(Next(project, now));
        }

        var topical = Topical(project, past, ContentWords(question), now);

        if (lines.Count == 0 && topical.Count == 0)
        {
            lines.AddRange(Briefing(project, now));
        }

        lines.AddRange(topical);
        return string.Join("\n", lines);
    }

    /// <summary>The words of a question that could be its subject, for finding earlier conversations by.</summary>
    public static List<string> ContentWords(string question) =>
        [.. Words(question).Where(word => word.Length > 3 && !EmptyWords.Contains(word)).Select(Stem).Distinct()];

    /// <summary>
    /// True for the one kind of question that is about every project at once: which to pick up.
    /// Anything else asked from inside a project is about that project alone.
    /// </summary>
    public static bool AsksAcrossProjects(string question)
    {
        var asked = " " + string.Join(' ', Words(question)) + " ";

        return asked.Contains(" pick up ") || asked.Contains(" pick back up ") || asked.Contains(" which project ")
            || asked.Contains(" my projects ") || asked.Contains(" all projects ") || asked.Contains(" what should i work on ")
            || asked.Contains(" what am i working on ");
    }

    private static string PickUp(IReadOnlyList<PickupItem> pickup)
    {
        var ready = pickup.Where(item => item.Ready && !item.Closed).ToList();
        var stuck = pickup.Where(item => !item.Ready && !item.Closed).ToList();
        var closed = pickup.Where(item => item.Closed).ToList();
        var lines = new List<string>();

        if (ready.Count > 0)
        {
            lines.Add($"Pick up {ready[0].Name}: {Pickup.Quiet(ready[0].QuietDays)}. Next: {ready[0].NextAction}");

            if (ready.Count > 1)
            {
                lines.Add("Then:");
                lines.AddRange(ready.Skip(1).Select(item => $"- {item.Name}: {Pickup.Quiet(item.QuietDays)}. Next: {item.NextAction}"));
            }
        }
        else if (stuck.Count > 0)
        {
            // With nothing ready, the list is ordered by neglect alone: the one left longest leads.
            stuck = [.. stuck.OrderBy(item => item.LastActivityAt)];
            lines.Add($"Nothing has a next step set. Longest untouched: {stuck[0].Name}, {Pickup.Quiet(stuck[0].QuietDays)}.");
            stuck = [.. stuck.Skip(1)];
        }
        else
        {
            lines.Add("No projects are under way.");
        }

        if (stuck.Count > 0)
        {
            lines.Add("No next step set: " + string.Join(", ", stuck.Select(item => item.Name)) + ".");
        }

        if (closed.Count > 0)
        {
            lines.Add("Left out as finished or on hold: " + string.Join(", ", closed.Select(item => item.Name)) + ".");
        }

        return string.Join("\n", lines);
    }

    private static IEnumerable<string> Briefing(ProjectEntity project, DateTimeOffset now)
    {
        yield return $"{project.Name} is at: {project.Status}.";

        if (Latest(project) is { } last)
        {
            yield return $"Last: {last.What}, {Pickup.Ago(Pickup.DaysSince(last.At, now))}.";
        }

        yield return project.NextAction.Length > 0 ? $"Next: {project.NextAction}" : "No next step set.";

        if (project.CurrentObjective.Length > 0)
        {
            yield return $"Aim: {project.CurrentObjective}";
        }
    }

    private static IEnumerable<string> TickedOff(ProjectEntity project, DateTimeOffset now)
    {
        var done = project.Events.Where(entry => entry.Kind == EventKinds.Done).OrderByDescending(entry => entry.At).ToList();

        if (done.Count == 0)
        {
            yield return $"Nothing ticked off on {project.Name} yet.";
        }
        else
        {
            yield return $"Ticked off on {project.Name}:";

            foreach (var step in done.Take(StepsShown))
            {
                yield return $"- {Day(step.At, now)}: {step.Text}";
            }

            if (done.Count > StepsShown)
            {
                yield return $"and {done.Count - StepsShown} earlier.";
            }
        }

        yield return project.NextAction.Length > 0 ? $"Next: {project.NextAction}" : "No next step set.";
    }

    private static string LastTouched(ProjectEntity project, DateTimeOffset now) => Latest(project) is { } last
        ? $"Last touched {Pickup.Ago(Pickup.DaysSince(last.At, now))}, on {Day(last.At, now)}: {last.What}."
        : $"Last touched {Pickup.Ago(Pickup.DaysSince(project.LastActivityAt, now))}, on {Day(project.LastActivityAt, now)}.";

    private static IEnumerable<string> Next(ProjectEntity project, DateTimeOffset now)
    {
        if (project.NextAction.Length > 0)
        {
            var set = project.Events
                .Where(entry => entry.Kind == EventKinds.Next && entry.Text == project.NextAction)
                .OrderByDescending(entry => entry.At)
                .FirstOrDefault();

            yield return $"Next: {project.NextAction}";

            if (set is not null)
            {
                yield return $"Set {Pickup.Ago(Pickup.DaysSince(set.At, now))}.";
            }

            yield break;
        }

        yield return "No next step set.";

        if (project.Events.Where(entry => entry.Kind == EventKinds.Done).OrderByDescending(entry => entry.At).FirstOrDefault() is { } done)
        {
            yield return $"Last ticked off: {done.Text}, {Pickup.Ago(Pickup.DaysSince(done.At, now))}.";
        }
    }

    /// <summary>What the notes and earlier conversations say about the words in the question.</summary>
    private static List<string> Topical(ProjectEntity project, IReadOnlyList<PastLine> past, List<string> subject, DateTimeOffset now)
    {
        var lines = new List<string>();

        if (subject.Count == 0)
        {
            return lines;
        }

        // "How thick is the plywood?" is about plywood. In an English question the thing asked about
        // tends to come last, so the last word counts double: a line about a thick sleeping bag is
        // then not put beside the one that answers.
        int Matches(string text)
        {
            var stems = Words(text).Select(Stem).ToHashSet(StringComparer.Ordinal);
            return subject.Count(stems.Contains) + (stems.Contains(subject[^1]) ? 1 : 0);
        }

        // A note about both "left" and "shoe" answers a question about the left shoe. One that only
        // says "left" is about something else, and is shown only when nothing says more.
        List<(T Item, int Score)> Best<T>(IEnumerable<T> items, Func<T, string> text, int most)
        {
            var scored = items.Select(item => (Item: item, Score: Matches(text(item)))).Where(entry => entry.Score > 0).ToList();
            var top = scored.Count == 0 ? 0 : scored.Max(entry => entry.Score);
            return [.. scored.Where(entry => entry.Score == top).Take(most)];
        }

        var notes = Best(project.Notes.OrderByDescending(note => note.CreatedAt), note => note.Content, NotesShown);

        // One line from each conversation: the one that says most, and of two that say as much, the
        // later, since an answer comes after its question and repeats the question's words.
        // A line that is only a question says nothing to read back: "What about the oatmeal?" is not
        // something that was worked out about the oatmeal.
        var perConversation = past
            .Where(line => !line.Content.TrimEnd().EndsWith('?'))
            .GroupBy(line => line.ConversationId)
            .Select(lines => lines.OrderByDescending(line => Matches(line.Content)).ThenByDescending(line => line.At).First());
        var said = Best(perConversation.OrderByDescending(line => line.At), line => line.Content, PastLinesShown);

        if (notes.Count > 0)
        {
            lines.Add("From your notes:");
            lines.AddRange(notes.Select(entry => $"- {entry.Item.Content}"));
        }

        // An earlier conversation is quoted only when it says at least as much as the notes do.
        if (said.Count > 0 && (notes.Count == 0 || said[0].Score >= notes[0].Score))
        {
            lines.Add("From past conversations:");
            lines.AddRange(said.Select(entry => $"- \"{entry.Item.ConversationTitle}\", {Day(entry.Item.At, now)}: {Snippet(entry.Item.Content, subject)}"));
        }

        return lines;
    }

    /// <summary>The newest thing on record for the project: an event or a note, whichever came later.</summary>
    private static (string What, DateTimeOffset At)? Latest(ProjectEntity project)
    {
        var happened = project.Events.OrderByDescending(entry => entry.At).ThenByDescending(entry => Weight(entry.Kind)).FirstOrDefault();
        var noted = project.Notes.OrderByDescending(note => note.CreatedAt).FirstOrDefault();

        if (noted is not null && (happened is null || noted.CreatedAt > happened.At))
        {
            return ($"noted \"{noted.Content}\"", noted.CreatedAt);
        }

        return happened is null ? null : (Describe(happened), happened.At);
    }

    /// <summary>Ticking a step off and setting the next happen in one moment. The step done is the news.</summary>
    private static int Weight(string kind) => kind == EventKinds.Done ? 1 : 0;

    public static string Describe(EventEntity entry) => entry.Kind switch
    {
        EventKinds.Done => $"ticked off \"{entry.Text}\"",
        EventKinds.Next => entry.Text.Length > 0 ? $"next step set to \"{entry.Text}\"" : "next step cleared",
        EventKinds.Status => $"status changed to \"{entry.Text}\"",
        EventKinds.Aim => entry.Text.Length > 0 ? $"aim set to \"{entry.Text}\"" : "aim cleared",
        _ => "started",
    };

    /// <summary>A date as it is said aloud, with the year only when it is not this one.</summary>
    public static string Day(DateTimeOffset at, DateTimeOffset now) =>
        at.ToString(at.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The part of a long message around the first word that matched.</summary>
    private static string Snippet(string content, List<string> subject)
    {
        var text = Spaces().Replace(content, " ").Trim();

        if (text.Length <= SnippetLength)
        {
            return text;
        }

        var first = WordPattern().Matches(text).FirstOrDefault(match => subject.Contains(Stem(match.Value.ToLowerInvariant())))?.Index ?? 0;
        var start = Math.Max(0, Math.Min(first - (SnippetLength / 3), text.Length - SnippetLength));

        // Start and stop on whole words, so a snippet never opens or closes mid-word.
        if (start > 0)
        {
            start = text.IndexOf(' ', start) + 1;
        }

        var end = Math.Min(text.Length, start + SnippetLength);

        if (end < text.Length && text.LastIndexOf(' ', end) is var space && space > start)
        {
            end = space;
        }

        return (start > 0 ? "…" : string.Empty) + text[start..end] + (end < text.Length ? "…" : string.Empty);
    }

    private static List<string> Words(string text) => [.. WordPattern().Matches(text.ToLowerInvariant().Replace('’', '\'').Replace("'", string.Empty)).Select(match => match.Value)];

    /// <summary>"shoes" and "shoe" are one word. Nothing cleverer: a wrong stem would match the wrong note.</summary>
    private static string Stem(string word) => word.Length > 4 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word;

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
