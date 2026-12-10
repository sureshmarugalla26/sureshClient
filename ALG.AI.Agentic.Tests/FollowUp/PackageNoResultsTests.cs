using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// An empty package search is not a dead end: the reply says what was searched and shows the applied
/// filters, each with its own change; "Change Preferences" shows the same list; each option is acted
/// on exactly.
/// </summary>
public sealed class PackageNoResultsTests
{
    private const string SessionId = StateManagerFactory.SessionId;

    private static readonly string[] SearchedOptions =
    [
        "Change destination (Jamaica - Montego Bay)",
        "Change dates (Oct 22 to Oct 29, 2026 · 7 nights)",
        "Change budget ($1,000 to $2,000)",
        "Change theme (Wedding)",
        "Try a 5-night stay",
        "Search without filters"
    ];

    [Fact]
    public void Options_ShouldKeepNightsSeparate_WhenOnlyAMonthIsSet()
    {
        var state = new PackageConversationState { Destination = "Cancun", Month = "December", Nights = "7" };

        Assert.Equal(
            ["Change destination (Cancun)", "Change dates (December)", "Change nights (7)", "Try a 5-night stay"],
            PackageNoResults.Options(state));
    }

    private static PackageConversationState Searched() => new()
    {
        Destination = "Jamaica - Montego Bay",
        DestinationCode = "MBJ",
        DepartureDate = "2026-10-22",
        ReturnDate = "2026-10-29",
        Nights = "7",
        MinPrice = "1000",
        MaxPrice = "2000",
        HotelThemes = "Wedding",
        PackageParameters = new PackageExtractionResult
        {
            DestinationName = "Jamaica - Montego Bay",
            DestinationCode = "MBJ",
            DepartureDate = "2026-10-22",
            ReturnDate = "2026-10-29",
            Nights = "7",
            MinPrice = "1000",
            MaximumPrice = "2000",
            HotelThemes = "Wedding"
        }
    };

    // ---------------------------------------------------------------- the reply

    [Fact]
    public void Build_ShouldSayWhatWasSearched_AndShowEachAppliedFilterToChange()
    {
        var (answer, question, options) = PackageNoResults.Build(Searched());

        Assert.Equal(
            "I couldn't find any packages to Jamaica - Montego Bay for Oct 22 to Oct 29, 2026 (7 nights). Availability changes often, so a small change usually helps.",
            answer);
        Assert.Equal(PackageNoResults.Question, question);
        Assert.Equal(SearchedOptions, options.Select(o => o.Question));
    }

    [Theory]
    // min, max | budget text
    [InlineData("1000", "2000", "Change budget ($1,000 to $2,000)")]
    [InlineData(null, "1500", "Change budget (up to $1,500)")]
    [InlineData("800", null, "Change budget (from $800)")]
    [InlineData("$1,200", null, "Change budget (from $1,200)")]
    [InlineData("cheap", null, "Change budget (from cheap)")] // unreadable: shown as given, still changeable
    public void Budget_ShouldReadAsARange(string? min, string? max, string expected)
    {
        var state = new PackageConversationState { MinPrice = min, MaxPrice = max };

        Assert.Contains(expected, PackageNoResults.Options(state));
    }

    [Theory]
    // month, departure, return, nights | dates option (or none)
    [InlineData("December", null, null, null, "Change dates (December)")]
    [InlineData(null, "2026-11-04", null, null, "Change dates (from Nov 4, 2026)")]
    [InlineData(null, null, null, "4", null)]
    public void Dates_ShouldReadAsTheyWereGiven(string? month, string? departure, string? returnDate, string? nights, string? expected)
    {
        var state = new PackageConversationState { Month = month, DepartureDate = departure, ReturnDate = returnDate, Nights = nights };
        var options = PackageNoResults.Options(state);

        if (expected is null)
        {
            Assert.DoesNotContain(options, o => o.StartsWith("Change dates", StringComparison.Ordinal));
        }
        else
        {
            Assert.Contains(expected, options);
        }
    }

    [Theory]
    // nights | shorter-stay option (or none)
    [InlineData("3", null)]                 // already the shortest
    [InlineData("4", "Try a 3-night stay")] // never below 3
    [InlineData("seven", null)]             // unreadable
    public void ShorterStay_ShouldOnlyBeOfferedWhenShorterIsPossible(string nights, string? expected)
    {
        var options = PackageNoResults.Options(new PackageConversationState { Nights = nights });

        if (expected is null)
        {
            Assert.DoesNotContain(options, o => o.StartsWith("Try a", StringComparison.Ordinal));
        }
        else
        {
            Assert.Contains(expected, options);
        }
    }

    [Fact]
    public void SearchWithoutFilters_ShouldOnlyBeOfferedWhenAFilterIsSet()
    {
        Assert.DoesNotContain(PackageNoResults.SearchWithoutFilters, PackageNoResults.Options(new PackageConversationState { Destination = "Aruba" }));
        Assert.Contains(PackageNoResults.SearchWithoutFilters, PackageNoResults.Options(new PackageConversationState { Amenities = "Spa" }));
    }

    [Fact]
    public void Build_ShouldAskOpenly_WhenNothingIsKnown()
    {
        var (answer, question, options) = PackageNoResults.Build(null);

        Assert.Equal("I couldn't find any packages matching your search. Availability changes often, so a small change usually helps.", answer);
        Assert.Equal(PackageNoResults.OpenQuestion, question);
        Assert.Empty(options);
        Assert.Equal(PackageNoResults.OpenQuestion, PackageNoResults.ForChangePreferences(new PackageConversationState()).Question);
    }

    [Fact]
    public void Build_ShouldDescribeAMonthSearch()
    {
        var (answer, _, _) = PackageNoResults.Build(new PackageConversationState { Destination = "Aruba", Month = "December", Nights = "5" });

        Assert.StartsWith("I couldn't find any packages to Aruba in December (5 nights).", answer);
    }

    // ---------------------------------------------------------------- recognising a reply

    [Theory]
    [InlineData("Change destination (Jamaica - Montego Bay)", PackageNoResults.Command.ChangeFilter, "TDS", null)]
    [InlineData("Change dates (Oct 22 to Oct 29, 2026)", PackageNoResults.Command.ChangeFilter, "TD", null)]
    [InlineData("  change NIGHTS (7) ", PackageNoResults.Command.ChangeFilter, "PD", null)]
    [InlineData("Change budget ($1,000 to $2,000)", PackageNoResults.Command.ChangeFilter, "PR", null)]
    [InlineData("Change theme (Wedding)", PackageNoResults.Command.ChangeFilter, "TH", null)]
    [InlineData("Search without filters", PackageNoResults.Command.SearchWithoutFilters, null, null)]
    [InlineData("Try a 5-night stay", PackageNoResults.Command.ShorterStay, null, 5)]
    [InlineData("Change Preferences", PackageNoResults.Command.ChangePreferences, null, null)] // the front end's chip: always recognised
    [InlineData("Change dates to next week", PackageNoResults.Command.None, null, null)]       // not an offered option
    [InlineData("", PackageNoResults.Command.None, null, null)]
    [InlineData(null, PackageNoResults.Command.None, null, null)]
    public void Recognise_ShouldOnlyActOnOfferedOptions(string? reply, PackageNoResults.Command expected, string? controlCd, int? nights)
    {
        var offered = PackageNoResults.Build(Searched()).Options;

        var (command, code, shorterNights) = PackageNoResults.Recognise(reply, offered);

        Assert.Equal(expected, command);
        Assert.Equal(controlCd, code);
        Assert.Equal(nights, shorterNights);
    }

    [Fact]
    public void Recognise_ShouldIgnoreAnOptionThatWasNotOffered()
    {
        var greeting = new List<FollowupOptions> { new() { Question = "A relaxing escape" } };

        // These only mean something next to the search they were offered for.
        Assert.Equal(PackageNoResults.Command.None, PackageNoResults.Recognise("Search without filters", greeting).Command);
        Assert.Equal(PackageNoResults.Command.None, PackageNoResults.Recognise("Try a 5-night stay", null).Command);

        // "Change theme (Wedding)" is this server's own wording, read even when its chips were lost.
        Assert.Equal(PackageNoResults.Command.ChangeFilter, PackageNoResults.Recognise("Change theme (Wedding)", greeting).Command);
    }

    [Theory]
    [InlineData("Change nights (7)", true)]
    [InlineData("  change BUDGET ($1,000 to $2,000) ", true)]
    [InlineData("Change Preferences", true)]
    [InlineData("Change dates to next week", false)] // not our wording: no "(…)"
    [InlineData("change my flight", false)]
    [InlineData("Try a 5-night stay", false)]         // ours, but only meaningful with the search it came from
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsOwnCommand_ShouldOnlyMatchThisServersWording(string? reply, bool expected)
    {
        Assert.Equal(expected, PackageNoResults.IsOwnCommand(reply));
    }

    [Fact]
    public async Task ChangeChip_AfterARestart_ShouldStillOpenItsControl()
    {
        // A fresh session: the chips it came with were lost, and the intent model calls it a
        // service request (both seen live).
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.ServiceRequest),
            new CountingPackageExtractService(() => new PackageExtractionResult()),
            StateManagerFactory.Latency());

        var state = await Build(factory, "Change nights (7)");

        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(PackageControlRequest.NightsQuestion, state.FollowUpQuestion);
        Assert.Equal("PD", state.FollowUpComponent?.SuggestionCd);
        Assert.Equal(PackageVocabulary.Nights, state.FollowupOptions.Select(o => o.Question));
    }

    // ---------------------------------------------------------------- acting on a reply (whole turn)

    [Theory]
    // option picked | control code | question | first quick-pick (or null for none checked)
    [InlineData("Change destination (Jamaica - Montego Bay)", "TDS", PackageControlRequest.DestinationQuestion, "Antigua")]
    [InlineData("Change dates (Oct 22 to Oct 29, 2026)", "TD", PackageControlRequest.DatesQuestion, null)]
    [InlineData("Change nights (7)", "PD", PackageControlRequest.NightsQuestion, "3 Nights")]
    [InlineData("Change budget ($1,000 to $2,000)", "PR", PackageControlRequest.PriceQuestion, "Under $1,000")]
    [InlineData("Change theme (Wedding)", "TH", PackageControlRequest.ThemesQuestion, "All-Inclusive")]
    public async Task ChangeFilter_ShouldOpenThatFiltersControl_AndKeepTheRest(string option, string controlCd, string question, string? firstPick)
    {
        // Act
        var (factory, _) = await AfterEmptySearch(UserIntent.General);
        var state = await Build(factory, option);

        // Assert: the control for that filter, nothing cleared, nothing searched yet.
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(question, state.FollowUpQuestion);
        Assert.Equal(controlCd, state.FollowUpComponent?.SuggestionCd);
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal("MBJ", state.PackageState.DestinationCode);
        Assert.Equal("2026-10-22", state.PackageState.DepartureDate);
        Assert.Equal("Wedding", state.PackageState.HotelThemes);

        if (firstPick is not null)
        {
            Assert.Equal(firstPick, state.FollowupOptions[0].Question);
        }
    }

    [Fact]
    public async Task SearchWithoutFilters_ShouldDropTheFilters_AndSearchAgain()
    {
        var (factory, _) = await AfterEmptySearch(UserIntent.General);
        var state = await Build(factory, "Search without filters");

        Assert.Null(state.PackageState!.HotelThemes);
        Assert.Null(state.PackageState.MinPrice);
        Assert.Null(state.PackageState.PackageParameters.HotelThemes);
        Assert.Null(state.PackageState.PackageParameters.MaximumPrice);
        Assert.Equal("MBJ", state.PackageState.DestinationCode);
        Assert.Equal("2026-10-22", state.PackageState.DepartureDate);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task ShorterStay_ShouldSetNights_AndMoveTheReturn_EvenWhenTheModelReadsNothing()
    {
        var (factory, _) = await AfterEmptySearch(UserIntent.General);
        var state = await Build(factory, "Try a 5-night stay");

        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal("5", state.PackageState!.Nights);
        Assert.Equal("2026-10-27", state.PackageState.ReturnDate);
        Assert.True(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task ChangePreferences_ShouldShowTheAppliedFilters_AndNotSearch()
    {
        var (factory, _) = await AfterEmptySearch(UserIntent.General);
        var state = await Build(factory, "Change Preferences");

        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(PackageNoResults.ChangeQuestion, state.FollowUpQuestion);
        Assert.Equal(SearchedOptions, state.FollowupOptions.Select(o => o.Question));
        Assert.Null(state.FollowUpComponent);
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal("MBJ", state.PackageState.DestinationCode);
        Assert.Contains("\"field\":\"other\"", state.PackageState.FollowUpQuestion);
    }

    [Fact]
    public async Task FreeTextAfterAnEmptySearch_ShouldBeAnOrdinaryTurn()
    {
        var (factory, _) = await AfterEmptySearch(UserIntent.Package);
        var state = await Build(factory, "what about Aruba instead");

        Assert.Equal("MBJ", state.PackageState!.DestinationCode);
        Assert.Equal("Wedding", state.PackageState.HotelThemes);
        Assert.NotEqual(PackageNoResults.ChangeQuestion, state.FollowUpQuestion);
    }

    // ---------------------------------------------------------------- a typed, generic change request

    [Theory]
    [InlineData("change my preferences", PackageNoResults.Command.ChangePreferences, null)]
    [InlineData("I want to change my preferences", PackageNoResults.Command.ChangePreferences, null)]
    [InlineData("Can I change the filters?", PackageNoResults.Command.ChangePreferences, null)]
    [InlineData("update my search preferences please", PackageNoResults.Command.ChangePreferences, null)]
    [InlineData("I'd like to modify my search", PackageNoResults.Command.ChangePreferences, null)]
    [InlineData("change theme", PackageNoResults.Command.ChangeFilter, "TH")]
    [InlineData("I want to change the theme", PackageNoResults.Command.ChangeFilter, "TH")]
    [InlineData("change my dates", PackageNoResults.Command.ChangeFilter, "TD")]
    [InlineData("can I change the travel dates?", PackageNoResults.Command.ChangeFilter, "TD")]
    [InlineData("change the number of nights", PackageNoResults.Command.ChangeFilter, "PD")]
    [InlineData("change my budget", PackageNoResults.Command.ChangeFilter, "PR")]
    [InlineData("update the price", PackageNoResults.Command.ChangeFilter, "PR")]
    [InlineData("change destination", PackageNoResults.Command.ChangeFilter, "TDS")]
    [InlineData("edit amenities", PackageNoResults.Command.ChangeFilter, "AM")]
    [InlineData("change the activities", PackageNoResults.Command.ChangeFilter, "AT")]
    public void Recognise_ShouldReadAGenericChangeRequest_WhenNoValueIsGiven(string reply, PackageNoResults.Command expected, string? controlCd)
    {
        var (command, code, _) = PackageNoResults.Recognise(reply, offered: null);

        Assert.Equal(expected, command);
        Assert.Equal(controlCd, code);
    }

    [Theory]
    [InlineData("change theme to beach")]          // a value: the model reads it, as before
    [InlineData("Change dates to next week")]
    [InlineData("change my budget to $3000")]
    [InlineData("change destination to Aruba")]
    [InlineData("change my flight")]
    [InlineData("what can I change?")]
    [InlineData("I don't want to change my preferences")]
    public void Recognise_ShouldLeaveASpecificOrUnrelatedRequestToTheModel(string reply)
    {
        Assert.Equal(PackageNoResults.Command.None, PackageNoResults.Recognise(reply, offered: null).Command);
    }

    [Theory]
    [InlineData("change my preferences")]
    [InlineData("change the theme")]
    public void IsOwnCommand_ShouldNotClaimAGenericRequest_WithoutATrip(string reply)
    {
        // Our own wording forces the package flow even with no trip; typed words only do with one.
        Assert.False(PackageNoResults.IsOwnCommand(reply));
        Assert.True(PackageNoResults.IsChangeRequest(reply));
    }

    [Theory]
    [InlineData("I want to change my preferences")]
    [InlineData("can I change the filters")]
    public async Task GenericChangePreferences_AfterResults_ShouldShowTheAppliedFilters_AndNotSearch(string prompt)
    {
        // Arrange: results were shown (their facet chips, not the no-results list), and the intent
        // model calls the typed request general chat.
        var (factory, before) = await AfterEmptySearch(UserIntent.General);
        before.FollowupOptions = [new() { Question = "Adults Only (4)" }];

        // Act
        var state = await Build(factory, prompt);

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(PackageNoResults.ChangeQuestion, state.FollowUpQuestion);
        Assert.Equal(SearchedOptions, state.FollowupOptions.Select(o => o.Question));
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal("Wedding", state.PackageState.HotelThemes);
    }

    [Fact]
    public async Task GenericChangeTheme_AfterResults_ShouldOpenTheThemeOptions_AndKeepTheRest()
    {
        var (factory, before) = await AfterEmptySearch(UserIntent.General);
        before.FollowupOptions = [new() { Question = "Adults Only (4)" }];

        var state = await Build(factory, "I want to change the theme");

        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(PackageControlRequest.ThemesQuestion, state.FollowUpQuestion);
        Assert.Equal("TH", state.FollowUpComponent?.SuggestionCd);
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal("MBJ", state.PackageState.DestinationCode);
        Assert.Equal("Wedding", state.PackageState.HotelThemes);
    }

    [Fact]
    public async Task GenericChangeDestination_AfterResults_ShouldOfferTheTrendingDestinations()
    {
        var (factory, before) = await AfterEmptySearch(UserIntent.General);
        before.FollowupOptions = [new() { Question = "Adults Only (4)" }];

        var state = await Build(factory, "change my destination");

        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(PackageControlRequest.DestinationQuestion, state.FollowUpQuestion);
        Assert.Equal("TDS", state.FollowUpComponent?.SuggestionCd);
        Assert.Equal(PackageVocabulary.TrendingDestinations, state.FollowupOptions.Select(o => o.Question));
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Equal("MBJ", state.PackageState.DestinationCode);
    }

    [Fact]
    public async Task TrendingDestinationPick_ShouldSearchThatDestination_AndKeepTheRest()
    {
        var (factory, before) = await AfterEmptySearch(UserIntent.General, UserIntent.General);
        before.FollowupOptions = [new() { Question = "Adults Only (4)" }];
        await Build(factory, "change my destination");

        var state = await Build(factory, "Aruba");

        Assert.Equal("Aruba", state.PackageState!.Destination);
        Assert.Equal("2026-10-22", state.PackageState.DepartureDate);
        Assert.Equal("Wedding", state.PackageState.HotelThemes);
    }

    [Fact]
    public void TrendingDestinations_ShouldAllBeSoldDestinationNames()
    {
        // A pick is read against the sold list, so every trending name must be one of them exactly.
        Assert.All(PackageVocabulary.TrendingDestinations, name => Assert.Contains(name, PackageVocabulary.Destinations));
    }

    [Fact]
    public async Task SpecificChange_AfterResults_ShouldStillBeAnOrdinaryTurn()
    {
        var (factory, _) = await AfterEmptySearch(UserIntent.Package);

        var state = await Build(factory, "change theme to beach");

        Assert.NotEqual(PackageNoResults.ChangeQuestion, state.FollowUpQuestion);
        Assert.NotEqual(PackageControlRequest.ThemesQuestion, state.FollowUpQuestion);
    }

    // ---------------------------------------------------------------- end to end through the orchestrator

    [Fact]
    public async Task EmptySearch_ShouldShowTheAppliedFilters_ThenOpenTheChosenControl()
    {
        // Arrange: a ready package turn whose search returns no packages.
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = "[]";
        var turn = 0;
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: tools,
            intentService: new GatedIntentService(() => turn == 1 ? UserIntent.Package : UserIntent.General),
            packageExtractService: new CountingPackageExtractService(() => turn == 1 ? Searched().PackageParameters : new PackageExtractionResult()));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        turn = 1;
        var empty = await Chat(controller, "wedding packages in Montego Bay Oct 22 to 29");
        turn = 2;
        var next = await Chat(controller, "Change budget ($1,000 to $2,000)");

        // Assert: the empty search names what was searched and lists each filter to change. The
        // search ran, then the two relaxed searches for what is nearby (both empty here).
        Assert.Equal(3, tools.ToolInvocations);
        Assert.StartsWith("I couldn't find any packages to Jamaica - Montego Bay for Oct 22 to Oct 29, 2026 (7 nights).", empty.GetProperty("assistant").GetString());
        Assert.Equal(PackageNoResults.Question, empty.GetProperty("followUpQuestion").GetString());
        Assert.Equal(SearchedOptions, Options(empty));

        // And changing the budget opens the price slider without searching again.
        Assert.Equal(3, tools.ToolInvocations);
        Assert.Equal(PackageControlRequest.PriceQuestion, next.GetProperty("followUpQuestion").GetString());
        Assert.Equal("PR", next.GetProperty("followUpComponent").GetProperty("suggestionCd").GetString());
        Assert.Equal("Price", next.GetProperty("followUpComponent").GetProperty("componentType").GetString());
        Assert.Equal(PackageVocabulary.PriceBands, Options(next));
    }

    private static async Task<JsonElement> Chat(MCPClient.API.Controllers.ChatController controller, string prompt)
    {
        var result = await controller.Prompt(OrchestratorHarness.Request(prompt), CancellationToken.None);
        Assert.Equal(200, result.Status);
        return JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");
    }

    private static string[] Options(JsonElement data) =>
        data.GetProperty("followupOptions").EnumerateArray().Select(o => o.GetProperty("question").GetString()!).ToArray();

    // A session whose last turn was an empty package search showing the no-results options; the
    // intent model then answers the reply with secondIntent.
    private static async Task<(StateManagerFactory Factory, ConversationState State)> AfterEmptySearch(params UserIntent[] laterIntents)
    {
        var intents = new Queue<UserIntent>([UserIntent.Package, .. laterIntents]);
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => turn++ == 0 ? Searched().PackageParameters : new PackageExtractionResult()),
            StateManagerFactory.Latency());

        var state = await Build(factory, "wedding packages in Montego Bay Oct 22 to 29");

        // What the orchestrator does after the empty search.
        (_, state.FollowUpQuestion, state.FollowupOptions) = PackageNoResults.Build(state.PackageState);
        state.FollowUpComponent = null;

        return (factory, state);
    }

    private static async Task<ConversationState> Build(StateManagerFactory factory, string prompt) =>
        (await factory.StateManager.BuildStateAsync(SessionId, prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;
}
