using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0007 (reader and ask): who is travelling, asked once before the first search, and how the
/// party becomes a hotel theme. A real ConversationStateManager over a real
/// PackageConversationStateManager, with fake intent, extraction and party reader.
/// </summary>
public sealed class PackagePartyTests
{
    private const string SessionId = StateManagerFactory.SessionId;
    private const string ReaderQuestion = "Cancun in December sounds lovely! Who's joining you, and is it a special occasion?";

    private static PackageExtractionResult CancunInDecember() => new()
    {
        DestinationCode = "CUN",
        DestinationName = "Cancun",
        Month = "December"
    };

    // Far beyond any test's run: only the turn's own release can cancel a read.
    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(1);

    private static TripPartyRead Read(Party? party = null, Occasion? occasion = null, string? question = null) => new(party, occasion, question);

    // ---- AC1, AC1b, AC1c, AC1d, AC1e, AC1f ----

    [Fact]
    public async Task BuildStateAsync_ShouldAskTheReadersQuestion_BeforeTheFirstSearch()
    {
        // Arrange
        var talk = new Talk();

        // Act
        var state = await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal(ReaderQuestion, state.FollowUpQuestion);
        Assert.Equal(PackageParty.Options, state.FollowupOptions.Select(o => o.Question));
        Assert.True(state.PackageState.PartyAsked);
        Assert.False(state.PackageState.PackageSearched);
        Assert.Equal(ReaderQuestion, state.PackageState.PartyQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAskTheFallbackQuestion_WhenTheReaderTimesOut()
    {
        // Arrange
        var talk = new Talk();

        // Act
        var state = await talk.Say("Cancun in December", CancunInDecember(), read: null);

        // Assert
        Assert.Equal(PackageParty.FallbackQuestion, state.FollowUpQuestion);
        Assert.Equal(PackageParty.Options, state.FollowupOptions.Select(o => o.Question));
        Assert.True(state.PackageState!.PartyAsked);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAskTheFallbackQuestion_WhenTheReaderIsSlowerThanItsTimeout()
    {
        // Arrange
        var talk = new Talk(partyTimeout: TimeSpan.FromMilliseconds(50));
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Read(Party.Family);
        };

        // Act
        var state = await talk.Say("Cancun in December", CancunInDecember());

        // Assert
        Assert.Equal(PackageParty.FallbackQuestion, state.FollowUpQuestion);
        Assert.Null(state.PackageState!.Party);
        Assert.True(talk.Reader.Token.IsCancellationRequested);
    }

    [Theory]
    [InlineData("Who is coming along on this trip")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BuildStateAsync_ShouldAskTheFallbackQuestion_WhenTheReadersQuestionHasNoQuestionMark(string question)
    {
        // Arrange
        var talk = new Talk();

        // Act
        var state = await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: question));

        // Assert
        Assert.Equal(PackageParty.FallbackQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAskTheFallbackQuestion_WhenTheReadersQuestionIsTooLong()
    {
        // Arrange
        var talk = new Talk();
        var tooLong = new string('a', 199) + "?";

        // Act
        var state = await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: tooLong));

        // Assert
        Assert.Equal(200, tooLong.Length);
        Assert.Equal(PackageParty.FallbackQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldUseTheReadersQuestionButNotItsParty_WhenAMonthChipIsTapped()
    {
        // Arrange
        var talk = new Talk(followUp: _ => FollowUpQuestionParser.Write("When would you like to travel?", ["November 2026", "December 2026"], FollowUpFields.TravelDate));
        var first = await talk.Say("Cancun", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" });
        Assert.Contains(first.FollowupOptions, o => o.Question == "December 2026");
        talk.Reader.Contexts.Clear();

        // Act
        var state = await talk.Say("December 2026", new PackageExtractionResult(), read: Read(Party.Family, null, "December in Cancun, lovely! Who's coming along?"));

        // Assert
        var context = Assert.Single(talk.Reader.Contexts);
        Assert.Equal(TripPartyMode.QuestionOnly, context.Mode);
        Assert.Equal("December in Cancun, lovely! Who's coming along?", state.FollowUpQuestion);
        Assert.Equal(PackageParty.Options, state.FollowupOptions.Select(o => o.Question));
        Assert.Null(state.PackageState!.Party);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
    }

    [Fact]
    public async Task BuildStateAsync_ShouldSearchOnTheFirstTurn_WhenAskingIsSwitchedOff()
    {
        // Arrange
        var talk = new Talk(ask: false);

        // Act
        var state = await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.True(state.PackageState.PackageSearched);
        Assert.False(state.PackageState.PartyAsked);
        Assert.NotEqual(ReaderQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotCallTheReader_WhenARefinementChipIsTappedAfterASearch()
    {
        // Arrange
        var talk = new Talk();
        talk.Seed(options: ["Spa", "Golf"]);

        // Act
        var state = await talk.Say("Spa", new PackageExtractionResult(), read: Read(Party.Family, null, ReaderQuestion));

        // Assert
        Assert.Equal(0, talk.Reader.Calls);
        Assert.Equal("Spa", state.PackageState!.HotelThemes);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotCallTheReader_ForARefinementChipAfterASearch_EvenWhenNeverAsked()
    {
        // Arrange: asking on, never asked (it was off for the first search), but a search has happened.
        var talk = new Talk();
        talk.Seed(options: ["Spa", "Golf"], tweak: p => p.PartyAsked = false);

        // Act
        var state = await talk.Say("Spa", new PackageExtractionResult(), read: Read(Party.Family, null, ReaderQuestion));

        // Assert
        Assert.Equal(0, talk.Reader.Calls);
        Assert.Equal("Spa", state.PackageState!.HotelThemes);
    }

    [Theory]
    [InlineData(false, false)] // asking switched off
    [InlineData(true, true)] // already asked
    public async Task BuildStateAsync_ShouldNotCallTheReader_ForAnOfferedOption_WhenTheQuestionCanNoLongerBeAsked(bool ask, bool partyAsked)
    {
        // Arrange
        var talk = new Talk(ask: ask);
        talk.Seed(options: ["February 2027", "March 2027"], tweak: p =>
        {
            p.PackageSearched = false;
            p.PartyAsked = partyAsked;
        });

        // Act
        var state = await talk.Say("March 2027", new PackageExtractionResult(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.Equal(0, talk.Reader.Calls);
        Assert.Equal("March", state.PackageState!.Month);
    }

    // ---- step B guards: each stops the question on a turn that is otherwise ready and unasked ----

    /// <summary>Cancun in December, never searched and never asked, with these options last offered.</summary>
    private static Talk Unasked(params string[] options)
    {
        var talk = new Talk();
        talk.Seed(options: options, tweak: p =>
        {
            p.PackageSearched = false;
            p.PartyAsked = false;
        });
        return talk;
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenARefinementWasApplied()
    {
        // Arrange: a price facet, so the themes stay empty and only the refinement guard can stop the question.
        var talk = Unasked("Under $1,100", "5 stars and up");

        // Act
        var state = await talk.Say("Under $1,100", new PackageExtractionResult(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.Equal("1100", state.PackageState!.MaxPrice);
        Assert.False(state.PackageState.PartyAsked);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenAControlIsRequested()
    {
        // Arrange
        var talk = Unasked();

        // Act
        var state = await talk.Say("Select Price", new PackageExtractionResult(), picked: new ChatRequestInputs(null, null, "PR"), read: Read(question: ReaderQuestion));

        // Assert
        Assert.False(state.PackageState!.PartyAsked);
        Assert.Equal(PackageControlRequest.PriceQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenAnOfferedDepartureIsPicked()
    {
        // Arrange
        const string departure = "Try Dec 5 to Dec 9, 2026 (4 nights)";
        var talk = Unasked(departure);

        // Act
        var state = await talk.Say(departure, new PackageExtractionResult(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.Equal("2026-12-05", state.PackageState!.DepartureDate);
        Assert.False(state.PackageState.PartyAsked);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenANoResultsCommandIsTapped()
    {
        // Arrange
        var talk = Unasked(PackageNoResults.SearchWithoutFilters);

        // Act
        var state = await talk.Say(PackageNoResults.SearchWithoutFilters, new PackageExtractionResult(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.False(state.PackageState!.PartyAsked);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAsk_WhenNoGuardApplies()
    {
        // Arrange: the same seed as the guard tests, with a typed reply: the question is asked.
        var talk = Unasked();

        // Act
        var state = await talk.Say("sounds good", new PackageExtractionResult(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.True(state.PackageState!.PartyAsked);
        Assert.Equal(ReaderQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotReuseALastTurnsQuestion_WhenThisTurnReadsNothing()
    {
        // Arrange: turn 1 reads a question but cannot ask it (no "when" yet).
        var talk = new Talk();
        await talk.Say("Cancun", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" }, read: Read(question: ReaderQuestion));

        // Act: turn 2 answers an amenities control (no party read) and becomes ready.
        var state = await talk.Say(
            "Spa",
            new PackageExtractionResult { Month = "December" },
            picked: new ChatRequestInputs(null, null, "AM", PickedItems: ["Spa"]),
            read: Read(question: "A stale question from the last turn?"));

        // Assert
        Assert.True(state.PackageState!.PartyAsked);
        Assert.Equal(PackageParty.FallbackQuestion, state.FollowUpQuestion);
        Assert.Null(state.PackageState.PartyQuestion);
    }

    // ---- F006: a party or an occasion that maps to no theme still answers the question ----

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenASoloTravellerIsRead()
    {
        // Arrange: Solo has no theme, so only the Party guard can stop the question.
        var talk = new Talk();

        // Act
        var state = await talk.Say("travelling solo to Cancun in December", CancunInDecember(), read: Read(Party.Solo, null, ReaderQuestion));

        // Assert
        Assert.Equal(Party.Solo, state.PackageState!.Party);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
        Assert.False(state.PackageState.PartyAsked);
        Assert.True(state.PackageState.ReadyForMcp);
        Assert.False(PackageParty.WasAsked(state.FollowupOptions));
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenOnlyABirthdayIsRead()
    {
        // Arrange: a birthday with no party has no theme, so only the Occasion guard can stop the question.
        var talk = new Talk();

        // Act
        var state = await talk.Say("a birthday trip, Cancun in December", CancunInDecember(), read: Read(null, Occasion.Birthday, ReaderQuestion));

        // Assert
        Assert.Null(state.PackageState!.Party);
        Assert.Equal(Occasion.Birthday, state.PackageState.Occasion);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
        Assert.False(state.PackageState.PartyAsked);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAskForDates_NotTheParty_WhenPickedDatesAreRejected()
    {
        // Arrange: ready (Cancun in December), never asked; the calendar sends a return before the departure.
        var talk = Unasked();

        // Act
        var state = await talk.Say(
            "2026-12-10 to 2026-12-05",
            new PackageExtractionResult(),
            picked: new ChatRequestInputs("2026-12-10", "2026-12-05"),
            read: Read(question: ReaderQuestion));

        // Assert
        Assert.False(state.PackageState!.PartyAsked);
        Assert.Equal(ConversationStateManager.TravelDatesQuestion, state.FollowUpQuestion);
    }

    // ---- S3: a prestarted run is adopted only for the same prompt ----

    [Fact]
    public async Task BuildStateAsync_ShouldNotAdoptAPrestartedRun_ForADifferentPrompt()
    {
        // Arrange: the prestarted read (for another prompt) never finishes; the build's own read finds a family.
        var talk = new Talk(partyTimeout: TimeSpan.FromSeconds(5));
        talk.Reader.Custom = async (context, token) =>
        {
            if (context.Message == "prompt A")
            {
                await Task.Delay(Timeout.Infinite, token);
            }

            return Read(Party.Family);
        };
        using var prestarted = talk.Factory.PackageStateManager.PrestartPartyRead(SessionId, "prompt A", readParty: true);

        // Act
        var state = await talk.Factory.PackageStateManager.BuildStateAsync(
            SessionId,
            "prompt B",
            StateManagerFactory.Origin,
            Task.FromResult(CancunInDecember()),
            PackageFollowUpPolicy.Always,
            readParty: true);

        // Assert
        Assert.Equal(2, talk.Reader.Calls);
        Assert.Equal(new[] { "prompt A", "prompt B" }, talk.Reader.Contexts.Select(c => c.Message));
        Assert.True(talk.Reader.Tokens[0].IsCancellationRequested);
        Assert.Equal(Party.Family, state.Party);
    }

    // ---- AC36: adoption needs the same readParty ----

    [Fact]
    public async Task BuildStateAsync_ShouldStartANewRead_WhenThePrestartWasPlannedWithoutReadingTheParty()
    {
        // Arrange: prestarted for a TH control answer (readParty false), then built with readParty true.
        var talk = new Talk();
        talk.Reader.Returns(Read(Party.Family));
        using var prestarted = talk.Factory.PackageStateManager.PrestartPartyRead(SessionId, "family trip", readParty: false);

        // Act
        var state = await talk.Factory.PackageStateManager.BuildStateAsync(
            SessionId, "family trip", StateManagerFactory.Origin, Task.FromResult(CancunInDecember()), PackageFollowUpPolicy.Always, readParty: true);

        // Assert
        Assert.Equal(1, talk.Reader.Calls);
        Assert.Equal(Party.Family, state.Party);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldReleaseAPrestartedRead_WhenTheBuildDoesNotReadTheParty()
    {
        // Arrange: prestarted with readParty true (the read hangs), then built with readParty false.
        var talk = new Talk(partyTimeout: LongTimeout);
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Read(Party.Family);
        };
        using var prestarted = talk.Factory.PackageStateManager.PrestartPartyRead(SessionId, "family trip", readParty: true);

        // Act
        // Bounded: an adoption regression would wait on the hanging read; it fails here instead.
        var state = await talk.Factory.PackageStateManager.BuildStateAsync(
            SessionId, "family trip", StateManagerFactory.Origin, Task.FromResult(CancunInDecember()), PackageFollowUpPolicy.Always, readParty: false)
            .WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.True(talk.Reader.Tokens[0].IsCancellationRequested);
        Assert.Equal(1, talk.Reader.Calls);
        Assert.Null(state.Party);
    }

    // ---- AC37: no question-only read when the question can no longer fire ----

    [Theory]
    [InlineData("party")]
    [InlineData("occasion")]
    [InlineData("theme")]
    public async Task BuildStateAsync_ShouldNotCallTheReader_ForAnOfferedOption_WhenThePartyOrAThemeIsKnown(string known)
    {
        // Arrange: Ask on, never asked, never searched, but the party (or occasion, or a theme) is known.
        var talk = new Talk();
        talk.Seed(options: ["February 2027", "March 2027"], tweak: p =>
        {
            p.PackageSearched = false;
            p.PartyAsked = false;
            switch (known)
            {
                case "party": p.Party = Party.Couple; break;
                case "occasion": p.Occasion = Occasion.Birthday; break;
                default: p.HotelThemes = p.PackageParameters.HotelThemes = "Spa"; break;
            }
        });

        // Act
        await talk.Say("March 2027", new PackageExtractionResult(), read: Read(question: ReaderQuestion));

        // Assert
        Assert.Equal(0, talk.Reader.Calls);
    }

    // ---- AC38: call C overlaps the party read ----

    [Fact]
    public async Task BuildStateAsync_ShouldStartCallC_WhileThePartyReadIsStillRunning()
    {
        // Arrange: not ready (no "when"), so call C runs; the party read is held on a gate.
        var gate = new TaskCompletionSource<TripPartyRead?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = new Talk(partyTimeout: LongTimeout);
        talk.Reader.Custom = (_, _) => gate.Task;

        // Act
        var turn = talk.Say("Cancun", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" });
        await Eventually.TrueAsync(() => talk.FollowUpCalls == 1, "call C started while the party read is held");
        var readStillHeld = !turn.IsCompleted;
        gate.SetResult(Read(Party.Family, null, ReaderQuestion));
        var state = await turn.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert: both ran once, and the read was still applied before the counts.
        Assert.True(readStillHeld);
        Assert.Equal(1, talk.FollowUpCalls);
        Assert.Equal(Party.Family, state.PackageState!.Party);
        Assert.Equal("Family", state.PackageState.HotelThemes);
        Assert.Equal(3, state.PackageState.FilledArguments); // origin, destination and the party theme
    }

    // ---- S7: an early call C is cleaned up when step A throws ----

    [Fact]
    public async Task BuildStateAsync_ShouldObserveAnEarlyCallC_AndCloseItsTiming_WhenStepAThrows()
    {
        // Arrange: call C starts early and is held; the party read waits on its token; the caller then
        // cancels, so step A throws. Call C fails later with a marker.
        var marker = "early-call-c-" + Guid.NewGuid().ToString("N");
        var callC = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unobserved = new List<string>();
        EventHandler<UnobservedTaskExceptionEventArgs> onUnobserved = (_, e) =>
        {
            if (e.Exception.ToString().Contains(marker))
            {
                lock (unobserved)
                {
                    unobserved.Add(marker);
                }
            }
        };

        async Task<string> HeldCallC()
        {
            await callC.Task;
            throw new InvalidOperationException(marker);
        }

        var talk = new Talk(partyTimeout: LongTimeout, followUpAsync: (_, _) => HeldCallC());
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return null;
        };
        using var caller = new CancellationTokenSource();
        TaskScheduler.UnobservedTaskException += onUnobserved;

        try
        {
            // Act
            var turn = talk.Say("Cancun", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" }, cancellationToken: caller.Token);
            await Eventually.TrueAsync(() => talk.FollowUpCalls == 1, "call C started early");
            await caller.CancelAsync();
            var failure = await Record.ExceptionAsync(() => turn.WaitAsync(TimeSpan.FromSeconds(5)));
            callC.SetResult();

            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            // Assert
            Assert.IsAssignableFrom<OperationCanceledException>(failure);
            Assert.Contains("packageFollowUp=", talk.Timings);
            lock (unobserved)
            {
                Assert.Empty(unobserved);
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= onUnobserved;
        }
    }

    // ---- AC39: a released run disposes its source even when its reader never ends ----

    [Fact]
    public async Task BuildStateAsync_ShouldCancelAndDisposeTheReadsSource_WhenTheReaderNeverEnds()
    {
        // Arrange: a reader that ignores its token and never completes; extraction fails, so the run is released.
        var never = new TaskCompletionSource<TripPartyRead?>();
        var talk = new Talk(extractionFails: true, partyTimeout: LongTimeout);
        talk.Reader.Custom = (_, _) => never.Task;

        // Act
        await Record.ExceptionAsync(() => talk.Say("Cancun in December", CancunInDecember()));
        var token = talk.Reader.Token;

        // Assert
        Assert.True(token.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => token.WaitHandle);
        Assert.False(never.Task.IsCompleted);
    }

    // ---- AC42: a wedding asked for is the guest's occasion ----

    [Fact]
    public async Task BuildStateAsync_ShouldApplyWedding_AndNotAskTheParty_WhenWeddingResortsAreAsked()
    {
        // Arrange
        var talk = new Talk();

        // Act: no destination or month yet, then both.
        var first = await talk.Say("Wedding resorts under $2,000", new PackageExtractionResult { MaximumPrice = "2000" }, read: Read(null, Occasion.Wedding, ReaderQuestion));
        var firstThemes = first.PackageState!.HotelThemes;
        var ready = await talk.Say("Jamaica in December", new PackageExtractionResult { DestinationName = "Jamaica - Montego Bay", Month = "December" }, read: Read());

        // Assert
        Assert.Equal("Wedding", firstThemes);
        Assert.Equal(Occasion.Wedding, ready.PackageState!.Occasion);
        Assert.Contains("Wedding", ready.PackageState.HotelThemes);
        Assert.True(ready.PackageState.ReadyForMcp);
        Assert.False(ready.PackageState.PartyAsked);
        Assert.False(PackageParty.WasAsked(ready.FollowupOptions));
    }

    // ---- AC43: a party chip is the package flow even when the session was lost ----

    [Theory]
    [InlineData("Skip, show me everything")]
    [InlineData("Just the two of us")]
    [InlineData("Family with kids")]
    [InlineData("Group of friends")]
    [InlineData("Honeymoon or anniversary")]
    [InlineData("  travelling SOLO ")]
    public async Task BuildStateAsync_ShouldRouteAPartyChipToPackage_WhenNothingIsStoredAndTheModelSaysResort(string chip)
    {
        // Arrange: a fresh session (as after a restart), and an intent model that reads the chip as a resort question.
        var talk = new Talk();

        // Act
        var state = await talk.Say(chip, new PackageExtractionResult(), intent: UserIntent.Resort);

        // Assert: the package flow asks for the destination; no resort answer is built.
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Null(state.ResortState);
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal("Destination", state.PackageState.MissingArguments.First());
        Assert.Equal(CountingPackageExtractService.FollowUpText, state.FollowUpQuestion);
    }

    // ---- AC44: routing near misses stay with the model ----

    [Theory]
    [InlineData("Skip it")]
    [InlineData("a group of friends and their dog")]
    public async Task BuildStateAsync_ShouldKeepTheModelsIntent_ForAReplyThatOnlyResemblesAPartyChip(string reply)
    {
        // Arrange: a fresh session, and an intent model that says Resort.
        var talk = new Talk();

        // Act
        var state = await talk.Say(reply, new PackageExtractionResult(), intent: UserIntent.Resort);

        // Assert: only the exact chip wording is this server's own; anything else is the model's call.
        Assert.Equal(UserIntent.Resort, state.Intent);
        Assert.Null(state.PackageState);
    }

    [Theory]
    [InlineData("Skip it")]
    [InlineData("a group of friends and their dog")]
    public void IsOwnChip_ShouldMatchOnlyTheSixChips(string reply)
    {
        Assert.False(PackageParty.IsOwnChip(reply));
        Assert.All(PackageParty.Options, option => Assert.True(PackageParty.IsOwnChip($" {option.ToUpperInvariant()} ")));
    }

    // ---- AC2, AC3 ----

    [Fact]
    public async Task BuildStateAsync_ShouldApplyTheFamilyTheme_WhenTheFamilyChipIsTapped()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        var callsAfterAsk = talk.Reader.Calls;

        // Act
        var state = await talk.Say(PackageParty.Family, new PackageExtractionResult());
        var callsAfterTap = talk.Reader.Calls;
        var next = await talk.Say("make it 5 nights", new PackageExtractionResult { Nights = "5" }, read: Read());

        // Assert
        Assert.Equal(callsAfterAsk, callsAfterTap);
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.Equal("Family", state.PackageState.HotelThemes);
        Assert.Equal(Party.Family, state.PackageState.Party);
        Assert.Equal("Family", state.PackageState.PartyTheme);
        Assert.Equal("Family", next.PackageState!.HotelThemes);
        Assert.Equal("Family", next.PackageState.PackageParameters.HotelThemes);
        Assert.Equal("5", next.PackageState.Nights);
    }

    // ---- AC19 ----

    [Fact]
    public async Task BuildStateAsync_ShouldOwnThePartyTheme_WhenTheChipsWordsAreExtractedAsATheme()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Act
        var tapped = await talk.Say(PackageParty.Family, new PackageExtractionResult { HotelThemes = "Family" });
        var tappedThemes = (tapped.PackageState!.HotelThemes, tapped.PackageState.PartyTheme);
        var friends = await talk.Say("actually it's a group of friends", new PackageExtractionResult(), read: Read(Party.Friends));

        // Assert
        Assert.Equal(("Family", "Family"), tappedThemes);
        Assert.Equal("Nightlife", friends.PackageState!.HotelThemes);
        Assert.Equal("Nightlife", friends.PackageState.PackageParameters.HotelThemes);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotCallTheReader_WhenAPartyChipIsTapped()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        talk.Reader.Contexts.Clear();

        // Act
        await talk.Say(PackageParty.JustTwo, new PackageExtractionResult());

        // Assert
        Assert.Empty(talk.Reader.Contexts);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldStoreAnAnniversary_WhenTheHoneymoonOrAnniversaryChipIsTapped()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Act
        var state = await talk.Say(PackageParty.HoneymoonOrAnniversary, new PackageExtractionResult());

        // Assert
        Assert.Equal(Party.Couple, state.PackageState!.Party);
        Assert.Equal(Occasion.Anniversary, state.PackageState.Occasion);
        Assert.Equal("Romance", state.PackageState.HotelThemes);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldSearchWithoutATheme_AndNeverAskAgain_WhenSkipIsTapped()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Act
        var state = await talk.Say(PackageParty.Skip, new PackageExtractionResult());
        var next = await talk.Say("make it 5 nights", new PackageExtractionResult { Nights = "5" }, read: Read());

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
        Assert.Null(state.PackageState.Party);
        Assert.True(next.PackageState!.ReadyForMcp);
        Assert.NotEqual(PackageParty.Options, next.FollowupOptions.Select(o => o.Question));
    }

    // ---- AC4, AC5, AC6 ----

    [Fact]
    public async Task BuildStateAsync_ShouldNotAskAndApplyRomance_WhenAHoneymoonIsSaid()
    {
        // Arrange
        var talk = new Talk();
        var extraction = CancunInDecember();
        extraction.HotelThemes = "honeymoon";

        // Act
        var state = await talk.Say("Honeymoon in Cancun in December", extraction, read: Read(Party.Couple, Occasion.Honeymoon, ReaderQuestion));

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.False(state.PackageState.PartyAsked);
        Assert.Equal(Occasion.Honeymoon, state.PackageState.Occasion);
        Assert.Equal(Party.Couple, state.PackageState.Party);
        Assert.Equal("Romance", state.PackageState.HotelThemes);
        Assert.Equal("Romance", state.PackageState.PackageParameters.HotelThemes);
    }

    // Spec 0015 AC15: the typed theme "honeymoon" is not a list value, so it is dropped - and the party,
    // which reads the honeymoon, owns the theme it adds.
    [Fact]
    public async Task BuildStateAsync_ShouldOwnRomance_WhenHoneymoonExtractedAsTheme()
    {
        // Arrange
        var talk = new Talk();
        var extraction = CancunInDecember();
        extraction.HotelThemes = "honeymoon";

        // Act
        var state = await talk.Say("Honeymoon in Cancun in December", extraction, read: Read(Party.Couple, Occasion.Honeymoon, ReaderQuestion));

        // Assert
        Assert.Equal(Party.Couple, state.PackageState!.Party);
        Assert.Equal(Occasion.Honeymoon, state.PackageState.Occasion);
        Assert.Equal("Romance", state.PackageState.HotelThemes);
        Assert.Equal("Romance", state.PackageState.PartyTheme);
    }

    // Spec 0015 rev 6 (AC22): the guest's Adults Only beats a family party's theme read in the same turn.
    [Fact]
    public async Task BuildStateAsync_ShouldDropFamily_WhenAdultsOnlyAskedWithFamilyParty()
    {
        // Arrange
        var talk = new Talk();
        var extraction = CancunInDecember();
        extraction.HotelThemes = "adult only";

        // Act: the reader also reads a family party, whose theme would be Family.
        var state = await talk.Say("Cancun in December, adults only, we're a family", extraction, read: Read(Party.Family, null, ReaderQuestion));

        // Assert
        Assert.Equal("Adults Only", state.PackageState!.HotelThemes);
        Assert.Null(state.PackageState.PartyTheme);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAskAndKeepTheTheme_WhenAThemeIsSaid()
    {
        // Arrange
        var talk = new Talk();
        var extraction = CancunInDecember();
        extraction.HotelThemes = "Adults Only";

        // Act
        var state = await talk.Say("adults only Cancun in December", extraction, read: Read(null, null, ReaderQuestion));

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.False(state.PackageState.PartyAsked);
        Assert.Equal("Adults Only", state.PackageState.HotelThemes);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAskAgain_WhenAnOtherwiseReadyTurnFollowsTheQuestion()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Act
        var state = await talk.Say("make it 5 nights", new PackageExtractionResult { Nights = "5" }, read: Read());

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.Equal("5", state.PackageState.Nights);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
        Assert.NotEqual(PackageParty.Options, state.FollowupOptions.Select(o => o.Question));
    }

    // ---- AC7, AC15 ----

    [Fact]
    public async Task BuildStateAsync_ShouldReplaceThePartyTheme_WhenThePartyChanges()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        await talk.Say(PackageParty.Family, new PackageExtractionResult());

        // Act
        var state = await talk.Say("actually it's a group of friends", new PackageExtractionResult(), read: Read(Party.Friends));

        // Assert
        Assert.Equal("Nightlife", state.PackageState!.HotelThemes);
        Assert.Equal("Nightlife", state.PackageState.PartyTheme);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldKeepTheGuestsOwnTheme_WhenThePartyChanges()
    {
        // Arrange
        var talk = new Talk();
        talk.Seed(options: [], tweak: p =>
        {
            p.Party = Party.Family;
            p.PartyTheme = "Family";
            p.HotelThemes = p.PackageParameters.HotelThemes = "Family, Spa";
        });

        // Act
        var state = await talk.Say("actually it's a group of friends", new PackageExtractionResult(), read: Read(Party.Friends));

        // Assert
        Assert.Equal("Spa, Nightlife", state.PackageState!.HotelThemes);
        Assert.Equal("Spa, Nightlife", state.PackageState.PackageParameters.HotelThemes);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAddThePartyThemeAfterAFacet_WithoutOwningAFacetsTheme()
    {
        // Arrange
        var talk = new Talk();
        talk.Seed(options: ["Romance", "Golf"]);

        // Act
        var facet = await talk.Say("Romance", new PackageExtractionResult());
        var facetThemes = facet.PackageState!.HotelThemes;
        var couple = await talk.Say("my wife and I", new PackageExtractionResult(), read: Read(Party.Couple));
        var snapshot = (couple.PackageState!.HotelThemes, couple.PackageState.PartyTheme);
        var family = await talk.Say("actually with the kids", new PackageExtractionResult(), read: Read(Party.Family));

        // Assert
        Assert.Equal("Romance", facetThemes);
        Assert.Equal(("Romance", (string?)null), snapshot);
        Assert.Equal("Romance, Family", family.PackageState!.HotelThemes);
        Assert.Equal("Family", family.PackageState.PartyTheme);
    }

    // ---- AC8 ----

    [Fact]
    public async Task BuildStateAsync_ShouldAskForTheDates_NotTheParty_WhenThereIsNoWhen()
    {
        // Arrange
        var talk = new Talk(followUp: _ => FollowUpQuestionParser.Write("When would you like to travel?", ["December 2026"], FollowUpFields.TravelDate));

        // Act
        var state = await talk.Say("Cancun", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" }, read: Read(question: ReaderQuestion));

        // Assert
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.False(state.PackageState.PartyAsked);
        Assert.Contains("TravelDate", state.PackageState.MissingArguments);
        Assert.NotEqual(ReaderQuestion, state.FollowUpQuestion);
        Assert.False(PackageParty.WasAsked(state.FollowupOptions));
    }

    // ---- AC9 ----

    [Fact]
    public async Task BuildStateAsync_ShouldLeaveNoThemes_WhenSearchingWithoutFiltersAfterAPartyTheme()
    {
        // Arrange
        var talk = new Talk();
        talk.Seed(options: [], tweak: p =>
        {
            p.Party = Party.Family;
            p.PartyTheme = "Family";
            p.HotelThemes = p.PackageParameters.HotelThemes = "Family";
        });
        talk.Memory.FollowupOptions = PackageNoResults.Build(talk.Memory.PackageState).Options;

        // Act
        var state = await talk.Say(PackageNoResults.SearchWithoutFilters, new PackageExtractionResult());
        var next = await talk.Say("make it 5 nights", new PackageExtractionResult { Nights = "5" }, read: Read());

        // Assert
        Assert.Null(state.PackageState!.HotelThemes);
        Assert.Null(state.PackageState.PartyTheme);
        Assert.Null(next.PackageState!.HotelThemes);
        Assert.Null(next.PackageState.PartyTheme);
    }

    // ---- AC11, AC11b, AC11c, AC12 ----

    [Fact]
    public async Task BuildStateAsync_ShouldContinueThePackageFlow_WhenAGeneralReplyNamesTheParty()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Act
        var state = await talk.Say("me and my wife", new PackageExtractionResult(), intent: UserIntent.General, read: Read(Party.Couple));

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(Party.Couple, state.PackageState!.Party);
        Assert.Equal("Romance", state.PackageState.HotelThemes);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldSearchWithoutAParty_WhenAGeneralReplyFollowsTheQuestion()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));

        // Act
        var state = await talk.Say("is it hot there in December?", new PackageExtractionResult(), intent: UserIntent.General, read: Read());

        // Assert: spec 0010 supersedes spec 0007 AC11b. A question asked while the party question is pending
        // is a side question: it is answered (General), the party chips stay stored, and nothing is searched.
        Assert.Equal(UserIntent.General, state.Intent);
        Assert.Equal(PackageParty.Options, state.FollowupOptions.Select(o => o.Question));
        Assert.Null(state.PackageState!.Party);
        Assert.False(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldStayGeneral_WhenAGeneralReplyFollowsAResortTurn()
    {
        // Arrange
        var talk = new Talk();
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        await talk.Say("tell me about the Riu", new PackageExtractionResult(), intent: UserIntent.Resort);

        // Act
        var state = await talk.Say("thanks", new PackageExtractionResult(), intent: UserIntent.General);

        // Assert
        Assert.True(PackageParty.WasAsked(state.FollowupOptions));
        Assert.Equal(UserIntent.General, state.Intent);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAsk_WhenAPackageSearchHasAlreadyHappened()
    {
        // Arrange
        var talk = new Talk();
        talk.Seed(options: [], tweak: p => p.PartyAsked = false);

        // Act
        var state = await talk.Say("make it 5 nights", new PackageExtractionResult { Nights = "5" }, read: Read());

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.False(state.PackageState.PartyAsked);
        Assert.NotEqual(PackageParty.Options, state.FollowupOptions.Select(o => o.Question));
    }

    // ---- AC16 ----

    [Fact]
    public async Task BuildStateAsync_ShouldNotReadTheParty_WhenAThemeControlIsAnswered()
    {
        // Arrange
        var talk = new Talk(ask: false);
        var picked = new ChatRequestInputs(null, null, "TH", PickedItems: ["Family"]);

        // Act
        var state = await talk.Say("Family", CancunInDecember(), picked: picked, read: Read(Party.Family));

        // Assert
        Assert.Equal(0, talk.Reader.Calls);
        Assert.Null(state.PackageState!.Party);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotReadTheParty_ForAPowerReviewTurn()
    {
        // Arrange
        var talk = new Talk(ask: false);

        // Act
        await talk.Say("what do guests say", CancunInDecember(), intent: UserIntent.PowerReview, read: Read(Party.Family));

        // Assert
        Assert.Equal(0, talk.Reader.Calls);
    }

    // ---- AC17, AC17b ----

    [Fact]
    public async Task BuildStateAsync_ShouldStartTheReader_BeforeExtractionFinishes()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = new Talk(extractGate: gate.Task);

        // Act
        var turn = talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        await talk.Reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var extractionStillWaiting = !turn.IsCompleted;
        gate.SetResult();
        var state = await turn.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(extractionStillWaiting);
        Assert.Equal(ReaderQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldCancelAndObserveTheReader_WhenExtractionThrows()
    {
        // Arrange
        // A long reader timeout: only the turn's own release can cancel the read in this test.
        var talk = new Talk(extractionFails: true, partyTimeout: LongTimeout);
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return null;
        };

        // Act
        var failure = await Record.ExceptionAsync(() => talk.Say("Cancun in December", CancunInDecember()));
        var cancelledOnReturn = talk.Reader.Token.IsCancellationRequested;
        var readerEnded = await Record.ExceptionAsync(() => talk.Reader.LastTask!.WaitAsync(TimeSpan.FromSeconds(5)));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(cancelledOnReturn);
        Assert.IsAssignableFrom<OperationCanceledException>(readerEnded);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldSurfaceCancellation_NotANullRead_WhenTheCallerCancels()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = new Talk(extractGate: gate.Task);
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return null;
        };
        using var caller = new CancellationTokenSource();

        // Act
        var turn = talk.Say("Cancun in December", CancunInDecember(), cancellationToken: caller.Token);
        await talk.Reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await caller.CancelAsync();
        gate.SetResult();
        var failure = await Record.ExceptionAsync(() => turn.WaitAsync(TimeSpan.FromSeconds(5)));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
    }

    // ---- AC17c, AC17d ----

    [Fact]
    public async Task BuildStateAsync_ShouldStartTheReaderBeforeIntent_AndAdoptThatRun_WhenSpeculating()
    {
        // Arrange
        var intentGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = new Talk(speculate: true, intentGate: intentGate.Task);

        // Act
        var turn = talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        await talk.Reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var intentStillWaiting = !turn.IsCompleted;
        intentGate.SetResult();
        var state = await turn.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(intentStillWaiting);
        Assert.Equal(1, talk.Reader.Calls);
        Assert.Equal(ReaderQuestion, state.FollowUpQuestion);
        Assert.True(state.PackageState!.PartyAsked);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldAdoptAPrestartedPartyChipAnswer_WithoutCallingTheReader()
    {
        // Arrange
        var talk = new Talk(speculate: true);
        await talk.Say("Cancun in December", CancunInDecember(), read: Read(question: ReaderQuestion));
        var callsAfterAsk = talk.Reader.Calls;

        // Act
        var state = await talk.Say(PackageParty.Family, new PackageExtractionResult());

        // Assert
        Assert.Equal(callsAfterAsk, talk.Reader.Calls);
        Assert.Equal(Party.Family, state.PackageState!.Party);
        Assert.Equal("Family", state.PackageState.HotelThemes);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldCancelAndObserveThePrestartedRead_WhenTheTurnIsNotAPackageTurn()
    {
        // Arrange
        var talk = new Talk(speculate: true, partyTimeout: LongTimeout);
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Read(Party.Family);
        };

        // Act
        var state = await talk.Say("tell me about the Riu in Cancun in December", CancunInDecember(), intent: UserIntent.Resort);
        var cancelledOnReturn = talk.Reader.Token.IsCancellationRequested;
        var readerEnded = await Record.ExceptionAsync(() => talk.Reader.LastTask!.WaitAsync(TimeSpan.FromSeconds(5)));

        // Assert
        Assert.Equal(1, talk.Reader.Calls);
        Assert.True(cancelledOnReturn);
        Assert.IsAssignableFrom<OperationCanceledException>(readerEnded);
        Assert.Equal(UserIntent.Resort, state.Intent);
        Assert.Null(state.PackageState?.Party);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotUseThePrestartedRead_ForAPowerReviewTurn()
    {
        // Arrange
        var talk = new Talk(speculate: true, partyTimeout: LongTimeout);
        talk.Reader.Custom = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Read(Party.Family);
        };

        // Act
        var state = await talk.Say("what do guests say about Cancun in December", CancunInDecember(), intent: UserIntent.PowerReview);
        var cancelledOnReturn = talk.Reader.Token.IsCancellationRequested;
        var readerEnded = await Record.ExceptionAsync(() => talk.Reader.LastTask!.WaitAsync(TimeSpan.FromSeconds(5)));

        // Assert
        Assert.True(cancelledOnReturn);
        Assert.IsAssignableFrom<OperationCanceledException>(readerEnded);
        Assert.Null(state.PackageState!.Party);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotApplyAFinishedPrestartedRead_ForAPowerReviewTurn()
    {
        // Arrange: the prestarted read has already found a family; a PowerReview turn must not use it.
        var talk = new Talk(speculate: true);

        // Act
        var state = await talk.Say("what do guests say about Cancun in December", CancunInDecember(), intent: UserIntent.PowerReview, read: Read(Party.Family));

        // Assert
        Assert.Equal(1, talk.Reader.Calls);
        Assert.Null(state.PackageState!.Party);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
    }

    // ---- harness ----

    private sealed class Talk
    {
        private readonly StateManagerFactory _factory;
        private readonly Func<PackageExtractionResult> _extraction;
        private PackageExtractionResult _next = new();
        private UserIntent _intent = UserIntent.Package;
        private bool _extractionFails;

        public Talk(
            bool ask = true,
            bool speculate = false,
            Task? intentGate = null,
            Func<PackageExtractionResult, string>? followUp = null,
            Task? extractGate = null,
            bool extractionFails = false,
            TimeSpan? partyTimeout = null,
            Func<PackageExtractionResult, CancellationToken, Task<string>>? followUpAsync = null)
        {
            _extractionFails = extractionFails;
            _extraction = () => _extractionFails ? throw new InvalidOperationException("extraction failed") : _next;

            Reader = new FakeTripPartyReader();
            _factory = new StateManagerFactory(
                new GatedIntentService(() => _intent, intentGate),
                new CountingPackageExtractService(_extraction, followUp) { ExtractGate = extractGate, FollowUpAsync = followUpAsync },
                StateManagerFactory.Latency(speculate: speculate),
                partyReader: Reader,
                askParty: ask,
                partyTimeout: partyTimeout);
        }

        public FakeTripPartyReader Reader { get; }

        public StateManagerFactory Factory => _factory;

        public int FollowUpCalls => _factory.PackageExtract.FollowUpCalls;

        public string Timings => _factory.Timings.Format();

        public ConversationState Memory => _factory.Memory.Get(SessionId)!;

        public async Task<ConversationState> Say(
            string prompt,
            PackageExtractionResult extraction,
            UserIntent intent = UserIntent.Package,
            TripPartyRead? read = null,
            ChatRequestInputs? picked = null,
            CancellationToken cancellationToken = default)
        {
            _next = extraction;
            _intent = intent;

            Reader.Fixed = read;

            var build = await _factory.StateManager.BuildStateAsync(
                SessionId, prompt, StateManagerFactory.Origin, picked, new NullChatEventSink(), cancellationToken);

            return build.State;
        }

        /// <summary>A conversation that has already searched Cancun in December and asked about the party.</summary>
        public void Seed(string[] options, Action<PackageConversationState>? tweak = null)
        {
            var package = new PackageConversationState
            {
                SessionId = SessionId,
                OriginCode = StateManagerFactory.Origin,
                Destination = "Cancun",
                DestinationCode = "CUN",
                Month = "December",
                ReadyForMcp = true,
                PartyAsked = true,
                PackageSearched = true,
                PackageParameters = new PackageExtractionResult
                {
                    OriginCode = StateManagerFactory.Origin,
                    DestinationCode = "CUN",
                    DestinationName = "Cancun",
                    Month = "December"
                }
            };

            tweak?.Invoke(package);

            _factory.Memory.Save(SessionId, new ConversationState
            {
                SessionId = SessionId,
                Intent = UserIntent.Package,
                PackageState = package,
                FollowupOptions = options.Select(option => new FollowupOptions { Question = option }).ToList()
            });
        }
    }
}

/// <summary>Party reader fake: records what it was asked, returns a set read or runs a custom handler.</summary>
public sealed class FakeTripPartyReader : ITripPartyReader
{
    private int _calls;

    /// <summary>When set, answers instead of <see cref="Fixed"/> (to wait, observe the token or fail).</summary>
    public Func<TripPartyContext, CancellationToken, Task<TripPartyRead?>>? Custom { get; set; }

    public TripPartyRead? Fixed { get; set; }

    public List<TripPartyContext> Contexts { get; } = new();

    public int Calls => Volatile.Read(ref _calls);

    public CancellationToken Token { get; private set; }

    /// <summary>The token of every call, in order.</summary>
    public List<CancellationToken> Tokens { get; } = new();

    public Task<TripPartyRead?>? LastTask { get; private set; }

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Returns(TripPartyRead? read) => Fixed = read;

    public Task<TripPartyRead?> ReadAsync(TripPartyContext context, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);

        lock (Contexts)
        {
            Contexts.Add(context);
        }

        Token = cancellationToken;
        lock (Tokens)
        {
            Tokens.Add(cancellationToken);
        }
        Started.TrySetResult();
        LastTask = Custom is null ? Task.FromResult(Fixed) : Custom(context, cancellationToken);

        return LastTask;
    }
}
