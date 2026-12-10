using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The date/nights follow-up loop: picking exact dates asked "How long would you like to stay?"
/// again, a nights answer contradicted the picked dates, and a reply to an offered option fell out of
/// the package flow and re-showed a stale follow-up.
/// </summary>
public sealed class PackageDateLoopTests
{
    private const string SessionId = StateManagerFactory.SessionId;
    private const string NightsFollowUp =
        """{"question":"How long would you like to stay?","options":["Are you looking for a 3-night stay?","Are you looking for a 4-night stay?"],"field":"nights"}""";

    [Fact]
    public async Task PickedDates_ShouldDeriveNights_AndNotAskHowLong()
    {
        // Arrange: destination known, then the calendar answer.
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" }
                : new PackageExtractionResult { DepartureDate = "2026-11-09", ReturnDate = "2026-11-13" }),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Cancun");
        var state = await Build(factory, "Selected Dates from 2026-11-09 to 2026-11-13");

        // Assert
        Assert.Equal("4", state.PackageState!.Nights);
        Assert.Equal("4", state.PackageState.PackageParameters.Nights);
        Assert.Equal(string.Empty, state.FollowUpQuestion);
        Assert.Null(state.FollowUpComponent);
    }

    [Fact]
    public async Task NightsAfterDates_ShouldMoveReturnDate_SoTheSearchIsConsistent()
    {
        // Arrange: 3-night dates picked, then "4 nights" chosen.
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationCode = "CUN", DepartureDate = "2026-11-04", ReturnDate = "2026-11-07" }
                : new PackageExtractionResult { Nights = "4" }),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Selected Dates from 2026-11-04 to 2026-11-07");
        var state = await Build(factory, "4 Nights");

        // Assert
        Assert.Equal("2026-11-04", state.PackageState!.DepartureDate);
        Assert.Equal("2026-11-08", state.PackageState.ReturnDate);
        Assert.Equal("4", state.PackageState.Nights);
        Assert.Equal("2026-11-08", state.PackageState.PackageParameters.ReturnDate);
    }

    [Fact]
    public async Task OfferedOptionReply_ShouldStayInPackage_EvenWhenIntentModelSaysGreeting()
    {
        // Arrange: turn 1 offers nights options; the intent model misreads the option as a greeting.
        var intents = new Queue<UserIntent>([UserIntent.Package, UserIntent.Greeting]);
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(
                () => turn++ == 0 ? new PackageExtractionResult { DestinationCode = "CUN" } : new PackageExtractionResult { Nights = "4" },
                _ => NightsFollowUp),
            StateManagerFactory.Latency());

        // Act
        var first = await Build(factory, "Cancun");
        Assert.Contains(first.FollowupOptions, o => o.Question == "Are you looking for a 4-night stay?");
        var state = await Build(factory, "Are you looking for a 4-night stay?");

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal("4", state.PackageState!.Nights);
        Assert.NotEqual("Tell me a little about the kind of beach vacation you're in the mood for.", state.FollowUpQuestion);
    }

    [Fact]
    public async Task CalendarReply_ShouldStayInPackage_WhenTheTravelDatePickerWasShown()
    {
        // Arrange: turn 1 shows the calendar; the intent model calls the picked dates General.
        var intents = new Queue<UserIntent>([UserIntent.Package, UserIntent.General]);
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(
                () => turn++ == 0
                    ? new PackageExtractionResult { HotelThemes = "adults-only" }
                    : new PackageExtractionResult { DepartureDate = "2026-11-04", ReturnDate = "2026-11-07" },
                _ => """{"question":"When would you like to travel?","options":[],"field":"travelDate"}"""),
            StateManagerFactory.Latency());

        // Act
        var first = await Build(factory, "An adults-only");
        Assert.Equal(FollowUpComponentCodes.TravelDates, first.FollowUpComponent?.SuggestionCd);
        var state = await Build(factory, "Selected Dates from 2026-11-04 to 2026-11-07");

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal("2026-11-04", state.PackageState!.DepartureDate);
        Assert.Equal("3", state.PackageState.Nights);
    }

    // ---------------------------------------------------------------- negative cases: intent

    [Fact]
    public async Task FreeTextAfterPackageOptions_ShouldKeepTheModelsIntent()
    {
        // Arrange: options were offered, but the user typed something else.
        var intents = new Queue<UserIntent>([UserIntent.Package, UserIntent.Resort]);
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN" }, _ => NightsFollowUp),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Cancun");
        var state = await Build(factory, "tell me about the resort spa");

        // Assert
        Assert.Equal(UserIntent.Resort, state.Intent);
    }

    [Fact]
    public async Task GreetingOptionReply_ShouldNotBeForcedIntoPackage()
    {
        // Arrange: the options on screen are the Greeting's, not a package follow-up's.
        var intents = new Queue<UserIntent>([UserIntent.Greeting, UserIntent.General]);
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => new PackageExtractionResult()),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Hi");
        var state = await Build(factory, "A relaxing escape");

        // Assert
        Assert.Equal(UserIntent.General, state.Intent);
    }

    [Theory]
    [InlineData("Selected Dates from 2026-11-04 to 2026-11-07", "nights")]   // dates typed, but no calendar was shown
    [InlineData("show me something in Aruba instead", "travelDate")]         // calendar shown, reply carries no date
    [InlineData("   ", "travelDate")]                                        // blank reply
    public async Task ReplyThatDoesNotAnswerTheFollowUp_ShouldKeepTheModelsIntent(string reply, string askedField)
    {
        // Arrange: destination and month are set, so the package state is ready and the old rule does not keep Package.
        var intents = new Queue<UserIntent>([UserIntent.Package, UserIntent.General]);
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(
                () => new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun", Month = "November" },
                _ => $$"""{"question":"Next?","options":["Are you looking for a 4-night stay?"],"field":"{{askedField}}"}"""),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Cancun");
        var state = await Build(factory, reply);

        // Assert
        Assert.Equal(UserIntent.General, state.Intent);
    }

    [Fact]
    public async Task OptionReply_ShouldMatchIgnoringCaseAndSurroundingSpace()
    {
        // Arrange
        var intents = new Queue<UserIntent>([UserIntent.Package, UserIntent.General]);
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" }, _ => NightsFollowUp),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Cancun");
        var state = await Build(factory, "  are you looking for a 4-NIGHT stay?  ");

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
    }

    // ---------------------------------------------------------------- negative cases: dates/nights

    [Theory]
    // before: departure, return, nights | this turn: departure, return, nights | expected: departure, return, nights | ask for dates
    [InlineData(null, null, null, "2026-11-13", "2026-11-09", null, null, null, null, true)] // return before departure: both dropped, asked
    [InlineData(null, null, null, "2026-11-09", "2026-11-09", null, null, null, null, true)] // same day: both dropped, asked
    [InlineData(null, null, null, "next friday", "the 13th", null, null, null, null, true)] // unreadable dates: dropped, asked
    [InlineData(null, null, null, "2026-01-01", "2026-03-01", null, null, null, null, true)] // range longer than 30 nights: dropped, asked
    [InlineData(null, null, null, "2026-12-28", "2027-01-02", null, "2026-12-28", "2027-01-02", "5", false)] // across the year end
    [InlineData(null, null, null, "2028-02-27", "2028-03-01", null, "2028-02-27", "2028-03-01", "3", false)] // leap year
    [InlineData(null, null, null, "2026-11-04", "2026-11-07", "5", "2026-11-04", "2026-11-07", "3", false)] // range and nights in one message: the range wins
    [InlineData("2026-11-04", "2026-11-07", "3", null, null, "0", "2026-11-04", "2026-11-07", "3", false)] // zero nights ignored: the dates still say 3
    [InlineData("2026-11-04", "2026-11-07", "3", null, null, "-3", "2026-11-04", "2026-11-07", "3", false)] // negative nights ignored
    [InlineData("2026-11-04", "2026-11-07", "3", null, null, "seven", "2026-11-04", "2026-11-07", "3", false)] // words ignored
    [InlineData("2026-11-04", "2026-11-07", "3", null, null, "400", "2026-11-04", "2026-11-07", "3", false)] // implausible length ignored
    [InlineData("2026-11-04", "2026-11-07", "3", null, null, "4 Nights", "2026-11-04", "2026-11-08", "4 Nights", false)] // "4 Nights" read as 4: return moves
    [InlineData(null, null, null, null, null, "4", null, null, "4", false)] // nights with no departure: no dates invented
    [InlineData("2026-11-04", "2026-11-07", "3", "2026-12-01", null, null, "2026-12-01", "2026-12-04", "3", false)] // new departure keeps the length
    [InlineData("2026-11-04", null, null, null, null, null, "2026-11-04", null, null, false)] // departure only: nothing to derive yet
    [InlineData(null, "2026-11-07", null, "2026-11-10", null, null, "2026-11-10", null, null, true)] // new departure after the old return: stale return dropped, asked
    [InlineData(null, "2026-11-07", null, "2026-08-01", null, null, "2026-08-01", null, null, true)] // new departure > 30 nights before the old return: dropped, asked
    [InlineData(null, "2026-11-13", null, "2026-11-09", null, null, "2026-11-09", "2026-11-13", "4", false)] // new departure fits the old return: nights derived
    [InlineData("2026-11-10", null, null, null, "2026-11-05", null, null, "2026-11-05", null, true)] // new return before the old departure: stale departure dropped, asked
    [InlineData("2026-11-04", "2026-11-07", "3", null, "2026-11-04", null, null, "2026-11-04", "3", true)] // new return on the departure day: stale departure dropped, asked
    [InlineData("2026-11-04", "2026-11-07", "3", null, "2026-11-10", null, "2026-11-04", "2026-11-10", "6", false)] // new return fits: nights follow it
    [InlineData("2026-11-04", "2026-11-07", "3", "next week", null, null, null, "2026-11-07", "3", true)] // unreadable new departure: dropped, asked
    public void Reconcile_ShouldKeepUsableDates_AndAskForTheRest(
        string? oldDeparture, string? oldReturn, string? oldNights,
        string? departure, string? returnDate, string? nights,
        string? expectedDeparture, string? expectedReturn, string? expectedNights, bool expectedAsk)
    {
        // Arrange
        var current = new PackageExtractionResult { DepartureDate = departure, ReturnDate = returnDate, Nights = nights };
        var merged = new PackageExtractionResult
        {
            DepartureDate = departure ?? oldDeparture,
            ReturnDate = returnDate ?? oldReturn,
            Nights = nights ?? oldNights
        };

        // Act
        var ask = PackageTripDates.Reconcile(merged, current);

        // Assert
        Assert.Equal(expectedDeparture, merged.DepartureDate);
        Assert.Equal(expectedReturn, merged.ReturnDate);
        Assert.Equal(expectedNights, merged.Nights);
        Assert.Equal(expectedAsk, ask);
    }

    // ---------------------------------------------------------------- calendar dates on the request

    [Theory]
    // picked departure, picked return | model read: departure, return, nights | expected: departure, return, nights | rejected
    [InlineData("2026-11-09", "2026-11-13", "2026-12-04", "2026-12-11", "7", "2026-11-09", "2026-11-13", null, false)] // picked range beats the model's reading
    [InlineData("2026-11-09", null, null, null, null, "2026-11-09", null, null, false)]                                 // one picked end only
    [InlineData(null, "2026-11-13", "2026-11-09", null, null, "2026-11-09", "2026-11-13", null, false)]                // picked return, model's departure kept
    [InlineData("2026-11-13", "2026-11-09", "2026-11-04", "2026-11-07", null, "2026-11-04", "2026-11-07", null, true)] // picked return before departure: ignored, ask
    [InlineData("2026-11-09", "2026-11-09", null, null, null, null, null, null, true)]                                 // picked same day: ignored, ask
    [InlineData("2026-11-01", "2026-12-15", null, null, null, null, null, null, true)]                                 // picked range over 30 nights: ignored, ask
    public void ApplyPicked_ShouldPreferTheCalendar_AndRejectImpossibleRanges(
        string? pickedDeparture, string? pickedReturn,
        string? departure, string? returnDate, string? nights,
        string? expectedDeparture, string? expectedReturn, string? expectedNights, bool expectedRejected)
    {
        // Arrange
        var current = new PackageExtractionResult { DepartureDate = departure, ReturnDate = returnDate, Nights = nights };

        // Act
        var rejected = PackageTripDates.ApplyPicked(current, new ChatRequestInputs(pickedDeparture, pickedReturn));

        // Assert
        Assert.Equal(expectedRejected, rejected);
        Assert.Equal(expectedDeparture, current.DepartureDate);
        Assert.Equal(expectedReturn, current.ReturnDate);
        Assert.Equal(expectedNights, current.Nights);
    }

    [Fact]
    public void ApplyPicked_ShouldDoNothing_WithoutPickedDates()
    {
        var current = new PackageExtractionResult { DepartureDate = "2026-11-04" };

        Assert.False(PackageTripDates.ApplyPicked(current, null));
        Assert.Equal("2026-11-04", current.DepartureDate);
        Assert.Throws<ArgumentNullException>(() => PackageTripDates.ApplyPicked(null!, null));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("  ", "", false)]
    [InlineData("2026-11-09", null, true)]
    [InlineData(null, "2026-11-13", true)]
    public void ChatRequestInputs_ShouldBeNull_WhenTheRequestCarriesNoDates(string? departure, string? returnDate, bool expectedPresent)
    {
        var picked = ChatRequestInputs.From(new ALG.AI.Agentic.Core.DTOs.Chat.ChatRequest { DepartureDate = departure, ReturnDate = returnDate });

        Assert.Equal(expectedPresent, picked is not null);
        Assert.Null(ChatRequestInputs.From(null));
    }

    [Fact]
    public async Task CalendarPick_ShouldSetTheDates_EvenWhenTheModelMisreadsTheText()
    {
        // Arrange: calendar shown; the model reads the wrong dates and calls the turn General.
        var intents = new Queue<UserIntent>([UserIntent.Package, UserIntent.General]);
        var extractions = new Queue<PackageExtractionResult>(
        [
            new() { DestinationCode = "CUN", DestinationName = "Cancun" },
            new() { DepartureDate = "2026-12-04", ReturnDate = "2026-12-11" }
        ]);
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => extractions.Dequeue(), _ => """{"question":"When?","options":[],"field":"travelDate"}"""),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "Cancun");
        var state = (await factory.StateManager.BuildStateAsync(
            SessionId, "Selected Dates", StateManagerFactory.Origin, new ChatRequestInputs("2026-11-09", "2026-11-13"), new NullChatEventSink())).State;

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal("2026-11-09", state.PackageState!.DepartureDate);
        Assert.Equal("2026-11-13", state.PackageState.ReturnDate);
        Assert.Equal("4", state.PackageState.Nights);
        Assert.Equal(string.Empty, state.FollowUpQuestion);
    }

    [Theory]
    [InlineData("2026-11-13", "2026-11-09")] // impossible pick from the calendar
    [InlineData(null, null)]                  // no pick, and the model read an impossible range
    public async Task UnusableDates_ShouldAskForThemWithTheCalendar_EvenWhenEnoughElseIsFilled(string? pickedDeparture, string? pickedReturn)
    {
        // Arrange: destination, theme and nights already filled, so no follow-up would normally show.
        var extractions = new Queue<PackageExtractionResult>(
        [
            new() { DestinationCode = "CUN", DestinationName = "Cancun", HotelThemes = "adults-only", Nights = "4" },
            new() { DepartureDate = "2026-11-13", ReturnDate = "2026-11-09" }
        ]);
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => extractions.Dequeue()),
            StateManagerFactory.Latency());
        var picked = pickedDeparture is null ? null : new ChatRequestInputs(pickedDeparture, pickedReturn);

        // Act
        await Build(factory, "Cancun, adults-only, 4 nights");
        var state = (await factory.StateManager.BuildStateAsync(
            SessionId, "Selected Dates", StateManagerFactory.Origin, picked, new NullChatEventSink())).State;

        // Assert: nothing impossible kept, and the calendar is asked for.
        Assert.Null(state.PackageState!.DepartureDate);
        Assert.Null(state.PackageState.ReturnDate);
        Assert.Equal(ConversationStateManager.TravelDatesQuestion, state.FollowUpQuestion);
        Assert.Equal(3, state.FollowupOptions.Count); // month quick-picks, so the front end mounts the block
        Assert.Equal(FollowUpComponentCodes.TravelDates, state.FollowUpComponent?.SuggestionCd);
        Assert.Contains("\"field\":\"travelDate\"", state.PackageState.FollowUpQuestion);
    }

    // ---------------------------------------------------------------- readiness: no search without a "when"

    [Theory]
    // destination, month, departure, return, nights | ready | missing
    [InlineData("CUN", null, null, null, null, false, "TravelDate")]                 // destination alone: ask when
    [InlineData("CUN", null, null, null, "5", false, "TravelDate")]                  // nights is not a "when"
    [InlineData("CUN", "December", null, null, null, true, "")]                      // a month is enough to browse
    [InlineData("CUN", null, "2026-11-09", null, null, true, "")]                    // a departure is enough; nights optional
    [InlineData("CUN", null, "2026-11-09", "2026-11-13", null, true, "")]            // full range
    [InlineData("CUN", "November", "2026-11-13", "2026-11-09", null, false, "TravelDate")] // impossible dates beat a month: ask
    [InlineData(null, null, null, null, null, false, "Destination,TravelDate")]      // nothing: destination first, then when
    public async Task Readiness_ShouldNeedADestinationAndAWhen(
        string? destination, string? month, string? departure, string? returnDate, string? nights, bool expectedReady, string expectedMissing)
    {
        // Arrange
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult
            {
                DestinationCode = destination, Month = month, DepartureDate = departure, ReturnDate = returnDate, Nights = nights
            }),
            StateManagerFactory.Latency());

        // Act
        var state = (await Build(factory, "trip")).PackageState!;

        // Assert
        Assert.Equal(expectedReady, state.ReadyForMcp);
        Assert.Equal(expectedMissing, string.Join(",", state.MissingArguments));
    }

    [Theory]
    [InlineData("2026-10-14", "October 2026|November 2026|December 2026")]   // 17 days of October left
    [InlineData("2026-10-24", "October 2026|November 2026|December 2026")]   // exactly a week left
    [InlineData("2026-10-25", "November 2026|December 2026|January 2027")]   // under a week: start next month
    [InlineData("2026-12-31", "January 2027|February 2027|March 2027")]     // across the year end
    [InlineData("2027-01-01", "January 2027|February 2027|March 2027")]
    [InlineData("2027-02-22", "March 2027|April 2027|May 2027")]           // 28-day February: 6 days left
    [InlineData("2028-02-22", "February 2028|March 2028|April 2028")]      // leap February: 7 days left
    public void MonthQuickPicks_ShouldNeverOfferAPastMonth(string today, string expected)
    {
        var picks = MCPClient.API.StateManagement.Chat.PackageVocabulary.MonthQuickPicks(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, string.Join("|", picks));
    }

    [Theory]
    // call C output | destination known | months replaced
    [InlineData("""{"question":"When are you planning to travel?","options":["Travel in September","Travel in October"],"field":"travelDate"}""", true, true)]
    [InlineData("""{"question":"When are you planning to travel?","options":["Travel in September"],"field":"travelDate"}""", false, true)] // its own field wins
    [InlineData("When are you planning to travel? Options: Travel in September, Travel in October", true, true)] // no field: destination known, no "when"
    [InlineData("When are you planning to travel? Options: Travel in September", false, false)]                  // no field, no destination: not a date question
    [InlineData("Which vibe suits you? Options: Adults Only, Family", true, false)]                              // no field, no months: left alone
    [InlineData("""{"question":"Any must-have amenities?","options":["Spa"],"field":"other"}""", true, false)]          // not a date question: options kept
    [InlineData("""{"question":"Where would you like to escape to?","options":["Escape to Cancun"],"field":"destination"}""", false, false)]
    public async Task TravelDateQuestion_ShouldOfferBookableMonths_NotTheModelsOwn(string callC, bool destinationKnown, bool replaced)
    {
        // Arrange
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(
                () => new PackageExtractionResult { DestinationCode = destinationKnown ? "PUJ" : null, Nights = "7" },
                _ => callC),
            StateManagerFactory.Latency());
        var months = MCPClient.API.StateManagement.Chat.PackageVocabulary.MonthQuickPicks(ALG.AI.Agentic.Tests.Latency.FixedClock.Today);

        // Act
        var state = await Build(factory, "7 nights in Punta Cana");

        // Origin, destination and nights fill three, so the question travels on the package state
        // (the orchestrator's not-ready early return reads it there).
        var (question, parsed) = MCPClient.API.Services.FollowUp.FollowUpQuestionParser.Parse(state.PackageState!.FollowUpQuestion);
        var options = parsed.Select(o => o.Question).ToList();

        // Assert
        if (replaced)
        {
            Assert.Equal(months, options);
            Assert.Equal("When are you planning to travel?", question);
            Assert.Equal(
                FollowUpFields.TravelDate,
                MCPClient.API.Services.FollowUp.FollowUpQuestionParser.ParseField(state.PackageState.FollowUpQuestion));
        }
        else
        {
            Assert.DoesNotContain(options, o => months.Contains(o));
        }

        Assert.DoesNotContain(options, o => o.Contains("September", StringComparison.Ordinal) && replaced);
    }

    [Theory]
    // today | departure, return from the model | expected departure, return | ask for dates
    [InlineData("2026-10-14", "2025-11-09", "2025-11-13", "2026-11-09", "2026-11-13", false)] // "Nov 9" read as last year: rolled forward
    [InlineData("2026-10-14", "2026-11-09", "2026-11-13", "2026-11-09", "2026-11-13", false)] // already future: untouched
    [InlineData("2026-10-14", "2026-10-15", null, "2026-10-15", null, false)]                 // tomorrow is bookable
    [InlineData("2026-10-14", "2026-10-14", null, null, null, true)]                          // today is not
    [InlineData("2026-10-14", "2026-10-13", null, null, null, true)]                          // yesterday: a year on is a guess, so ask
    [InlineData("2026-10-14", "2024-11-09", null, null, null, true)]                          // two years back: still past after one roll
    [InlineData("2026-10-14", null, "2025-11-13", null, "2026-11-13", false)]                 // a return alone rolls too
    [InlineData("2026-10-14", "next friday", null, "next friday", null, false)]               // unreadable: Reconcile's to handle
    [InlineData("2026-10-14", null, null, null, null, false)]
    public void RollPastDates_ShouldMakeDatesBookable_OrAsk(
        string today, string? departure, string? returnDate, string? expectedDeparture, string? expectedReturn, bool expectedAsk)
    {
        var current = new PackageExtractionResult { DepartureDate = departure, ReturnDate = returnDate };

        var ask = PackageTripDates.RollPastDates(current, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expectedAsk, ask);
        Assert.Equal(expectedDeparture, current.DepartureDate);
        Assert.Equal(expectedReturn, current.ReturnDate);
    }

    [Fact]
    public async Task PastDate_ShouldBeAskedFor_NotSearched()
    {
        // The model returned a date two years back; nothing else says when.
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "PUJ", DepartureDate = "2024-11-09" }),
            StateManagerFactory.Latency());

        var state = await Build(factory, "Punta Cana on Nov 9 2024");

        Assert.Null(state.PackageState!.DepartureDate);
        Assert.False(state.PackageState.ReadyForMcp);
        Assert.Contains("TravelDate", state.PackageState.MissingArguments);
        Assert.Equal(FollowUpComponentCodes.TravelDates, state.FollowUpComponent?.SuggestionCd);
    }

    [Fact]
    public async Task PastDate_ShouldSayItHasPassed_KeepTheNights_AndDropTheEarlierDates()
    {
        // An earlier search was for December; now "Cancun for 3 nights, departure 2026-10-02" (today is Oct 14).
        var extractions = new Queue<PackageExtractionResult>(
        [
            new() { DestinationCode = "CUN", DestinationName = "Cancun", Month = "December", DepartureDate = "2026-12-01", ReturnDate = "2026-12-08", Nights = "7" },
            new() { DestinationName = "Cancun", DepartureDate = "2026-10-02", Nights = "3", MaximumPrice = "3999" }
        ]);
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => extractions.Dequeue()),
            StateManagerFactory.Latency());

        await Build(factory, "Cancun Dec 1 to Dec 8");
        var state = await Build(factory, "Find me a hotel in cancun for 3 nights Departure date 2026-10-02 with a budget of $3999");

        Assert.Null(state.PackageState!.DepartureDate);
        Assert.Null(state.PackageState.ReturnDate);
        Assert.Null(state.PackageState.Month);
        Assert.Equal("3", state.PackageState.Nights);
        Assert.False(state.PackageState.ReadyForMcp);
        Assert.Equal(
            "Your selected travel month (October 2, 2026) has already passed. When would you like to travel instead?",
            state.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, state.FollowUpComponent?.SuggestionCd);
    }

    [Theory]
    // today | Month from the model | guest's words | expected Month | expected past month
    [InlineData("2026-10-14", "December", "packages to Cancun december 2025", null, "2025-12-01")]      // the model dropped the year
    [InlineData("2026-10-14", "December 2025", "Cancun in Dec 2025", null, "2025-12-01")]             // the model kept it
    [InlineData("2026-10-14", null, "packages to Cancun Sept 2026", null, "2026-09-01")]              // no month extracted: the words still say when
    [InlineData("2026-10-14", "December", "packages to Cancun december 2026", "December", null)]      // future: untouched
    [InlineData("2026-10-14", "October", "Cancun October 2026", "October", null)]                     // this month still has days to book
    [InlineData("2026-10-31", "October", "Cancun October 2026", "October", null)]                     // this month is never past, even on its last day
    [InlineData("2026-11-19", "October", "Cancun October 2026", null, "2026-10-01")]                  // last month: over
    [InlineData("2026-11-19", "December", "packages for last December", null, "2025-12-01")]          // relative: the latest December before this month
    [InlineData("2026-11-19", "October", "Cancun October last year", null, "2025-10-01")]
    [InlineData("2026-11-19", "November", "Cancun this November", "November", null)]                  // this month: allowed
    [InlineData("2026-11-19", "December", "Cancun next December", "December", null)]
    [InlineData("2026-10-14", "December", "packages to Cancun in december", "December", null)]        // no year: rolled to the next one, as before
    [InlineData("2026-10-14", "March", "went in December 2025, now March", "March", null)]            // another month's year is not this month's
    public void DropPastMonth_ShouldClearAMonthThatIsOver(
        string today, string? month, string prompt, string? expectedMonth, string? expectedPast)
    {
        var current = new PackageExtractionResult { DestinationName = "Cancun", Month = month };

        var ask = PackageTripDates.DropPastMonth(current, prompt, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), out var past);

        Assert.Equal(expectedPast is not null, ask);
        Assert.Equal(expectedMonth, current.Month);
        Assert.Equal(expectedPast is null ? null : DateOnly.Parse(expectedPast, System.Globalization.CultureInfo.InvariantCulture), past);
    }

    [Theory]
    // today 2026-11-19: packages book through 2027-10-15 | Month, departure from the model | guest's words | asked
    [InlineData("December", null, "packages to Cancun December 2027", true)]       // the model kept only "December": would search December 2026
    [InlineData("December 2027", null, "Cancun at the end of next year", true)]    // the year from the extraction
    [InlineData(null, null, "Cancun December next year", true)]                    // relative, model missed it
    [InlineData("November", null, "Cancun November 2027", true)]                   // a year on from this month
    [InlineData("October", null, "Cancun October 2027", false)]                    // partly bookable (through the 15th): kept
    [InlineData("December", null, "Cancun December 2026", false)]
    [InlineData("December", null, "Cancun in December", false)]                    // no year: next December, as before
    [InlineData(null, "2027-12-10", "Cancun 10-12-27", true)]                      // an exact date past the window
    [InlineData(null, "2027-10-15", "Cancun 2027-10-15", false)]                   // the last bookable day
    [InlineData(null, "2027-10-16", "Cancun 2027-10-16", true)]
    public void DropBeyondWindow_ShouldAsk_WhenNoDayOfThePeriodIsBookable(string? month, string? departure, string prompt, bool expectedAsk)
    {
        var current = new PackageExtractionResult { DestinationName = "Cancun", Month = month, DepartureDate = departure };

        var ask = PackageTripDates.DropBeyondWindow(current, prompt, new DateOnly(2026, 11, 19), out var question);

        Assert.Equal(expectedAsk, ask);
        Assert.Equal(expectedAsk, question is not null);

        if (expectedAsk)
        {
            Assert.Null(current.Month);
            Assert.Null(current.DepartureDate);
            Assert.Contains("beyond our booking window. When would you like to travel instead?", question, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(month, current.Month);
            Assert.Equal(departure, current.DepartureDate);
        }
    }

    [Fact]
    public void DropBeyondWindow_ShouldNameTheMonth_AndAskForAMonth()
    {
        var current = new PackageExtractionResult { Month = "December" };

        PackageTripDates.DropBeyondWindow(current, "Cancun December 2027", new DateOnly(2026, 11, 19), out var question);

        Assert.Equal(
            "Your selected travel month (December 2027) is beyond our booking window. When would you like to travel instead?",
            question);
    }

    [Fact]
    public void DropPastMonth_ShouldLeaveTheMonth_WhenAnExactDateWasGiven()
    {
        var current = new PackageExtractionResult { Month = "December", DepartureDate = "2026-12-01" };

        var ask = PackageTripDates.DropPastMonth(current, "December 2025 then 2026-12-01", FixedClock.Today, out var past);

        Assert.False(ask);
        Assert.Null(past);
        Assert.Equal("December", current.Month);
    }

    [Fact]
    public async Task PastMonth_ShouldSayItHasPassed_AndNotSearch()
    {
        // "packages to Cancun december 2025" on Oct 14, 2026: the model, told to keep months in the
        // future, returns "December" alone - which used to search December 2026 without a word.
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun", Month = "December" }),
            StateManagerFactory.Latency());

        var state = await Build(factory, "packages to Cancun december 2025");

        Assert.Null(state.PackageState!.Month);
        Assert.Null(state.PackageState.DepartureDate);
        Assert.False(state.PackageState.ReadyForMcp);
        Assert.Equal("Your selected travel month (December 2025) has already passed. When would you like to travel instead?", state.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, state.FollowUpComponent?.SuggestionCd);
    }

    [Theory]
    // today | departure, return from the model | guest's words | expected departure, return | ask
    [InlineData("2026-11-19", "2026-10-01", "2026-10-05", "packages from October 1, 2026 to October 5, 2026", null, null, true)] // year written: asked, never moved to 2027
    [InlineData("2026-11-19", "2026-10-01", "2026-10-05", "Selected Dates from 2026-10-01 to 2026-10-05", null, null, true)]     // the calendar's words
    [InlineData("2026-11-19", "2026-01-05", "2026-01-09", "Cancun 1/5/2026 to 1/9/2026", null, null, true)]
    [InlineData("2026-11-19", "2025-12-09", "2025-12-13", "Cancun Dec 9 to Dec 13", "2026-12-09", "2026-12-13", false)]          // no year: the model's guess, rolled as before
    [InlineData("2026-11-19", "2025-12-09", "2025-12-13", "Cancun Dec 9 to Dec 13 under $2025", "2026-12-09", "2026-12-13", false)] // a price is not a year
    [InlineData("2026-11-19", "2026-12-09", "2026-12-13", "Cancun December 9, 2026 to December 13, 2026", "2026-12-09", "2026-12-13", false)] // future: untouched
    public void RollPastDates_ShouldNeverMoveADateWhoseYearWasWritten(
        string today, string departure, string returnDate, string prompt, string? expectedDeparture, string? expectedReturn, bool expectedAsk)
    {
        var current = new PackageExtractionResult { DepartureDate = departure, ReturnDate = returnDate };

        var ask = PackageTripDates.RollPastDates(current, prompt, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), out var past, out var pastReturn);

        Assert.Equal(expectedAsk, ask);
        Assert.Equal(expectedDeparture, current.DepartureDate);
        Assert.Equal(expectedReturn, current.ReturnDate);
        Assert.Equal(expectedAsk ? DateOnly.Parse(departure, System.Globalization.CultureInfo.InvariantCulture) : null, past);
        Assert.Equal(expectedAsk ? DateOnly.Parse(returnDate, System.Globalization.CultureInfo.InvariantCulture) : null, pastReturn);
    }

    [Fact]
    public void RollPastDates_ShouldNameOnlyTheDeparture_WhenTheReturnIsStillAhead()
    {
        var current = new PackageExtractionResult { DepartureDate = "2026-11-15", ReturnDate = "2026-11-22" };

        var ask = PackageTripDates.RollPastDates(current, "2026-11-15 to 2026-11-22", new DateOnly(2026, 11, 19), out var past, out var pastReturn);

        Assert.True(ask);
        Assert.Equal(new DateOnly(2026, 11, 15), past);
        Assert.Null(pastReturn);
        Assert.Null(current.DepartureDate);
        Assert.Null(current.ReturnDate);
    }

    [Theory]
    [InlineData("2026-10-01", "2026-10-05", null, "Your selected travel month (October 1–5, 2026) has already passed. When would you like to travel instead?")]
    [InlineData("2026-10-30", "2026-11-02", "3", "Your selected travel month (October 30–November 2, 2026) has already passed. When would you like to travel instead?")]
    [InlineData("2025-12-30", "2026-01-02", null, "Your selected travel month (December 30, 2025–January 2, 2026) has already passed. When would you like to travel instead?")]
    [InlineData("2026-11-01", null, null, "Your selected travel month (November 1, 2026) has already passed. When would you like to travel instead?")]
    public void PastDateQuestion_ShouldNameTheRange_WhenBothDatesHavePassed(string departure, string? returnDate, string? nights, string expected)
    {
        var question = PackageTripDates.PastDateQuestion(
            DateOnly.Parse(departure, System.Globalization.CultureInfo.InvariantCulture),
            returnDate is null ? null : DateOnly.Parse(returnDate, System.Globalization.CultureInfo.InvariantCulture),
            nights);

        Assert.Equal(expected, question);
    }

    [Theory]
    [InlineData(null, "Your selected travel month (December 2025) has already passed. When would you like to travel instead?")]
    [InlineData("5", "Your selected travel month (December 2025) has already passed. When would you like to travel instead?")]
    public void PastMonthQuestion_ShouldAskForAFutureMonth(string? nights, string expected)
    {
        var question = PackageTripDates.PastMonthQuestion(new DateOnly(2025, 12, 1), nights);

        Assert.Equal(expected, question);

        // The front end opens its calendar on this wording (followUpWidgets.js:64).
        Assert.Matches(
            new System.Text.RegularExpressions.Regex(@"\b(dates?|months?|calendar|departure|departing)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            question);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("1")]
    [InlineData(null)]
    [InlineData("99")]
    public void PastDateQuestion_ShouldNameTheDate_InTheExactWording_WhateverTheStay(string? nights)
    {
        var question = PackageTripDates.PastDateQuestion(new DateOnly(2026, 10, 2), nights);

        // The stay length is kept in the trip; the response wording is fixed.
        Assert.Equal("Your selected travel month (October 2, 2026) has already passed. When would you like to travel instead?", question);
        Assert.Matches(
            new System.Text.RegularExpressions.Regex(@"\bwhen\b[^?]*\b(travel|go|fly|leave|visit)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            question);
    }

    [Fact]
    public void DateQuestions_ShouldMatchTheFrontEndsCalendarWording()
    {
        // The front end opens its calendar when the question matches this (followUpWidgets.js:64).
        var calendarPrompt = new System.Text.RegularExpressions.Regex(
            @"\b(dates?|months?|calendar|departure|departing)\b|\bwhen\b[^?]*\b(travel|travelling|traveling|go|fly|leave|visit)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        Assert.Matches(calendarPrompt, ConversationStateManager.TravelDatesQuestion);
        Assert.Matches(calendarPrompt, MCPClient.API.Services.FollowUp.PackageControlRequest.DatesQuestion);
    }

    [Fact]
    public async Task UnusableDates_ShouldStillAskForDestinationFirst()
    {
        // Arrange: no destination yet; the dates are impossible.
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(
                () => new PackageExtractionResult { DepartureDate = "2026-11-13", ReturnDate = "2026-11-09" },
                _ => """{"question":"Where would you like to escape to?","options":["Escape to Cancun"],"field":"destination"}"""),
            StateManagerFactory.Latency());

        // Act
        var state = await Build(factory, "Nov 13 to Nov 9");

        // Assert
        Assert.Equal("Where would you like to escape to?", state.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.Destinations, state.FollowUpComponent?.SuggestionCd);
        Assert.True(state.PackageState!.NeedsTravelDates);
    }

    [Fact]
    public async Task NewDepartureAfterOldReturn_ShouldClearTheReturnInSessionState_ThenFollowTheNextNights()
    {
        // Arrange: a return date alone, then a departure after it, then a length.
        var extractions = new Queue<PackageExtractionResult>(
        [
            new() { DestinationCode = "CUN", ReturnDate = "2026-11-07" },
            new() { DepartureDate = "2026-11-10" },
            new() { Nights = "4" }
        ]);
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => extractions.Dequeue()),
            StateManagerFactory.Latency());

        // Act
        await Build(factory, "back by Nov 7");
        var moved = (await Build(factory, "leave Nov 10")).PackageState!;
        var movedReturn = moved.ReturnDate;
        var movedParametersReturn = moved.PackageParameters.ReturnDate;
        var lengthened = (await Build(factory, "4 Nights")).PackageState!;

        // Assert: the stale return is gone from both copies, not restored by the merge.
        Assert.Null(movedReturn);
        Assert.Null(movedParametersReturn);
        Assert.Equal("2026-11-10", lengthened.DepartureDate);
        Assert.Equal("2026-11-14", lengthened.ReturnDate);
        Assert.Equal("4", lengthened.Nights);
    }

    [Fact]
    public void Reconcile_ShouldRejectNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => PackageTripDates.Reconcile(null!, new PackageExtractionResult()));
        Assert.Throws<ArgumentNullException>(() => PackageTripDates.Reconcile(new PackageExtractionResult(), null!));
    }

    [Theory]
    [InlineData("2026-11-09", "2026-11-13", "4")]
    [InlineData("2026-Nov-09", "2026-Nov-13", "4")]
    [InlineData("11/04/2026", "11/07/2026", "3")]
    public async Task DateFormats_ShouldAllDeriveNights(string departure, string returnDate, string nights)
    {
        // Arrange
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN", DepartureDate = departure, ReturnDate = returnDate }),
            StateManagerFactory.Latency());

        // Act
        var state = await Build(factory, "dates");

        // Assert
        Assert.Equal(nights, state.PackageState!.Nights);
    }

    private static async Task<ConversationState> Build(StateManagerFactory factory, string prompt) =>
        (await factory.StateManager.BuildStateAsync(SessionId, prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;
}
