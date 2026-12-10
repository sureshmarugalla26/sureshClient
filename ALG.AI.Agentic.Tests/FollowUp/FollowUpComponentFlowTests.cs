using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Models.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0005, end to end through the real AgentOrchestrator, ConversationStateManager and (for the
/// package turns) the real PackageConversationStateManager: <c>chatOld</c> through
/// <c>ChatController.chatOld</c>, the stream through <c>ChatController.Stream</c>. Call B and call C
/// are scripted by <see cref="CountingPackageExtractService"/>. Ready turns also run the package
/// search, so they use <see cref="FakeMcpToolSource.WithShellyTools"/>; <c>assistant</c> is not
/// asserted (existing behaviour).
/// </summary>
public sealed class FollowUpComponentFlowTests
{
    private const string Prompt = "I want a beach vacation";
    private const string DestinationQuestion = "Where would you like to go? Options: Cancun, Aruba";
    // What a travel-date question offers, whatever months call C wrote (it does not know today's date).
    private static readonly string[] BookableMonths =
        MCPClient.API.StateManagement.Chat.PackageVocabulary.MonthQuickPicks(ALG.AI.Agentic.Tests.Latency.FixedClock.Today).ToArray();

    private const string DatesQuestion = "When are you planning to travel? Options: December 2026, January 2027, February 2027";

    [Fact]
    public async Task Greeting_ShouldSendNoComponent()
    {
        // Arrange (AC1)
        var harness = new OrchestratorHarness(UserIntent.Greeting);

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        Assert.False(data.TryGetProperty("followUpComponent", out _));
        Assert.Equal(
            "Tell me a little about the kind of beach vacation you're in the mood for.",
            data.GetProperty("followUpQuestion").GetString());
        Assert.Equal(
            new[] { "A relaxing escape", "A family adventure", "An adults-only", "Something different" },
            Options(data));
    }

    [Fact]
    public async Task NotReady_DestinationMissing_ShouldSendTds()
    {
        // Arrange (AC2): only the request origin is filled.
        var harness = PackageHarness(() => new PackageExtractionResult(), _ => DestinationQuestion);

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        AssertComponent(data, "TDS", "List", 1);
        Assert.Equal(new[] { "Cancun", "Aruba" }, Options(data));
        Assert.Equal(0, harness.ToolSource.ToolInvocations);
    }

    [Fact]
    public async Task UnderThree_DatesMissing_ShouldSendTd()
    {
        // Arrange (AC3): origin + DestinationCode = CUN, 2 filled; no "when" yet, so not ready.
        var withOptions = PackageHarness(() => new PackageExtractionResult { DestinationCode = "CUN" }, _ => DatesQuestion, ready: true);
        var withoutOptions = PackageHarness(() => new PackageExtractionResult { DestinationCode = "CUN" }, _ => "When are you planning to travel?", ready: true);
        var sink = new RecordingChatEventSink();

        // Act
        var streamed = await withOptions.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);
        var data = await ChatOldAsync(withoutOptions);

        // Assert: TD with the 3 options unchanged; no search without a "when" (dates now required).
        var withOptionsData = Serialize(streamed.Data);
        AssertComponent(withOptionsData, "TD", "TravelDate", 0);
        Assert.Equal(BookableMonths, Options(withOptionsData)); // call C's months replaced by bookable ones
        Assert.Empty(withOptionsData.GetProperty("packages").EnumerateArray());
        Assert.Equal(0, withOptions.ToolSource.ToolInvocations);
        Assert.DoesNotContain(sink.Events, e => e.Name == "status" && e.Step == "searching");
        AssertComponent(Event(sink, "followups"), "TD", "TravelDate", 0);

        // And with no options, the same TD component (E15).
        AssertComponent(data, "TD", "TravelDate", 0);
        Assert.Empty(Options(data));
        Assert.Equal("When are you planning to travel?", data.GetProperty("followUpQuestion").GetString());
    }

    [Fact]
    public async Task DestinationByName_WithAMonth_ShouldSearch_NotAskForNights()
    {
        // Arrange (was AC4): origin + Destination "Cancun" (no code) + Month. A destination by name
        // now counts, so this is 3 filled and ready: nights is optional and is not asked for. (Not
        // counting the name hid this search's packages behind "Found 15 packages".)
        static PackageExtractionResult Extraction() => new() { DestinationName = "Cancun", Month = "December" };
        var harness = PackageHarness(Extraction, _ => "How many nights? Options: 4 Nights, 7 Nights", ready: true);

        // Act
        var frames = await StreamAsync(harness);
        var data = await ChatOldAsync(PackageHarness(Extraction, _ => "How many nights?", ready: true));

        // Assert: it searched and shows what it found; no nights question.
        Assert.Equal(1, harness.ToolSource.ToolInvocations);
        Assert.DoesNotContain(frames, f => f.Name == "followups" && f.Data.GetProperty("followUpQuestion").GetString() == "How many nights?");
        Assert.Equal("done", frames[^1].Name);
        Assert.Equal(2, data.GetProperty("packages").GetArrayLength());
        Assert.StartsWith("Great news! I found 2 packages in Cancun in December", data.GetProperty("assistant").GetString());
    }

    [Fact]
    public async Task NotReady_ThreeFilled_EarlyReturnShouldResolveOwnComponent()
    {
        // Arrange (AC5): origin + Month + Nights = 3 filled, destination blank, so the state-manager
        // path takes its else branch and the early return resolves the component itself.
        var harness = PackageHarness(() => new PackageExtractionResult { Month = "December", Nights = "7" }, _ => DestinationQuestion);

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        AssertComponent(data, "TDS", "List", 1);
        Assert.Equal(new[] { "Cancun", "Aruba" }, Options(data));
        var state = harness.Memory.Get(OrchestratorHarness.SessionId)!;
        Assert.Equal(3, state.PackageState!.FilledArguments);
        // Not ready, so the question is shown - and now also remembered, so a tapped chip is read
        // back as its answer next turn (it used to be dropped from state here).
        Assert.Equal("TDS", state.FollowUpComponent?.SuggestionCd);
        Assert.Equal(new[] { "Cancun", "Aruba" }, state.FollowupOptions.Select(o => o.Question));
    }

    [Fact]
    public async Task ListWithoutOptions_AndEmptyFollowUp_ShouldOmitComponent()
    {
        // Arrange (AC6): a destination question with no options; then call C output "".
        var noOptions = PackageHarness(() => new PackageExtractionResult(), _ => "Where would you like to go?");
        var empty = PackageHarness(() => new PackageExtractionResult(), _ => string.Empty);
        var sink = new RecordingChatEventSink();

        // Act
        var noOptionsResponse = await noOptions.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), CancellationToken.None);
        var emptyResponse = await empty.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        // Assert
        Assert.Null(noOptionsResponse.Data.FollowUpComponent);
        Assert.Equal("Where would you like to go?", noOptionsResponse.Data.FollowUpQuestion);

        Assert.Null(emptyResponse.Data.FollowUpComponent);
        Assert.False(Serialize(emptyResponse.Data).TryGetProperty("followUpComponent", out _));
        Assert.DoesNotContain(sink.Events, e => e.Name == "followups");
    }

    [Fact]
    public async Task Stream_FollowupsEvent_ShouldCarryComponentKeys()
    {
        // Arrange (AC7): AC3's turn.
        var harness = PackageHarness(() => new PackageExtractionResult { DestinationCode = "CUN" }, _ => DatesQuestion, ready: true);

        // Act
        var frames = await StreamAsync(harness);

        // Assert
        var followups = Assert.Single(frames, f => f.Name == "followups").Data;
        Assert.Equal(
            new[] { "followUpQuestion", "followupOptions", "followUpComponent" },
            followups.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            new[] { "suggestionCd", "componentType", "numberOfSelection" },
            followups.GetProperty("followUpComponent").EnumerateObject().Select(p => p.Name));
        Assert.Equal("done", frames[^1].Name);
    }

    [Fact]
    public async Task NoFollowUp_ShouldOmitKeyAndEvent()
    {
        // Arrange (AC8): a Resort call-D turn, empty default catalog, a call-D answer script.
        const string answer = "{\"answer\":\"Five pools.\"}";
        var chatOld = new OrchestratorHarness(UserIntent.Resort, OrchestratorHarness.AnswerScript(answer));
        var streaming = new OrchestratorHarness(UserIntent.Resort, OrchestratorHarness.AnswerScript(answer));

        // Act
        var data = await ChatOldAsync(chatOld);
        var frames = await StreamAsync(streaming);

        // Assert
        Assert.False(data.TryGetProperty("followUpComponent", out _));
        Assert.Equal(string.Empty, data.GetProperty("followUpQuestion").GetString());
        Assert.DoesNotContain(frames, f => f.Name == "followups");
        Assert.Equal("done", frames[^1].Name);
    }

    [Fact]
    public async Task ThirdArgument_ShouldClearComponent()
    {
        // Arrange (AC9): AC3's turn, then a turn that adds Month (3 filled: the else branch).
        var turn = 0;
        var harness = PackageHarness(
            () => turn == 1 ? new PackageExtractionResult { DestinationCode = "CUN" } : new PackageExtractionResult { Month = "December" },
            _ => DatesQuestion,
            ready: true);

        // Act
        turn = 1;
        var first = await ChatOldAsync(harness);
        turn = 2;
        var second = await ChatOldAsync(harness);

        // Assert
        AssertComponent(first, "TD", "TravelDate", 0);
        Assert.Null(harness.Memory.Get(OrchestratorHarness.SessionId)!.FollowUpComponent);
        Assert.False(second.TryGetProperty("followUpComponent", out _));
        Assert.Equal(2, second.GetProperty("packages").GetArrayLength());
    }

    [Fact]
    public async Task PackageThenGeneral_ShouldCarryComponent()
    {
        // Arrange (AC9b, to be superseded by a new 0004 AC): AC3's turn, then a General call-D turn.
        var turn = 0;
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Sunny all year.\"}"),
            toolSource: FakeMcpToolSource.WithShellyTools(),
            intentService: new GatedIntentService(() => turn == 1 ? UserIntent.Package : UserIntent.General),
            packageExtractService: new CountingPackageExtractService(
                () => new PackageExtractionResult { DestinationCode = "CUN" },
                _ => DatesQuestion));

        // Act
        turn = 1;
        var first = await ChatOldAsync(harness);
        turn = 2;
        var general = await ChatOldAsync(harness, "What is the weather like?");

        // Assert: the component carries exactly as its question does today. (Spec 0010: the weather question is
        // now a side question, so this turn reaches call D as General instead of being pulled into Package by
        // rule 4; the assertions are unchanged.)
        AssertComponent(first, "TD", "TravelDate", 0);
        AssertComponent(general, "TD", "TravelDate", 0);
        Assert.Equal(first.GetProperty("followUpQuestion").GetString(), general.GetProperty("followUpQuestion").GetString());
        Assert.Equal(Options(first), Options(general));
    }

    [Fact]
    public async Task Stream_NoComponent_ShouldOmitKey()
    {
        // Arrange (AC11): destination missing, a question but no options: a follow-up, no component.
        var harness = PackageHarness(() => new PackageExtractionResult(), _ => "Where would you like to go?");

        // Act
        var frames = await StreamAsync(harness);

        // Assert
        var followups = Assert.Single(frames, f => f.Name == "followups");
        Assert.Equal(
            new[] { "followUpQuestion", "followupOptions" },
            followups.Data.EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("followUpComponent", followups.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecondTurn_ShouldUseThisTurnsOptionsOnly()
    {
        // Arrange (AC12): turn 1 not ready (destination options); turn 2 sets CUN (dates options).
        var turn = 0;
        var harness = PackageHarness(
            () => turn == 1 ? new PackageExtractionResult() : new PackageExtractionResult { DestinationCode = "CUN" },
            context => string.IsNullOrWhiteSpace(context.DestinationCode)
                ? "Where to? Options: Cancun, Aruba"
                : "When? Options: December 2026",
            ready: true);

        // Act
        turn = 1;
        var first = await ChatOldAsync(harness);
        var optionsAfterTurnOne = harness.Memory.Get(OrchestratorHarness.SessionId)!.PackageState!.FollowupOptions.ToList();
        turn = 2;
        var second = await ChatOldAsync(harness);

        // Assert
        Assert.Equal(new[] { "Cancun", "Aruba" }, Options(first));
        Assert.Empty(optionsAfterTurnOne);
        Assert.Equal(BookableMonths, Options(second)); // call C's months replaced by bookable ones
        AssertComponent(second, "TD", "TravelDate", 0);
    }

    [Fact]
    public async Task CallCFieldNights_ShouldOverrideStateFallback()
    {
        // Arrange (AC14, live conv4): Destination by name, no dates, no nights. The state fallback
        // would give TD; call C says it asked about nights.
        var harness = PackageHarness(
            () => new PackageExtractionResult { DestinationName = "Aruba" },
            _ => "{\"question\":\"How long would you like to stay?\",\"options\":[\"3 Nights\",\"7 Nights\"],\"field\":\"nights\"}",
            ready: true);

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        AssertComponent(data, "PD", "List", 1);
        Assert.Equal(new[] { "3 Nights", "7 Nights" }, Options(data));
        // No dates yet, so not ready: the follow-up comes from the early return and nothing is searched.
        Assert.Equal(0, harness.ToolSource.ToolInvocations);
        Assert.Contains(harness.Logs, l => l.Message.Contains(
            "Site=earlyReturn, AskedField=nights, Recognised=True, SuggestionCd=PD", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NotReady_CallCFieldTravelDate_ShouldSendTd()
    {
        // Arrange (AC15, live conv3): destination blank, so the fallback would give TDS; call C asked
        // about dates.
        var harness = PackageHarness(
            () => new PackageExtractionResult(),
            _ => "{\"question\":\"When are you planning to travel?\",\"options\":[\"December 2026\"],\"field\":\"travelDate\"}");

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        AssertComponent(data, "TD", "TravelDate", 0);
        Assert.Equal(BookableMonths, Options(data)); // call C's months replaced by bookable ones
        Assert.Equal("When are you planning to travel?", data.GetProperty("followUpQuestion").GetString());

        var resolvedLines = harness.Logs
            .Where(l => l.Message.StartsWith("Follow-up component resolved.", StringComparison.Ordinal))
            .Select(l => l.Message)
            .ToList();
        Assert.Equal(2, resolvedLines.Count);
        Assert.Contains(
            $"Follow-up component resolved. SessionId={OrchestratorHarness.SessionId}, Site=earlyReturn, AskedField=travelDate, Recognised=True, SuggestionCd=TD",
            resolvedLines);
        Assert.Contains(
            $"Follow-up component resolved. SessionId={OrchestratorHarness.SessionId}, Site=state, AskedField=travelDate, Recognised=True, SuggestionCd=TD",
            resolvedLines);
        Assert.DoesNotContain(resolvedLines, l => l.Contains("When are you planning", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CallCFieldOther_ShouldOmitComponent()
    {
        // Arrange (AC16): destination blank (the fallback would give TDS); call C asked about something else.
        var harness = PackageHarness(
            () => new PackageExtractionResult(),
            _ => "{\"question\":\"Which theme suits you?\",\"options\":[\"Beach\",\"Spa\",\"Golf\"],\"field\":\"other\"}");

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        Assert.False(data.TryGetProperty("followUpComponent", out _));
        Assert.Equal(new[] { "Beach", "Spa", "Golf" }, Options(data));
        Assert.Contains(harness.Logs, l => l.Message.Contains(
            "Site=earlyReturn, AskedField=other, Recognised=True, SuggestionCd=none", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CallCUnknownField_ShouldUseStateFallback()
    {
        // Arrange (AC16): the same state, an unrecognised field: the state fallback gives TDS.
        var harness = PackageHarness(
            () => new PackageExtractionResult(),
            _ => "{\"question\":\"Where would you like to go?\",\"options\":[\"Cancun\",\"Aruba\",\"Jamaica\"],\"field\":\"bogus\"}");

        // Act
        var data = await ChatOldAsync(harness);

        // Assert
        AssertComponent(data, "TDS", "List", 1);
        Assert.Contains(harness.Logs, l => l.Message.Contains(
            "Site=earlyReturn, AskedField=bogus, Recognised=False, SuggestionCd=TDS", StringComparison.Ordinal));
    }

    private static OrchestratorHarness PackageHarness(
        Func<PackageExtractionResult> extraction,
        Func<PackageExtractionResult, string> followUp,
        bool ready = false) =>
        new(
            UserIntent.Package,
            toolSource: ready ? FakeMcpToolSource.WithShellyTools() : null,
            packageExtractService: new CountingPackageExtractService(extraction, followUp));

    private static async Task<JsonElement> ChatOldAsync(OrchestratorHarness harness, string prompt = Prompt)
    {
        var (controller, _, _) = harness.Controller(CancellationToken.None);
        var result = await controller.Prompt(OrchestratorHarness.Request(prompt), CancellationToken.None);
        Assert.Equal(200, result.Status);
        return Serialize(result).GetProperty("data");
    }

    private static async Task<List<Frame>> StreamAsync(OrchestratorHarness harness)
    {
        var (controller, _, body) = harness.Controller(CancellationToken.None);
        await controller.Stream(OrchestratorHarness.Request(Prompt));

        return Encoding.UTF8.GetString(body.ToArray())
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(raw => !raw.StartsWith(':'))
            .Select(raw =>
            {
                var lines = raw.Split('\n');
                var data = lines[1]["data: ".Length..];
                return new Frame(lines[0]["event: ".Length..], data, JsonDocument.Parse(data).RootElement.Clone());
            })
            .Where(f => f.Name != "step")
            .ToList();
    }

    private static JsonElement Serialize(object value) =>
        JsonSerializer.SerializeToElement(value, RecordingChatEventSink.SerializerOptions);

    private static JsonElement Event(RecordingChatEventSink sink, string name) =>
        sink.Events.Single(e => e.Name == name).Payload;

    private static string[] Options(JsonElement data) =>
        data.GetProperty("followupOptions").EnumerateArray().Select(o => o.GetProperty("question").GetString()!).ToArray();

    private static void AssertComponent(JsonElement data, string suggestionCd, string componentType, int numberOfSelection)
    {
        var component = data.GetProperty("followUpComponent");
        Assert.Equal(suggestionCd, component.GetProperty("suggestionCd").GetString());
        Assert.Equal(componentType, component.GetProperty("componentType").GetString());
        Assert.Equal(numberOfSelection, component.GetProperty("numberOfSelection").GetInt32());
    }

    private sealed record Frame(string Name, string Raw, JsonElement Data);
}
