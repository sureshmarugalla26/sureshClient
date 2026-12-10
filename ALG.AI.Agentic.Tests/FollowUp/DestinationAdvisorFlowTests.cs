using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models;
using MCPClient.API.Services.Advisor;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0009: the destination advisor in the package flow. A real ConversationStateManager over a real
/// PackageConversationStateManager, with fake intent, extraction (calls B and C), party reader and advisor.
/// </summary>
public sealed class DestinationAdvisorFlowTests
{
    private const string SessionId = StateManagerFactory.SessionId;
    private const string CallCDestinationQuestion = "Where would you like to go?";
    private const string CallCDatesQuestion = "When would you like to travel?";

    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(1);

    // Call C as today: asks the destination while none is known, then the travel date.
    private static string CallC(PackageExtractionResult merged) =>
        string.IsNullOrWhiteSpace(merged.DestinationName) && string.IsNullOrWhiteSpace(merged.DestinationCode)
            ? FollowUpQuestionParser.Write(CallCDestinationQuestion, ["Discover Antigua", "Unwind in Aruba"], FollowUpFields.Destination)
            : FollowUpQuestionParser.Write(CallCDatesQuestion, ["November 2026"], FollowUpFields.TravelDate);

    private static TripPartyRead Read(Party? party = null, Occasion? occasion = null, string? question = null) => new(party, occasion, question);

    private static string[] Questions(ConversationState state) => state.FollowupOptions.Select(o => o.Question).ToArray();

    private static readonly string[] AdviceOptions =
        ["Aruba", "Cancun", "Curacao", DestinationChoices.HelpMeChoose, DestinationChoices.SeeAll];

    // Spec 0009 rev 12: advice that follows the style question does not send the guest round again.
    private static readonly string[] AdviceAfterStyleOptions =
        ["Aruba", "Cancun", "Curacao", DestinationChoices.SeeAll];

    private static void AssertDestinationList(ConversationState state)
    {
        Assert.NotNull(state.FollowUpComponent);
        Assert.Equal(FollowUpComponentCodes.Destinations, state.FollowUpComponent!.SuggestionCd);
        Assert.Equal(FollowUpComponentCodes.List, state.FollowUpComponent.ComponentType);
        Assert.Equal(1, state.FollowUpComponent.NumberOfSelection);
    }

    // ---- AC1 ----

    [Fact]
    public async Task BuildStateAsync_ShouldShowTheAdvice_InPlaceOfCallC_WhileThePartyReadIsHeld()
    {
        // Arrange: the reader's Solo is held until the advisor has been called.
        var readerGate = new TaskCompletionSource<TripPartyRead?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = new Talk(ask: true, partyTimeout: LongTimeout);
        talk.Reader.Custom = (_, _) => readerGate.Task;
        var readHeldWhenAdvised = false;
        talk.Advisor.Custom = (_, _) =>
        {
            readHeldWhenAdvised = !readerGate.Task.IsCompleted;
            return Task.FromResult<DestinationAdvice?>(FakeDestinationAdvisor.ThreePicks());
        };

        // Act
        var turn = talk.Say("I'm looking for a trip with myself", new PackageExtractionResult(), useFixedRead: false);
        await Eventually.TrueAsync(() => talk.Advisor.Calls == 1, "the advisor was called");
        var turnStillWaiting = !turn.IsCompleted;
        readerGate.SetResult(Read(Party.Solo));
        var state = await turn.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(readHeldWhenAdvised);
        Assert.True(turnStillWaiting);
        Assert.Equal(FakeDestinationAdvisor.Intro, state.FollowUpQuestion);
        Assert.Equal(AdviceOptions, Questions(state));
        Assert.Equal(
            new string?[] { "Easy-going, sunny and safe to explore alone", "Lively beaches and lots to do on your own", "Calm, green and good for unwinding", null, null },
            state.FollowupOptions.Select(o => o.Sublabel));
        AssertDestinationList(state);
        Assert.Equal(0, talk.FollowUpCalls);
        Assert.Equal(Party.Solo, state.PackageState!.Party);
    }

    // ---- AC2 ----

    [Fact]
    public async Task BuildStateAsync_ShouldGiveTheAdvisorTheStoredPartyWhenAndOrigin()
    {
        // Arrange: a couple, from an earlier turn.
        var talk = new Talk(ask: true);
        talk.SeedNoDestination(package => package.Party = Party.Couple);

        // Act
        await talk.Say("somewhere warm in December", new PackageExtractionResult { Month = "December" }, read: null);

        // Assert
        var context = Assert.Single(talk.Advisor.Contexts);
        Assert.Equal(SessionId, context.SessionId);
        Assert.Equal("a couple", context.Party);
        Assert.Equal("December", context.When);
        Assert.Equal(StateManagerFactory.Origin, context.OriginCode);
        Assert.Equal("somewhere warm in December", context.GuestMessage);
        Assert.Null(context.Style);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotWaitForThisTurnsRead_ForTheAdvisorsParty()
    {
        // Arrange: a first message; the reader's Solo is held.
        var readerGate = new TaskCompletionSource<TripPartyRead?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = new Talk(ask: true, partyTimeout: LongTimeout);
        talk.Reader.Custom = (_, _) => readerGate.Task;

        // Act
        var turn = talk.Say("I'm looking for a trip with myself", new PackageExtractionResult(), useFixedRead: false);
        await Eventually.TrueAsync(() => talk.Advisor.Calls == 1, "the advisor was called");
        readerGate.SetResult(Read(Party.Solo));
        await turn.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        var context = Assert.Single(talk.Advisor.Contexts);
        Assert.Null(context.Party);
        Assert.Equal("I'm looking for a trip with myself", context.GuestMessage);
    }

    // ---- AC5b ----

    [Fact]
    public async Task BuildStateAsync_ShouldRunCallCExactlyAsToday_WhenTheAdvisorIsDisabled()
    {
        // Arrange
        var talk = new Talk(ask: true, adviseDestinations: false, followUp: _ => "Where would you like to go? Options: Cancun, Aruba");

        // Act
        var state = await talk.Say("I want a beach vacation", new PackageExtractionResult());

        // Assert
        Assert.Equal(0, talk.Advisor.Calls);
        Assert.Equal(1, talk.FollowUpCalls);
        Assert.Equal("Where would you like to go?", state.FollowUpQuestion);
        Assert.Equal(new[] { "Cancun", "Aruba" }, Questions(state));
        Assert.All(state.FollowupOptions, o => Assert.Null(o.Sublabel));
        Assert.Contains("followUp=generated", talk.Timings);
        Assert.DoesNotContain("destinationAdvise", talk.Timings);
    }

    // ---- AC6, AC8, AC23, AC16 (chip taps) ----

    [Fact]
    public async Task BuildStateAsync_ShouldAskTheStyleQuestion_OnHelpMeChoose_WithNeitherCallCNorTheAdvisor()
    {
        // Arrange
        var talk = new Talk(ask: true);
        await talk.Say("a beach vacation", new PackageExtractionResult());
        var advised = talk.Advisor.Calls;

        // Act: the model read a theme from the chip's words; it is ignored.
        var state = await talk.Say(DestinationChoices.HelpMeChoose, new PackageExtractionResult { HotelThemes = "Family" });

        // Assert
        Assert.Equal(DestinationChoices.StyleQuestion, state.FollowUpQuestion);
        Assert.Equal(DestinationChoices.Styles, Questions(state));
        Assert.Null(state.FollowUpComponent);
        Assert.Equal(advised, talk.Advisor.Calls);
        Assert.Equal(0, talk.FollowUpCalls);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState!.HotelThemes));
        Assert.Contains("followUp=skipped", talk.Timings);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldShowAllDestinations_OnSeeAll_WithNeitherCallCNorTheAdvisor()
    {
        // Arrange
        var talk = new Talk(ask: true);
        await talk.Say("a beach vacation", new PackageExtractionResult());
        var advised = talk.Advisor.Calls;

        // Act
        var state = await talk.Say(DestinationChoices.SeeAll, new PackageExtractionResult());

        // Assert
        Assert.Equal(PackageControlRequest.DestinationQuestion, state.FollowUpQuestion);
        Assert.Equal(PackageVocabulary.Destinations, Questions(state));
        Assert.Equal(PackageVocabulary.Destinations.Count, state.FollowupOptions.Count);
        AssertDestinationList(state);
        Assert.Equal(advised, talk.Advisor.Calls);
        Assert.Equal(0, talk.FollowUpCalls);
        Assert.Contains("followUp=skipped", talk.Timings);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNeverStartCallC_OnAdvisorHelpMeChooseOrSeeAllTurns_WithAReaderRunning()
    {
        // Arrange: Ask on and a reader, so a party read runs (full, then question-only) on every turn.
        var talk = new Talk(ask: true);

        // Act
        await talk.Say("a beach vacation", new PackageExtractionResult());
        await talk.Say(DestinationChoices.SeeAll, new PackageExtractionResult());
        var seeAllReader = talk.Reader.Calls;
        await talk.Say("hmm, not sure", new PackageExtractionResult());
        await talk.Say(DestinationChoices.HelpMeChoose, new PackageExtractionResult());

        // Assert
        Assert.Equal(0, talk.FollowUpCalls);
        Assert.Equal(2, talk.Advisor.Calls);
        Assert.Equal(4, talk.Reader.Calls);
        Assert.Equal(2, seeAllReader);
        Assert.Contains(talk.Reader.Contexts, c => c.Mode == TripPartyMode.QuestionOnly);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldMarkTheFollowUpDestinationAdvisor_OnSuccessAndOnFallback()
    {
        // Arrange
        var talk = new Talk(ask: true);

        // Act / Assert: success.
        await talk.Say("a beach vacation", new PackageExtractionResult());
        Assert.Contains("followUp=destinationAdvisor", talk.Timings);
        Assert.Contains("destinationAdvise=", talk.Timings);

        // Fallback, in a new session.
        var failing = new Talk(ask: true);
        failing.Advisor.Fixed = null;
        await failing.Say("a beach vacation", new PackageExtractionResult());
        Assert.Contains("followUp=destinationAdvisor", failing.Timings);
    }

    // ---- AC7, AC7c, AC19 (also in the default factory: Ask off, no party read running) ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildStateAsync_ShouldApplyAStyle_AndAdviseWithIt(bool ask)
    {
        // Arrange
        var talk = ask ? new Talk(ask: true) : Talk.DefaultFactory();
        await talk.ToStyles();
        var readsBefore = talk.Reader.Calls;

        // Act: the model read themes and activities from the chip's words; they are ignored.
        var state = await talk.Say("Romantic getaway", new PackageExtractionResult { HotelThemes = "Adults Only", Activities = "Nightlife" });

        // Assert
        var package = state.PackageState!;
        Assert.Equal("Romantic getaway", package.DestinationStyle);
        Assert.Equal("Romance", package.HotelThemes);
        Assert.Equal("Romance", package.StyleTheme);
        Assert.Null(package.Activities);
        Assert.Equal("Romantic getaway", talk.Advisor.LastContext.Style);
        Assert.Equal(AdviceAfterStyleOptions, Questions(state));
        Assert.Equal(0, talk.FollowUpCalls);
        Assert.Equal(ask ? readsBefore + 1 : readsBefore, talk.Reader.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildStateAsync_ShouldClearTheStyle_OnNotSureYet_AndAdviseWithout(bool ask)
    {
        // Arrange: a style first; a later typed turn offers "Help me choose" again (rev 12), so back to the styles.
        var talk = ask ? new Talk(ask: true) : Talk.DefaultFactory();
        await talk.ToStyles();
        await talk.Say("Romantic getaway", new PackageExtractionResult());
        await talk.Say("hmm, something else maybe", new PackageExtractionResult(), read: null);
        Assert.Equal("Romance", talk.Memory.PackageState!.StyleTheme);
        await talk.Say(DestinationChoices.HelpMeChoose, new PackageExtractionResult());

        // Act
        var state = await talk.Say("Not sure yet", new PackageExtractionResult());

        // Assert
        Assert.Null(state.PackageState!.DestinationStyle);
        Assert.Null(state.PackageState.StyleTheme);
        Assert.True(string.IsNullOrWhiteSpace(state.PackageState.HotelThemes));
        Assert.Null(talk.Advisor.LastContext.Style);
        Assert.Equal(AdviceAfterStyleOptions, Questions(state));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildStateAsync_ShouldAdviseWithTheStoredStyle_OnALaterTypedTurn(bool ask)
    {
        // Arrange
        var talk = ask ? new Talk(ask: true) : Talk.DefaultFactory();
        await talk.ToStyles();
        await talk.Say("Nightlife", new PackageExtractionResult());
        var advised = talk.Advisor.Calls;

        // Act: still no destination.
        await talk.Say("something with good food", new PackageExtractionResult(), read: null);

        // Assert
        Assert.Equal(advised + 1, talk.Advisor.Calls);
        Assert.Equal("Nightlife", talk.Advisor.LastContext.Style);
        Assert.Equal(0, talk.FollowUpCalls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldStartTheAdvisor_WhenNoPartyReadRuns()
    {
        // Arrange: readParty false, so there is no party plan at all.
        var talk = new Talk(ask: true);

        // Act
        var package = await talk.Factory.PackageStateManager.BuildStateAsync(
            SessionId,
            "a beach vacation",
            StateManagerFactory.Origin,
            Task.FromResult(new PackageExtractionResult()),
            PackageFollowUpPolicy.Always,
            readParty: false);

        // Assert
        Assert.Equal(1, talk.Advisor.Calls);
        Assert.Equal(0, talk.Reader.Calls);
        Assert.Equal(0, talk.FollowUpCalls);
        Assert.Equal(FakeDestinationAdvisor.Intro, FollowUpQuestionParser.Parse(package.FollowUpQuestion).Question);
    }

    // ---- AC7b ----

    [Fact]
    public async Task BuildStateAsync_ShouldOwnANightlifeStyle_AndStillAskTheParty_OnceTheTripIsReady()
    {
        // Arrange: Ask on; the reader reads no party, ever.
        var talk = new Talk(ask: true);
        await talk.ToStyles();

        // Act
        var styled = await talk.Say("Nightlife", new PackageExtractionResult());
        Assert.Equal("Nightlife", styled.PackageState!.HotelThemes);
        Assert.Equal("Nightlife", styled.PackageState.StyleTheme);
        Assert.Null(styled.PackageState.PartyTheme);

        await talk.Say("Aruba", new PackageExtractionResult());
        var month = talk.Memory.FollowupOptions[0].Question;
        var ready = await talk.Say(month, new PackageExtractionResult());

        // Assert
        Assert.Equal(PackageParty.FallbackQuestion, ready.FollowUpQuestion);
        Assert.Equal(PackageParty.Options, Questions(ready));
        Assert.True(ready.PackageState!.PartyAsked);
        Assert.False(ready.PackageState.PackageSearched);
    }

    // ---- AC7d ----

    [Fact]
    public async Task BuildStateAsync_ShouldLetATypedThemeReplaceTheStyleTheme_AndNotAskTheParty()
    {
        // Arrange: Ask on; the reader reads no party on any turn.
        var talk = new Talk(ask: true);
        await talk.ToStyles();
        await talk.Say("Romantic getaway", new PackageExtractionResult());

        // Act
        var typed = await talk.Say("adults only please", new PackageExtractionResult { HotelThemes = "Adults Only" });
        var ready = await talk.Say("Cancun in December", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun", Month = "December" });

        // Assert
        Assert.Equal("Adults Only", typed.PackageState!.HotelThemes);
        Assert.Null(typed.PackageState.StyleTheme);
        Assert.Equal("Adults Only", ready.PackageState!.HotelThemes);
        Assert.False(ready.PackageState.PartyAsked);
        Assert.True(ready.PackageState.PackageSearched);
        Assert.NotEqual(PackageParty.FallbackQuestion, ready.FollowUpQuestion);
    }

    // ---- AC7e ----

    [Fact]
    public async Task BuildStateAsync_ShouldReleaseTheStyleTheme_WhenChangeThemeReplacesIt()
    {
        // Arrange: style, pick, date, search.
        var talk = Talk.DefaultFactory();
        await talk.ToStyles();
        await talk.Say("Romantic getaway", new PackageExtractionResult());
        await talk.Say("Aruba", new PackageExtractionResult());
        var searched = await talk.Say(talk.Memory.FollowupOptions[0].Question, new PackageExtractionResult());
        Assert.True(searched.PackageState!.PackageSearched);
        Assert.Equal("Romance", searched.PackageState.StyleTheme);

        // Act
        var themes = await talk.Say("Change theme (Romance)", new PackageExtractionResult());
        Assert.Equal(PackageVocabulary.HotelThemes, Questions(themes));
        var state = await talk.Say("Adults Only", new PackageExtractionResult());

        // Assert
        Assert.Equal("Adults Only", state.PackageState!.HotelThemes);
        Assert.Null(state.PackageState.StyleTheme);
    }

    // ---- AC9, AC18 ----

    [Fact]
    public async Task BuildStateAsync_ShouldSetAPickedDestination_AndAskTheTravelDateNext()
    {
        // Arrange: a style, then advice.
        var talk = new Talk(ask: true);
        await talk.ToStyles();
        await talk.Say("Romantic getaway", new PackageExtractionResult());

        // Act
        var state = await talk.Say("Aruba", new PackageExtractionResult());

        // Assert
        var package = state.PackageState!;
        Assert.Equal("Aruba", package.Destination);
        Assert.Null(package.DestinationCode);
        Assert.Null(package.DestinationStyle);
        Assert.Equal("Romance", package.StyleTheme);
        Assert.Equal("Romance", package.HotelThemes);
        Assert.Equal(CallCDatesQuestion, state.FollowUpQuestion);
        Assert.Equal(FollowUpComponentCodes.TravelDates, state.FollowUpComponent!.SuggestionCd);
        Assert.Equal("TravelDate", package.MissingArguments.First());
        Assert.Equal(1, talk.FollowUpCalls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldSetTheFullName_WhenAPartOfAPlaceIsPicked()
    {
        // Arrange
        var talk = new Talk(ask: true);
        talk.Advisor.Fixed = new DestinationAdvice(
            "Where are you thinking?",
            [new DestinationPick("Dominican Republic - Punta Cana", "Long, easy beaches"), new DestinationPick("Aruba", "Sunny and dry")]);
        await talk.Say("a beach vacation", new PackageExtractionResult());

        // Act
        var state = await talk.Say("Dominican Republic - Punta Cana", new PackageExtractionResult { DestinationName = "Punta Cana" });

        // Assert
        Assert.Equal("Dominican Republic - Punta Cana", state.PackageState!.Destination);
        Assert.Null(state.PackageState.DestinationCode);
    }

    // ---- AC10, AC10b ----

    [Theory]
    [InlineData("Cancun in December", "December")]
    [InlineData("Cancun", null)]
    public async Task BuildStateAsync_ShouldNotAdvise_WhenADestinationIsNamed(string prompt, string? month)
    {
        // Arrange
        var talk = new Talk(ask: true);

        // Act
        await talk.Say(prompt, new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun", Month = month });

        // Assert
        Assert.Equal(0, talk.Advisor.Calls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAdvise_OnARequestedDestinationControl()
    {
        // Arrange
        var talk = new Talk(ask: true);

        // Act
        var state = await talk.Say("Pick a place", new PackageExtractionResult(), picked: new ChatRequestInputs(null, null, FollowUpComponentCodes.Destinations));

        // Assert
        Assert.Equal(0, talk.Advisor.Calls);
        Assert.Equal(PackageControlRequest.DestinationQuestion, state.FollowUpQuestion);
        Assert.Equal(PackageVocabulary.Destinations, Questions(state));
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotAdvise_OnAPowerReviewTurn()
    {
        // Arrange
        var talk = new Talk(ask: true);

        // Act
        await talk.Say("what do guests say about the resorts?", new PackageExtractionResult(), intent: UserIntent.PowerReview);

        // Assert
        Assert.Equal(0, talk.Advisor.Calls);
        Assert.Equal(1, talk.FollowUpCalls);
    }

    // ---- AC17 ----

    [Fact]
    public async Task BuildStateAsync_ShouldShowTheFullList_WhenTheAdvisorGivesNothing()
    {
        // Arrange
        var talk = new Talk(ask: true);
        talk.Advisor.Fixed = null;

        // Act
        var state = await talk.Say("a beach vacation", new PackageExtractionResult());

        // Assert
        Assert.Equal(PackageControlRequest.DestinationQuestion, state.FollowUpQuestion);
        Assert.Equal(PackageVocabulary.Destinations, Questions(state));
        AssertDestinationList(state);
        Assert.Equal(0, talk.FollowUpCalls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldShowTheFullList_WhenTheAdvisorThrows()
    {
        // Arrange
        var talk = new Talk(ask: true);
        talk.Advisor.Custom = (_, _) => throw new InvalidOperationException("advisor broke");

        // Act
        var state = await talk.Say("a beach vacation", new PackageExtractionResult());

        // Assert
        Assert.Equal(PackageVocabulary.Destinations, Questions(state));
        Assert.Contains("followUp=destinationAdvisor", talk.Timings);
    }

    // ---- AC21 ----

    [Fact]
    public async Task BuildStateAsync_ShouldStillReadThePartyQuestion_AfterAStyle_AndAskIt()
    {
        // Arrange: Ask on, no party known.
        const string question = "Aruba in the new year, lovely! Who's coming along?";
        var talk = new Talk(ask: true);
        await talk.ToStyles();
        await talk.Say("Romantic getaway", new PackageExtractionResult());
        await talk.Say("Aruba", new PackageExtractionResult());
        var month = talk.Memory.FollowupOptions[0].Question;
        talk.Reader.Contexts.Clear();

        // Act
        var state = await talk.Say(month, new PackageExtractionResult(), read: Read(question: question));

        // Assert
        var context = Assert.Single(talk.Reader.Contexts);
        Assert.Equal(TripPartyMode.QuestionOnly, context.Mode);
        Assert.Equal(question, state.FollowUpQuestion);
        Assert.Equal(PackageParty.Options, Questions(state));
    }

    // ---- AC22 ----

    [Fact]
    public async Task BuildStateAsync_ShouldNotReadNightlifeFromTheThemesList_AsAStyle()
    {
        // Arrange: searched, then "Change theme".
        var talk = Talk.DefaultFactory();
        await talk.Say("Cancun in December", new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun", Month = "December" });
        await talk.Say("Change theme (All-Inclusive)", new PackageExtractionResult());

        // Act
        var state = await talk.Say("Nightlife", new PackageExtractionResult());

        // Assert
        Assert.Null(state.PackageState!.DestinationStyle);
        Assert.Null(state.PackageState.StyleTheme);
        Assert.Equal("Nightlife", state.PackageState.HotelThemes);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldNotReadNightlifeFromTheThemesList_AsAStyle_BeforeADestination()
    {
        // Arrange: the themes control asked for before any destination.
        var talk = new Talk(ask: true);
        await talk.Say("Pick a theme", new PackageExtractionResult(), picked: new ChatRequestInputs(null, null, FollowUpComponentCodes.Themes));

        // Act
        var state = await talk.Say("Nightlife", new PackageExtractionResult());

        // Assert
        Assert.Null(state.PackageState!.DestinationStyle);
        Assert.Null(state.PackageState.StyleTheme);
        Assert.Null(talk.Advisor.LastContext.Style);
    }

    // ---- AC26: "Not sure yet" is advised as undecided, with no way round again ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildStateAsync_ShouldAdviseAsUndecided_AndDropHelpMeChoose_OnNotSureYet(bool ask)
    {
        // Arrange
        var talk = ask ? new Talk(ask: true) : Talk.DefaultFactory();
        await talk.ToStyles();

        // Act
        var state = await talk.Say(DestinationChoices.NotSureYet, new PackageExtractionResult());

        // Assert
        var context = talk.Advisor.LastContext;
        Assert.True(context.Undecided);
        Assert.Null(context.Style);
        Assert.False(talk.Advisor.Contexts[0].Undecided); // the first advice turn
        Assert.Equal(AdviceAfterStyleOptions, Questions(state));
        Assert.DoesNotContain(DestinationChoices.HelpMeChoose, Questions(state));
        AssertDestinationList(state);
    }

    // ---- AC27: a style's advice drops "Help me choose"; a first advice turn keeps it ----

    [Fact]
    public async Task BuildStateAsync_ShouldDropHelpMeChoose_AfterAStyle_ButOfferItOnAFirstAdviceTurn()
    {
        // Arrange
        var talk = new Talk(ask: true);

        // Act (the state is the same object every turn: its options are read as each turn ends)
        var first = Questions(await talk.Say("a beach vacation", new PackageExtractionResult()));
        await talk.Say(DestinationChoices.HelpMeChoose, new PackageExtractionResult());
        var styled = Questions(await talk.Say("Romantic getaway", new PackageExtractionResult()));

        // Assert
        Assert.Equal(AdviceOptions, first);
        Assert.Equal(AdviceAfterStyleOptions, styled);
        Assert.False(talk.Advisor.LastContext.Undecided);
        Assert.Equal("Romantic getaway", talk.Advisor.LastContext.Style);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldStillTakeAPick_FromAdviceWithoutHelpMeChoose()
    {
        // Arrange: the style's advice offers the picks and "See all" only.
        var talk = new Talk(ask: true);
        await talk.ToStyles();
        await talk.Say(DestinationChoices.NotSureYet, new PackageExtractionResult());

        // Act
        var state = await talk.Say("Curacao", new PackageExtractionResult());

        // Assert
        Assert.Equal("Curacao", state.PackageState!.Destination);
        Assert.Equal(CallCDatesQuestion, state.FollowUpQuestion);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldOfferHelpMeChooseAgain_OnALaterTypedTurn()
    {
        // Arrange: only advice that follows the style question this turn drops it.
        var talk = new Talk(ask: true);
        await talk.ToStyles();
        await talk.Say("Nightlife", new PackageExtractionResult());

        // Act
        var state = await talk.Say("something lively", new PackageExtractionResult());

        // Assert
        Assert.Equal(AdviceOptions, Questions(state));
        Assert.False(talk.Advisor.LastContext.Undecided);
    }

    // ---- AC24 ----

    [Fact]
    public async Task BuildStateAsync_ShouldObserveTheAdvisor_AndCloseItsTiming_WhenStepAThrows()
    {
        // Arrange: the advisor is held; the party read waits on its token; the caller then cancels, so
        // step A throws. The advisor fails later with a marker.
        var marker = "held-advisor-" + Guid.NewGuid().ToString("N");
        var advisorGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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

        async Task<DestinationAdvice?> HeldAdvisor()
        {
            await advisorGate.Task;
            throw new InvalidOperationException(marker);
        }

        var talk = new Talk(ask: true, partyTimeout: LongTimeout);
        talk.Advisor.Custom = (_, _) => HeldAdvisor();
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
            var turn = talk.Say("a beach vacation", new PackageExtractionResult(), useFixedRead: false, cancellationToken: caller.Token);
            await Eventually.TrueAsync(() => talk.Advisor.Calls == 1, "the advisor started");
            await caller.CancelAsync();
            var failure = await Record.ExceptionAsync(() => turn.WaitAsync(TimeSpan.FromSeconds(5)));
            advisorGate.SetResult();

            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            // Assert
            Assert.IsAssignableFrom<OperationCanceledException>(failure);
            Assert.Contains("destinationAdvise=", talk.Timings);
            Assert.Equal(0, talk.FollowUpCalls);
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

    /// <summary>A conversation through the real state managers, with the advisor on unless asked otherwise.</summary>
    private sealed class Talk
    {
        private PackageExtractionResult _next = new();
        private UserIntent _intent = UserIntent.Package;

        public Talk(
            bool ask,
            bool adviseDestinations = true,
            Func<PackageExtractionResult, string>? followUp = null,
            TimeSpan? partyTimeout = null,
            bool withReader = true)
        {
            Reader = new FakeTripPartyReader();
            Advisor = new FakeDestinationAdvisor();
            Factory = new StateManagerFactory(
                new GatedIntentService(() => _intent),
                new CountingPackageExtractService(() => _next, followUp ?? CallC),
                StateManagerFactory.Latency(),
                partyReader: withReader ? Reader : null,
                askParty: ask,
                partyTimeout: partyTimeout,
                destinationAdvisor: Advisor,
                adviseDestinations: adviseDestinations);
        }

        /// <summary>The default factory: Ask off and no reader of its own (spec 0009 AC24's second clause).</summary>
        public static Talk DefaultFactory() => new(ask: false, withReader: false);

        public FakeTripPartyReader Reader { get; }

        public FakeDestinationAdvisor Advisor { get; }

        public StateManagerFactory Factory { get; }

        public int FollowUpCalls => Factory.PackageExtract.FollowUpCalls;

        public string Timings => Factory.Timings.Format();

        public ConversationState Memory => Factory.Memory.Get(SessionId)!;

        public async Task<ConversationState> Say(
            string prompt,
            PackageExtractionResult extraction,
            UserIntent intent = UserIntent.Package,
            TripPartyRead? read = null,
            ChatRequestInputs? picked = null,
            bool useFixedRead = true,
            CancellationToken cancellationToken = default)
        {
            _next = extraction;
            _intent = intent;

            if (useFixedRead)
            {
                Reader.Custom = null;
                Reader.Fixed = read;
            }

            var build = await Factory.StateManager.BuildStateAsync(
                SessionId, prompt, StateManagerFactory.Origin, picked, new NullChatEventSink(), cancellationToken);

            return build.State;
        }

        /// <summary>An advice turn, then "Help me choose": the styles are offered.</summary>
        public async Task ToStyles()
        {
            await Say("a beach vacation", new PackageExtractionResult());
            var styles = await Say(DestinationChoices.HelpMeChoose, new PackageExtractionResult());
            Assert.Equal(DestinationChoices.Styles, Questions(styles));
        }

        /// <summary>An earlier package turn with no destination yet.</summary>
        public void SeedNoDestination(Action<PackageConversationState> tweak)
        {
            var package = new PackageConversationState
            {
                SessionId = SessionId,
                OriginCode = StateManagerFactory.Origin,
                MissingArguments = ["Destination", "TravelDate"],
                PackageParameters = new PackageExtractionResult { OriginCode = StateManagerFactory.Origin }
            };

            tweak(package);

            Factory.Memory.Save(SessionId, new ConversationState
            {
                SessionId = SessionId,
                Intent = UserIntent.Package,
                PackageState = package
            });
        }
    }
}
