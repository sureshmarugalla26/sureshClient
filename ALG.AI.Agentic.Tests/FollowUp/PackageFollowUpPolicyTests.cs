using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0003 C2: the package follow-up question (call C) is skipped only when nothing reads it
/// (AC7), and the response is unchanged when it is (AC8).
/// </summary>
public sealed class PackageFollowUpPolicyTests
{
    private const string SessionId = StateManagerFactory.SessionId;

    // The request seeds OriginCode, so every row has at least one filled argument.
    public static TheoryData<PackageFollowUpPolicy, string, bool, int, int> Rows => new()
    {
        // policy, extraction, ReadyForMcp, FilledArguments, GenerateFollowUpAsync calls
        { PackageFollowUpPolicy.WhenUsed, "notReady1", false, 1, 1 },
        { PackageFollowUpPolicy.WhenUsed, "ready2", false, 2, 1 }, // destination but no "when": not ready
        { PackageFollowUpPolicy.WhenUsed, "ready4", true, 4, 0 },
        { PackageFollowUpPolicy.Never, "notReady1", false, 1, 0 },
        { PackageFollowUpPolicy.Never, "ready4", true, 4, 0 },
        { PackageFollowUpPolicy.Always, "notReady1", false, 1, 1 },
        { PackageFollowUpPolicy.Always, "ready4", true, 4, 1 }
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task BuildStateAsync_ShouldGenerateFollowUp_OnlyWhenUsed(
        PackageFollowUpPolicy policy, string extraction, bool ready, int filled, int expectedCalls)
    {
        // Arrange
        var factory = new StateManagerFactory(new GatedIntentService(UserIntent.Package), new CountingPackageExtractService(() => Extraction(extraction)), StateManagerFactory.Latency());
        var always = new StateManagerFactory(new GatedIntentService(UserIntent.Package), new CountingPackageExtractService(() => Extraction(extraction)), StateManagerFactory.Latency());

        // Act
        var state = await Build(factory, policy);
        var baseline = await Build(always, PackageFollowUpPolicy.Always);

        // Assert
        Assert.Equal(ready, state.ReadyForMcp);
        Assert.Equal(filled, state.FilledArguments);
        Assert.Equal(expectedCalls, factory.PackageExtract.FollowUpCalls);
        Assert.Equal(expectedCalls == 1 ? CountingPackageExtractService.FollowUpText : string.Empty, state.FollowUpQuestion);
        Assert.Equal(state.FollowUpQuestion, state.PackageParameters.Assistant);

        // Everything except Assistant equals the Always run with the same fake outputs.
        Assert.Equal(baseline.FilledArguments, state.FilledArguments);
        Assert.Equal(baseline.MissingArguments, state.MissingArguments);
        Assert.Equal(baseline.Mode, state.Mode);
        Assert.Equal(baseline.ReadyForMcp, state.ReadyForMcp);
        Assert.Equal(WithoutAssistant(baseline.PackageParameters), WithoutAssistant(state.PackageParameters));
        Assert.Equal(1, always.PackageExtract.FollowUpCalls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldClearFollowUp_ForReadyPackageTurnWithFourArguments()
    {
        // Arrange
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(CountingPackageExtractService.Ready),
            StateManagerFactory.Latency(skipFollowUp: true));

        // Act
        var state = (await factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;

        // Assert
        Assert.True(state.PackageState!.ReadyForMcp);
        Assert.Equal(4, state.PackageState.FilledArguments);
        Assert.Equal(string.Empty, state.FollowUpQuestion);
        Assert.Empty(state.FollowupOptions);
        Assert.Equal(0, factory.PackageExtract.FollowUpCalls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldLeaveFollowUpUnchanged_ForPowerReviewTurn()
    {
        // Arrange
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.PowerReview),
            new CountingPackageExtractService(CountingPackageExtractService.Ready),
            StateManagerFactory.Latency(skipFollowUp: true));
        var previousOptions = new List<FollowupOptions> { new() { Question = "Cancun" } };
        factory.Memory.Save(SessionId, new ConversationState
        {
            SessionId = SessionId,
            FollowUpQuestion = "Where to?",
            FollowupOptions = previousOptions
        });

        // Act
        var state = (await factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;

        // Assert
        Assert.Equal("Where to?", state.FollowUpQuestion);
        Assert.Same(previousOptions, state.FollowupOptions);
        Assert.Equal(string.Empty, state.PackageState!.FollowUpQuestion);
        Assert.Equal(0, factory.PackageExtract.FollowUpCalls);
    }

    private static Task<PackageConversationState> Build(StateManagerFactory factory, PackageFollowUpPolicy policy) =>
        factory.PackageStateManager.BuildStateAsync(
            SessionId,
            StateManagerFactory.Prompt,
            StateManagerFactory.Origin,
            factory.PackageStateManager.ExtractCurrentAsync(StateManagerFactory.Prompt),
            policy);

    private static PackageExtractionResult Extraction(string name) => name switch
    {
        "notReady1" => new PackageExtractionResult { Month = null },
        "ready2" => new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" },
        "ready4" => CountingPackageExtractService.Ready(),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    private static string WithoutAssistant(PackageExtractionResult parameters)
    {
        var json = JsonSerializer.SerializeToNode(parameters)!.AsObject();
        json.Remove(nameof(PackageExtractionResult.Assistant));
        return json.ToJsonString();
    }
}
