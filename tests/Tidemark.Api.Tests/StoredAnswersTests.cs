using Tidemark.Api.Data;
using Tidemark.Api.Services;

namespace Tidemark.Api.Tests;

/// <summary>
/// The answers given with no AI key. Each is checked word for word, because every word of one is
/// meant to be something the user wrote down, or a date.
/// </summary>
public sealed class StoredAnswersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);

    private static readonly Guid Heating = Guid.NewGuid();

    private static DateTimeOffset DaysAgo(int days) => Now.AddDays(-days).AddHours(-1);

    /// <summary>A van, part converted: two steps ticked off, a third set three weeks ago, and a few notes.</summary>
    private static ProjectEntity Van() => new()
    {
        Name = "Van conversion",
        Slug = "van-conversion",
        Status = "Insulated, no floor yet",
        CurrentObjective = "Sleep in it by Easter.",
        NextAction = "Cut the floor panels.",
        LastActivityAt = DaysAgo(23),
        Events =
        [
            new EventEntity { Kind = EventKinds.Started, At = DaysAgo(400) },
            new EventEntity { Kind = EventKinds.Done, Text = "Strip out the old racking.", At = DaysAgo(60) },
            new EventEntity { Kind = EventKinds.Done, Text = "Fit the insulation.", At = DaysAgo(23) },
            new EventEntity { Kind = EventKinds.Next, Text = "Cut the floor panels.", Before = "Fit the insulation.", At = DaysAgo(23) },
        ],
        Notes =
        [
            new NoteEntity { Content = "Plywood is 12 mm, not 9.", CreatedAt = DaysAgo(40) },
            new NoteEntity { Content = "Leave the wheel arches until the bed frame is in.", CreatedAt = DaysAgo(35) },
            new NoteEntity { Content = "The left door seal leaks. Left it for now.", CreatedAt = DaysAgo(30) },
        ],
    };

    private static string Ask(string question, ProjectEntity? project = null, IReadOnlyList<PastLine>? past = null) =>
        StoredAnswers.Reply(project ?? Van(), [], past ?? [], question, Now);

    [Theory]
    [InlineData("Where did I get to?")]
    [InlineData("Catch me up")]
    [InlineData("status?")]
    public void WhereItStands_IsTheStatus_TheLastThingThatHappened_TheNextStepAndTheAim(string question) => Assert.Equal(
        """
        Van conversion is at: Insulated, no floor yet.
        Last: ticked off "Fit the insulation.", 23 days ago.
        Next: Cut the floor panels.
        Aim: Sleep in it by Easter.
        """.ReplaceLineEndings("\n"),
        Ask(question));

    [Theory]
    [InlineData("What's next?")]
    [InlineData("what do I do now")]
    [InlineData("What should I do?")]
    public void WhatIsNext_IsTheStep_AndHowLongItHasBeenWaiting(string question) =>
        Assert.Equal("Next: Cut the floor panels.\nSet 23 days ago.", Ask(question));

    [Fact]
    public void WithNoNextStep_ThatIsSaid_WithTheLastThingTickedOff()
    {
        var van = Van();
        van.NextAction = "";

        Assert.Equal("No next step set.\nLast ticked off: Fit the insulation., 23 days ago.", Ask("What's next?", van));
    }

    [Theory]
    [InlineData("What have I done so far?")]
    [InlineData("How far have I got?")]
    [InlineData("what's finished")]
    public void WhatIsDone_IsEveryStepTickedOff_NewestFirst_WithItsDay(string question) => Assert.Equal(
        """
        Ticked off on Van conversion:
        - 2 Dec: Fit the insulation.
        - 26 Oct: Strip out the old racking.
        Next: Cut the floor panels.
        """.ReplaceLineEndings("\n"),
        Ask(question));

    [Fact]
    public void ALongListOfStepsTickedOff_ShowsTheNewestFive_AndCountsTheRest()
    {
        var van = Van();
        van.Events = [.. Enumerable.Range(1, 8).Select(step => new EventEntity { Kind = EventKinds.Done, Text = $"Step {step}", At = DaysAgo(400 - step) })];

        var answer = Ask("What have I done?", van);

        Assert.Contains("- 28 Nov 2025: Step 8\n", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("Step 3", answer, StringComparison.Ordinal);
        Assert.Contains("\nand 3 earlier.\n", answer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("When did I last touch this?")]
    [InlineData("How long has it been?")]
    [InlineData("when did I last work on it")]
    public void WhenItWasLastTouched_IsTheDay_AndWhatHappenedOnIt(string question) =>
        Assert.Equal("Last touched 23 days ago, on 2 Dec: ticked off \"Fit the insulation.\".", Ask(question));

    [Fact]
    public void ANoteWrittenAfterTheLastStep_IsTheLastThingThatHappened()
    {
        var van = Van();
        van.Notes.Add(new NoteEntity { Content = "Jigsaw blade is blunt.", CreatedAt = DaysAgo(2) });

        Assert.Contains("Last: noted \"Jigsaw blade is blunt.\", 2 days ago.", Ask("Where did I get to?", van), StringComparison.Ordinal);
    }

    [Fact]
    public void AQuestionAboutASubject_IsAnsweredWithTheNoteThatSaysMostAboutIt_AndNothingElse()
    {
        // Two notes say "left". Only one is about the door seal.
        Assert.Equal("From your notes:\n- The left door seal leaks. Left it for now.", Ask("What did I say about the left door seal?"));

        // "plywood" in the question, "Plywood" in the note; "arches" in the note, "arch" asked for.
        Assert.Equal("From your notes:\n- Plywood is 12 mm, not 9.", Ask("How thick was the plywood?"));
        Assert.Equal("From your notes:\n- Leave the wheel arches until the bed frame is in.", Ask("What about the wheel arch?"));
    }

    [Fact]
    public void WhatIsNext_AboutASubjectInTheNotes_GivesBoth() => Assert.Equal(
        "Next: Cut the floor panels.\nSet 23 days ago.\nFrom your notes:\n- Plywood is 12 mm, not 9.",
        Ask("What's next, and which plywood?"));

    [Fact]
    public void WhatWasSaidInAnEarlierConversation_IsQuoted_WithWhereAndWhen_OneLineFromEach()
    {
        // The question that started a conversation uses the same words as its answer. The answer is
        // what is worth reading back, so each conversation is quoted once.
        PastLine[] past =
        [
            new(Heating, "Heating options", DaysAgo(200).AddMinutes(-1), "Diesel heater, or just a thick sleeping bag?"),
            new(Heating, "Heating options", DaysAgo(200), "A diesel heater draws about 1 amp once it is running, so the leisure battery will cope."),
            new(Guid.NewGuid(), "Electrics", DaysAgo(500), "Fuse the heater feed at 15 amps."),
            new(Guid.NewGuid(), "Windows", DaysAgo(90), "Bonded windows need the panel cut 10 mm oversize."),
        ];

        Assert.Equal(
            """
            From past conversations:
            - "Heating options", 8 Jun: A diesel heater draws about 1 amp once it is running, so the leisure battery will cope.
            - "Electrics", 12 Aug 2025: Fuse the heater feed at 15 amps.
            """.ReplaceLineEndings("\n"),
            Ask("What did we work out about the heater?", past: past));
    }

    [Fact]
    public void ALineThatOnlySharesAPassingWord_IsNotPutBesideTheOneAboutTheSubject()
    {
        PastLine[] past =
        [
            new(Guid.NewGuid(), "Floor build-up", DaysAgo(38), "Battens, insulation board between them, then the plywood."),
            new(Guid.NewGuid(), "Heating", DaysAgo(51), "Diesel heater or just a thick sleeping bag?"),
        ];

        var answer = Ask("How thick is the plywood?", past: past);

        Assert.Contains("- Plywood is 12 mm, not 9.", answer, StringComparison.Ordinal);
        Assert.Contains("\"Floor build-up\"", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("sleeping bag", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEarlierConversationThatSaysLessThanANote_IsNotQuotedBesideIt()
    {
        PastLine[] past = [new(Guid.NewGuid(), "Odd jobs", DaysAgo(10), "The door needs a new handle.")];

        Assert.Equal("From your notes:\n- The left door seal leaks. Left it for now.", Ask("Is the door seal sorted?", past: past));
    }

    [Fact]
    public void ALongMessage_IsCutToThePartAroundTheWordAskedAbout_OnWholeWords()
    {
        var filler = string.Join(' ', Enumerable.Repeat("Then we talked about something else entirely.", 12));
        var message = $"{filler} The solar panel is 175 watts and sits behind the vent. {filler}";
        PastLine[] past = [new(Guid.NewGuid(), "Roof", DaysAgo(5), message)];

        var quoted = Ask("How big is the solar panel?", past: past).Split('\n')[1];

        const string opening = "- \"Roof\", 20 Dec: …";
        Assert.StartsWith(opening, quoted, StringComparison.Ordinal);
        Assert.EndsWith("…", quoted, StringComparison.Ordinal);

        var shown = quoted[opening.Length..^1];
        Assert.Contains("The solar panel is 175 watts", shown, StringComparison.Ordinal);
        Assert.InRange(shown.Length, 120, 220);

        // It opens and closes between words of the message, never part-way through one.
        Assert.Contains($" {shown} ", message, StringComparison.Ordinal);
    }

    [Fact]
    public void WithNoProjectChosen_OrWhenAskedWhatToPickUp_TheAnswerIsTheListAcrossProjects()
    {
        PickupItem[] list =
        [
            new(Guid.NewGuid(), "Van conversion", "Insulated", "Cut the floor panels.", DaysAgo(23), 23, true, false),
            new(Guid.NewGuid(), "Half marathon", "Week 3", "Long run on Sunday.", DaysAgo(1), 1, true, false),
            new(Guid.NewGuid(), "Learn the piano", "Grade 1", "Left hand, slowly.", DaysAgo(0), 0, true, false),
            new(Guid.NewGuid(), "Clear the loft", "Not started", "", DaysAgo(50), 50, false, false),
            new(Guid.NewGuid(), "Paint the fence", "Finished in May", "", DaysAgo(200), 200, false, true),
            new(Guid.NewGuid(), "Learn Welsh", "On hold until spring", "Lesson 4", DaysAgo(80), 80, true, true),
        ];

        const string expected = """
            Pick up Van conversion: quiet for 23 days. Next: Cut the floor panels.
            Then:
            - Half marathon: quiet for a day. Next: Long run on Sunday.
            - Learn the piano: touched in the last day. Next: Left hand, slowly.
            No next step set: Clear the loft.
            Left out as finished or on hold: Paint the fence, Learn Welsh.
            """;

        Assert.Equal(expected.ReplaceLineEndings("\n"), StoredAnswers.Reply(null, list, [], "Hello", Now));
        Assert.Equal(expected.ReplaceLineEndings("\n"), StoredAnswers.Reply(Van(), list, [], "What should I pick up?", Now));
        Assert.Equal(expected.ReplaceLineEndings("\n"), StoredAnswers.Reply(Van(), list, [], "which project needs me", Now));
    }

    [Fact]
    public void WhenNothingHasANextStep_OrThereIsNothingUnderWay_ThatIsWhatIsSaid()
    {
        PickupItem[] stuck =
        [
            new(Guid.NewGuid(), "Clear the loft", "Not started", "", DaysAgo(50), 50, false, false),
            new(Guid.NewGuid(), "Sort the photos", "Not started", "", DaysAgo(9), 9, false, false),
        ];

        Assert.Equal(
            "Nothing has a next step set. Longest untouched: Clear the loft, quiet for 50 days.\nNo next step set: Sort the photos.",
            StoredAnswers.Reply(null, stuck, [], "What should I pick up?", Now));
        Assert.Equal("No projects are under way.", StoredAnswers.Reply(null, [], [], "What should I pick up?", Now));
    }

    [Theory]
    [InlineData("Finished", true)]
    [InlineData("Done, sold it", true)]
    [InlineData("On hold until spring", true)]
    [InlineData("Paused", true)]
    [InlineData("On-hold", true)]
    [InlineData("Half-done", false)]
    [InlineData("Nearly done", false)]
    [InlineData("Not finished", false)]
    [InlineData("Almost complete, snagging left", false)]
    [InlineData("Insulated, no floor yet", false)]
    [InlineData("Holding pattern", false)]
    [InlineData("Unfinished business", false)]
    public void AStatusThatSaysAProjectIsOverOrPutDown_KeepsItOffTheList(string status, bool closed) =>
        Assert.Equal(closed, Pickup.IsClosed(status));
}
