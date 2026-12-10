using ALG.AI.Agentic.Tests.Streaming;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Streaming;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>Spec 0003 rev 6 AC19: the speculation gate (C4 rule 0) truth table and its effect.</summary>
public sealed class PackageSpeculationGateTests
{
    [Theory]
    [InlineData(UserIntent.Package, "hi")]
    [InlineData(UserIntent.Package, "does the resort have a spa?")]
    [InlineData(UserIntent.PowerReview, "hi")]
    [InlineData(UserIntent.PowerReview, "what time is check-in?")]
    public void ShouldSpeculate_ShouldBeTrue_WhenPreviousTurnWasPackageOrPowerReview(UserIntent previous, string prompt)
    {
        // Act / Assert
        Assert.True(PackageSpeculationGate.ShouldSpeculate(previous, prompt));
    }

    public static TheoryData<UserIntent?> OtherPreviousIntents => new() { UserIntent.General, UserIntent.Greeting, null };

    public static IEnumerable<object?[]> SignalRows()
    {
        string[] trueRows =
        {
            "Cancun in March for 5 nights", "5 nights", "under $2000", "12/20", "all-inclusive getaway",
            // one row per signal family, beyond the spec's minimum list
            "sometime in dec", "may 5 please", "May for a week", "2 weeks somewhere warm", "3 days",
            "around 1500 usd", "budget 1800", "cheap 900 options", "leaving 2027-03-14", "on the 14th",
            "a package", "any deals", "I want to fly", "a trip", "all inclusive resorts", "family vacation"
        };
        string[] falseRows =
        {
            "hi", "hello there", "what time is check-in?", "does the resort have a spa?", "may I ask something",
            "Cancun?", "tell me about the pools", "marching band", "is it under construction", "decent food?"
        };

        foreach (var previous in new UserIntent?[] { UserIntent.General, UserIntent.Greeting, null })
        {
            foreach (var prompt in trueRows) yield return new object?[] { previous, prompt, true };
            foreach (var prompt in falseRows) yield return new object?[] { previous, prompt, false };
        }
    }

    [Theory]
    [MemberData(nameof(SignalRows))]
    public void ShouldSpeculate_ShouldFollowTripSignals_ForOtherPreviousIntents(UserIntent? previous, string prompt, bool expected)
    {
        // Act / Assert
        Assert.Equal(expected, PackageSpeculationGate.ShouldSpeculate(previous, prompt));
    }

    [Fact]
    public void ShouldSpeculate_ShouldBeFalse_ForEmptyPrompt()
    {
        Assert.False(PackageSpeculationGate.ShouldSpeculate(null, ""));
    }

    [Theory]
    [InlineData(UserIntent.General)]
    [InlineData(UserIntent.Greeting)]
    public async Task HandleAsync_ShouldNotStartCallB_AndKeepSequence_WhenGateIsFalse(UserIntent intent)
    {
        // Arrange: switch ON, but "hi" carries no trip signal and there is no previous turn.
        var onExtract = new CountingPackageExtractService(CountingPackageExtractService.Ready);
        var offExtract = new CountingPackageExtractService(CountingPackageExtractService.Ready);
        var on = new OrchestratorHarness(intent, OrchestratorHarness.AnswerScript("{\"answer\":\"Hello.\"}"),
            latency: StateManagerFactory.Latency(speculate: true), packageExtractService: onExtract);
        var off = new OrchestratorHarness(intent, OrchestratorHarness.AnswerScript("{\"answer\":\"Hello.\"}"),
            latency: StateManagerFactory.Latency(speculate: false), packageExtractService: offExtract);
        var onSink = new RecordingChatEventSink();
        var offSink = new RecordingChatEventSink();

        // Act
        await on.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, "hi", OrchestratorHarness.Origin, OrchestratorHarness.Request("hi"), onSink, CancellationToken.None);
        await off.Orchestrator.HandleAsync(OrchestratorHarness.SessionId, "hi", OrchestratorHarness.Origin, OrchestratorHarness.Request("hi"), offSink, CancellationToken.None);

        // Assert
        Assert.Equal(0, onExtract.ExtractCalls);
        Assert.Equal(Sequence(offSink), Sequence(onSink));
        Assert.DoesNotContain("speculation=miss", on.Timings.Format(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldStillExtractSequentially_WhenGateIsFalseButIntentIsPackage()
    {
        // Arrange: a destination-only prompt misses the gate; the turn stays correct.
        var order = new List<string>();
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready) { Order = order };
        var factory = new StateManagerFactory(new GatedIntentService(UserIntent.Package) { Order = order }, extract, StateManagerFactory.Latency(speculate: true));

        // Act
        var build = await factory.StateManager.BuildStateAsync(StateManagerFactory.SessionId, "Cancun?", StateManagerFactory.Origin, new NullChatEventSink());

        // Assert
        Assert.Equal(new[] { "intent-completed", "extract-started" }, order);
        Assert.True(build.State.PackageState!.ReadyForMcp);
    }

    private static List<string> Sequence(RecordingChatEventSink sink) => sink.Events.Select(e => e.Name switch
    {
        "status" => $"status:{e.Step}",
        "step" => $"step:{e.StepId}:{e.StepState}",
        _ => e.Name
    }).ToList();
}
