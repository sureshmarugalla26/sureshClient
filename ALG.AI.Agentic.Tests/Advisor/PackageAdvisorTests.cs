using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.FollowUp;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Interfaces;
using MCPClient.API.Services.Advisor;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Extractors;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Advisor;

/// <summary>
/// Spec 0007 AC20, AC21, AC23, AC24, AC26 and AC27: the advisor reply on a package-results turn,
/// through the real orchestrator, state managers and controller, with a fake advisor.
/// </summary>
public sealed class PackageAdvisorTests
{
    private const string Prompt = "Cancun in December with the kids";
    private const string Advice = "For a family, Riu Cancun at $812 has a kids' club and plenty to do.";

    private static readonly string[] Names =
        ["Riu Cancun", "Grand Oasis", "Sandos", "Secrets", "Hyatt Zilara", "Iberostar", "Moon Palace", "Dreams", "Paradisus"];

    private static string Found(int count, string themes = "Family, All-Inclusive") =>
        JsonSerializer.Serialize(Enumerable.Range(0, count).Select(i => new
        {
            hotelCode = $"H{i}",
            hotelName = $"{Names[i]} All Inclusive",
            onlyHotelName = Names[i],
            destinationName = "Cancun",
            hotelThemes = themes,
            hotelRating = "4.5",
            packagePrice = (812 + i * 100).ToString(),
            nights = "7",
            departureDate = "2026-12-05",
            hotelAmenities = "Pool, Spa, Kids Club"
        }));

    private static PackageExtractionResult CancunInDecember() => new()
    {
        DestinationCode = "CUN",
        DestinationName = "Cancun",
        Month = "December"
    };

    private sealed class FakeAdvisor : IPackageAdvisor
    {
        public Func<AdvisorInput, CancellationToken, Task<string?>> Handler { get; set; } = (_, _) => Task.FromResult<string?>(Advice);

        public List<AdvisorInput> Inputs { get; } = new();

        public int Calls => Inputs.Count;

        public Task<string?> AdviseAsync(AdvisorInput input, CancellationToken cancellationToken = default)
        {
            Inputs.Add(input);
            return Handler(input, cancellationToken);
        }
    }

    private static OrchestratorHarness Harness(
        string foundJson,
        FakeAdvisor? advisor,
        bool enabled = true,
        TripPartyRead? read = null,
        ITripPartyReader? reader = null) =>
        new(
            UserIntent.Package,
            toolSource: ToolSource(foundJson),
            packageExtractService: new CountingPackageExtractService(CancunInDecember),
            partyReader: reader ?? new FakeTripPartyReader { Fixed = read ?? new TripPartyRead(Party.Family, null, null) },
            askParty: false,
            advisor: advisor,
            advisorEnabled: enabled);

    private static FakeMcpToolSource ToolSource(string foundJson)
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = foundJson;
        return tools;
    }

    private static async Task<JsonElement> Chat(OrchestratorHarness harness, string prompt = Prompt)
    {
        var (controller, _, _) = harness.Controller(CancellationToken.None);
        var result = await controller.Prompt(OrchestratorHarness.Request(prompt), CancellationToken.None);
        Assert.Equal(200, result.Status);
        return JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");
    }

    private static List<string?> OptionTexts(JsonElement data) =>
        data.GetProperty("followupOptions").EnumerateArray().Select(o => o.GetProperty("question").GetString()).ToList();

    // ---- AC20, AC21 ----

    [Fact]
    public async Task Results_ShouldOpenWithTheAdvisorsReply_AndKeepTheCardsAndChips()
    {
        // Arrange
        var advisor = new FakeAdvisor();
        var withAdvice = Harness(Found(9), advisor);
        var summaryOnly = Harness(Found(9), advisor: null, enabled: false);

        // Act
        var advised = await Chat(withAdvice);
        var baseline = await Chat(summaryOnly);

        // Assert
        Assert.Equal(Advice, advised.GetProperty("assistant").GetString());
        Assert.Equal(9, advised.GetProperty("packages").GetArrayLength());
        Assert.Equal(baseline.GetProperty("packages").GetRawText(), advised.GetProperty("packages").GetRawText());
        Assert.Equal(baseline.GetProperty("followUpQuestion").GetString(), advised.GetProperty("followUpQuestion").GetString());
        Assert.Equal(OptionTexts(baseline), OptionTexts(advised));
        Assert.StartsWith("Great news! I found 9 packages in Cancun", baseline.GetProperty("assistant").GetString());
        Assert.Equal(1, advisor.Calls);
    }

    [Fact]
    public async Task Results_ShouldGiveTheAdvisorSixFacts_ThePartyThemesAndSummary()
    {
        // Arrange
        var advisor = new FakeAdvisor();
        var harness = Harness(Found(9), advisor);

        // Act
        var data = await Chat(harness);

        // Assert
        var input = Assert.Single(advisor.Inputs);
        Assert.Equal(6, input.Packages.Count);
        Assert.Equal("a family with kids", input.Party);
        Assert.Equal("Family", input.Themes);
        Assert.False(input.FellBack);
        Assert.StartsWith("Great news! I found 9 packages in Cancun in December, starting from just $812 per person.", input.Summary);
        Assert.Equal(new[] { "Moon Palace", "Dreams", "Paradisus" }, input.UnshownHotelNames.Where(n => !n.Contains("All Inclusive")));
        Assert.Equal(9, data.GetProperty("packages").GetArrayLength());
    }

    [Fact]
    public async Task Results_ShouldGiveOneFactPerPackage_WhenThereAreTwo()
    {
        // Arrange
        var advisor = new FakeAdvisor();

        // Act
        await Chat(Harness(Found(2), advisor));

        // Assert
        Assert.Equal(2, Assert.Single(advisor.Inputs).Packages.Count);
    }

    [Fact]
    public async Task Results_ShouldTellTheAdvisorTheyFellBack_WhenTheThemeMatchedNothing()
    {
        // Arrange: a Couple is mapped to Romance, which none of these resorts has.
        var advisor = new FakeAdvisor();
        var harness = Harness(Found(3, themes: "All-Inclusive"), advisor, read: new TripPartyRead(Party.Couple, null, null));

        // Act
        var data = await Chat(harness);

        // Assert
        var input = Assert.Single(advisor.Inputs);
        Assert.True(input.FellBack);
        Assert.Equal("a couple", input.Party);
        Assert.Equal(3, data.GetProperty("packages").GetArrayLength());
    }

    // ---- AC23 ----

    [Fact]
    public async Task Results_ShouldShowTheSummaryAndTheCards_WhenTheAdvisorHasNoReply()
    {
        // Arrange
        var advisor = new FakeAdvisor { Handler = (_, _) => Task.FromResult<string?>(null) };

        // Act
        var data = await Chat(Harness(Found(9), advisor));

        // Assert
        Assert.StartsWith("Great news! I found 9 packages in Cancun in December, starting from just $812 per person.", data.GetProperty("assistant").GetString());
        Assert.Equal(9, data.GetProperty("packages").GetArrayLength());
        Assert.Equal(1, advisor.Calls);
    }

    [Fact]
    public async Task Results_ShouldPropagateCancellation_WhenTheCallerCancelsDuringTheAdvice()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new FakeAdvisor
        {
            Handler = async (_, token) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return Advice;
            }
        };
        var harness = Harness(Found(9), advisor);

        // Act
        var turn = harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), new RecordingChatEventSink(), caller.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await caller.CancelAsync();
        var failure = await Record.ExceptionAsync(() => turn.WaitAsync(TimeSpan.FromSeconds(5)));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
    }

    // ---- AC24 ----

    [Fact]
    public async Task Results_ShouldNotCallTheAdvisor_WhenItIsSwitchedOff()
    {
        // Arrange
        var advisor = new FakeAdvisor();
        var off = Harness(Found(9), advisor, enabled: false);
        // Today's path: an orchestrator built with no advisor and no advisor options at all.
        var none = Harness(Found(9), advisor: null, enabled: false);
        var offSink = new RecordingChatEventSink();
        var noneSink = new RecordingChatEventSink();

        // Act
        var response = await off.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), offSink, CancellationToken.None);
        await none.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), noneSink, CancellationToken.None);

        // Assert
        Assert.Equal(0, advisor.Calls);
        Assert.StartsWith("Great news! I found 9 packages in Cancun", response.Data.Assistant);
        Assert.Equal(Labels(noneSink), Labels(offSink));
        Assert.Equal(1, Labels(offSink).Count(l => l == "status:answering"));
    }

    // ---- AC26 ----

    [Fact]
    public async Task NoResults_ShouldNotCallTheAdvisor_AndKeepTheNoResultsReply()
    {
        // Arrange
        var advisor = new FakeAdvisor();

        // Act
        var data = await Chat(Harness("[]", advisor));

        // Assert
        Assert.Equal(0, advisor.Calls);
        Assert.StartsWith("I couldn't find any packages", data.GetProperty("assistant").GetString());
    }

    // ---- AC32 ----

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Couple;none")]
    public async Task Chat_ShouldAddTheDiagnosticPartyHeader_OnlyWhenSwitchedOn(bool on, string? expected)
    {
        // Arrange
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: ToolSource(Found(3)),
            packageExtractService: new CountingPackageExtractService(CancunInDecember),
            partyReader: new FakeTripPartyReader { Fixed = new TripPartyRead(Party.Couple, null, null) },
            partyDiagnosticHeader: on);
        var (controller, context, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Chat(OrchestratorHarness.Request("me and my wife, Cancun in December"), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(expected, context.Response.Headers.TryGetValue("X-Debug-Party", out var value) ? value.ToString() : null);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Chat_ShouldNotAddTheDiagnosticPartyHeader_OutsideTheLocalEnvironment(string environment)
    {
        // Arrange: the setting is on, but the host is not Local.
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: ToolSource(Found(3)),
            packageExtractService: new CountingPackageExtractService(CancunInDecember),
            partyReader: new FakeTripPartyReader { Fixed = new TripPartyRead(Party.Couple, null, null) },
            partyDiagnosticHeader: true,
            environmentName: environment);
        var (controller, context, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Chat(OrchestratorHarness.Request("me and my wife, Cancun in December"), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.False(context.Response.Headers.ContainsKey("X-Debug-Party"));
    }

    [Fact]
    public async Task Chat_ShouldSayNoneNone_WhenNothingWasRead()
    {
        // Arrange
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: ToolSource(Found(3)),
            packageExtractService: new CountingPackageExtractService(CancunInDecember),
            partyReader: new FakeTripPartyReader(),
            partyDiagnosticHeader: true);
        var (controller, context, _) = harness.Controller(CancellationToken.None);

        // Act
        await controller.Chat(OrchestratorHarness.Request("Cancun in December"), CancellationToken.None);

        // Assert
        Assert.Equal("none;none", context.Response.Headers["X-Debug-Party"].ToString());
    }

    // ---- AC27 ----

    [Fact]
    public async Task Logs_ShouldNotHoldGuestTextGeneratedTextOrTheParty()
    {
        // Arrange: a real reader and a real advisor over fake models, each with a capturing logger.
        const string userText = "SENTINEL-USER-77 Cancun in December with my family";
        var readerLogger = new TestLogger<TripPartyReaderOpenAI>();
        var advisorLogger = new TestLogger<PackageAdvisorOpenAI>();
        var readerCalls = 0;
        var reader = new TripPartyReaderOpenAI(
            new ReplyChatClient(_ => Task.FromResult(++readerCalls == 1
                ? """{"party":null,"occasion":null,"question":"SENTINEL-Q-88 Who is coming?"}"""
                : """{"party":"Family","occasion":"Birthday","question":null}""")),
            readerLogger);
        var advisor = new PackageAdvisorOpenAI(
            new ReplyChatClient("SENTINEL-ADVICE-42 Riu Cancun is a fine family pick."),
            Options.Create(new PackageAdvisorSettings()),
            advisorLogger);
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            toolSource: ToolSource(Found(3)),
            packageExtractService: new CountingPackageExtractService(CancunInDecember),
            partyReader: reader,
            askParty: true,
            advisor: advisor,
            advisorEnabled: true);

        // Act: the first turn asks the question; the party is then tapped, and typed, and the results get advice.
        var asked = await Chat(harness, userText);
        await Chat(harness, PackageParty.JustTwo);
        var advised = await Chat(harness, "SENTINEL-USER-78 it is for my daughter's birthday");

        // Assert
        Assert.Contains("SENTINEL-Q-88", asked.GetProperty("assistant").GetString());
        Assert.Equal(2, readerCalls);
        Assert.StartsWith("SENTINEL-ADVICE-42", advised.GetProperty("assistant").GetString());

        var lines = readerLogger.Entries.Select(e => e.Message)
            .Concat(advisorLogger.Entries.Select(e => e.Message))
            .Concat(harness.Logs.Where(l => l.Category == nameof(MCPClient.API.Intent.Root.ConversationStateManager)).Select(l => l.Message))
            .ToList();

        Assert.Contains(lines, l => l.StartsWith("Trip party step"));
        Assert.Contains(lines, l => l.StartsWith("Package advisor"));
        Assert.DoesNotContain(lines, l => l.Contains("SENTINEL"));
        Assert.DoesNotContain(lines, l => l.Contains("Family", StringComparison.OrdinalIgnoreCase)
            || l.Contains("Birthday", StringComparison.OrdinalIgnoreCase)
            || l.Contains("Couple", StringComparison.OrdinalIgnoreCase));
    }

    internal static List<string> Labels(RecordingChatEventSink sink) =>
        sink.Events.Select(e => e.Name switch
        {
            "status" => $"status:{e.Step}",
            "step" => $"step:{e.StepId}:{e.StepState}",
            _ => e.Name
        }).ToList();
}
