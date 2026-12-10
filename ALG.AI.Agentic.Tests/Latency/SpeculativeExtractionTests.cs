using ALG.AI.Agentic.Tests.Streaming;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.Logging;

namespace ALG.AI.Agentic.Tests.Latency;

/// <summary>
/// Spec 0003 C4: package call B starts in parallel with intent (AC9); a miss or any other non-hit
/// exit cancels and discards it without waiting (AC10).
/// </summary>
public sealed class SpeculativeExtractionTests
{
    private const string SessionId = StateManagerFactory.SessionId;
    private const string DiscardedLine = "Speculative package extraction discarded.";

    [Fact]
    public async Task BuildStateAsync_ShouldOverlapIntentAndExtraction_WhenSpeculationOn()
    {
        // Arrange: intent answers only after package extraction has started (5 s test timeout).
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready);
        var intent = new GatedIntentService(UserIntent.Package, extract.ExtractStarted.Task, TimeSpan.FromSeconds(5));
        var factory = new StateManagerFactory(intent, extract, StateManagerFactory.Latency(speculate: true));

        // Act
        var build = await factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, new NullChatEventSink());

        // Assert
        Assert.Equal(UserIntent.Package, build.State.Intent);
        Assert.Equal(1, extract.ExtractCalls);
        Assert.True(build.State.PackageState!.ReadyForMcp);
        Assert.Contains("speculation=hit", factory.Timings.Format(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldTimeOut_WhenSpeculationOff()
    {
        // Arrange: the same gate as above. Sequential code (today's) cannot start the extraction
        // before intent completes, so the intent fake's wait times out. A short timeout keeps the
        // suite fast; it is a guaranteed miss, not a race.
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready);
        var intent = new GatedIntentService(UserIntent.Package, extract.ExtractStarted.Task, TimeSpan.FromMilliseconds(200));
        var factory = new StateManagerFactory(intent, extract, StateManagerFactory.Latency(speculate: false));

        // Act
        var exception = await Record.ExceptionAsync(() =>
            factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, new NullChatEventSink()));

        // Assert
        Assert.IsType<TimeoutException>(exception);
        Assert.Equal(0, extract.ExtractCalls);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldStartExtractionAfterIntent_WhenSpeculationOff()
    {
        // Arrange
        var order = new List<string>();
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready) { Order = order };
        var intent = new GatedIntentService(UserIntent.Package) { Order = order };
        var factory = new StateManagerFactory(intent, extract, StateManagerFactory.Latency(speculate: false));

        // Act
        await factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, new NullChatEventSink());

        // Assert
        Assert.Equal(new[] { "intent-completed", "extract-started" }, order);
        Assert.Contains("speculation=off", factory.Timings.Format(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldDiscardWithoutWaiting_WhenIntentIsResort()
    {
        // Arrange: the speculative extraction never completes until the test releases it.
        var release = new TaskCompletionSource();
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready) { ExtractGate = release.Task };
        var resort = new CountingResortStateManager();
        var factory = new StateManagerFactory(new GatedIntentService(UserIntent.Resort), extract, StateManagerFactory.Latency(speculate: true), resort);
        var previousPackage = new PackageConversationState { SessionId = SessionId, Destination = "Aruba", FilledArguments = 2 };
        factory.Memory.Save(SessionId, new ConversationState { SessionId = SessionId, PackageState = previousPackage });

        // Act
        var build = await factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, new NullChatEventSink());

        // Assert: returned without waiting; the speculative token is cancelled; nothing discarded yet.
        Assert.False(release.Task.IsCompleted);
        Assert.True(extract.ExtractToken.IsCancellationRequested);
        Assert.DoesNotContain(factory.Logger.Entries, e => e.Message.StartsWith(DiscardedLine, StringComparison.Ordinal));
        Assert.Same(previousPackage, build.State.PackageState);
        Assert.Equal("Aruba", previousPackage.Destination);
        Assert.Equal(2, previousPackage.FilledArguments);
        Assert.Equal(1, resort.Calls);
        Assert.Contains("speculation=miss", factory.Timings.Format(), StringComparison.Ordinal);

        // After release, the discard continuation observes it.
        release.SetResult();
        await Eventually.TrueAsync(() => factory.Logger.Entries.Any(e => e.Level == LogLevel.Debug && e.Message.StartsWith(DiscardedLine, StringComparison.Ordinal)), "the discarded line");
        Assert.Same(previousPackage, factory.Memory.Get(SessionId)!.PackageState);
    }

    [Fact]
    public async Task BuildStateAsync_ShouldDiscardSpeculation_WhenExtractingStatusThrows()
    {
        // Arrange: e.g. a cancelled stream: the sink throws on status extracting.
        var release = new TaskCompletionSource();
        var extract = new CountingPackageExtractService(CountingPackageExtractService.Ready) { ExtractGate = release.Task };
        var factory = new StateManagerFactory(new GatedIntentService(UserIntent.Package), extract, StateManagerFactory.Latency(speculate: true));
        var sinkFailure = new OperationCanceledException("stream gone");
        var sink = new RecordingChatEventSink(onWrite: e =>
        {
            if (e.Step == "extracting")
            {
                throw sinkFailure;
            }
        });

        // Act
        var exception = await Record.ExceptionAsync(() =>
            factory.StateManager.BuildStateAsync(SessionId, StateManagerFactory.Prompt, StateManagerFactory.Origin, sink));

        // Assert
        Assert.Same(sinkFailure, exception);
        Assert.True(extract.ExtractToken.IsCancellationRequested);
        Assert.DoesNotContain(factory.Logger.Entries, e => e.Message.StartsWith(DiscardedLine, StringComparison.Ordinal));

        release.SetResult();
        await Eventually.TrueAsync(() => factory.Logger.Entries.Any(e => e.Level == LogLevel.Debug && e.Message.StartsWith(DiscardedLine, StringComparison.Ordinal)), "the discarded line");
    }

    [Fact]
    public async Task BuildStateAsync_ShouldUseSpeculation_WhenGeneralResolvesToPackage()
    {
        // Arrange: a pending package question turns a General intent into Package.
        var extract = new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN", DestinationName = "Cancun" });
        var factory = new StateManagerFactory(new GatedIntentService(UserIntent.General), extract, StateManagerFactory.Latency(speculate: true));
        factory.Memory.Save(SessionId, new ConversationState
        {
            SessionId = SessionId,
            Intent = UserIntent.Package,
            PackageState = new PackageConversationState
            {
                SessionId = SessionId,
                ReadyForMcp = false,
                MissingArguments = new List<string> { "Destination" }
            }
        });

        // Act
        var build = await factory.StateManager.BuildStateAsync(SessionId, "Cancun", StateManagerFactory.Origin, new NullChatEventSink());

        // Assert
        Assert.Equal(UserIntent.Package, build.State.Intent);
        Assert.Equal("CUN", build.State.PackageState!.DestinationCode);
        Assert.Equal(1, extract.ExtractCalls);
        Assert.False(extract.ExtractToken.IsCancellationRequested);
        Assert.DoesNotContain(factory.Logger.Entries, e => e.Message.StartsWith(DiscardedLine, StringComparison.Ordinal));
        Assert.Contains($"{TurnSteps.SpeculationMark}={TurnSteps.Hit}", factory.Timings.Format(), StringComparison.Ordinal);
    }

    // ---- Spec 0010 AC11 ----

    private const string SeedPrompt = "Cancun in December";

    private static readonly PackageExtractionResult CancunInDecember = new()
    {
        DestinationCode = "CUN",
        DestinationName = "Cancun",
        Month = "December"
    };

    // The party reader returns null for the seed prompt and a party for anything else, so a leaked
    // prestart would change Party, and the party question is asked on the seed turn.
    private static (StateManagerFactory Factory, Queue<UserIntent> Intents) PartyPending()
    {
        var intents = new Queue<UserIntent>([UserIntent.Package]);
        var reader = new ALG.AI.Agentic.Tests.FollowUp.FakeTripPartyReader
        {
            Custom = (context, _) => Task.FromResult<TripPartyRead?>(
                context.Message == SeedPrompt ? null : new TripPartyRead(Party.Friends, null, null))
        };
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => CancunInDecember),
            StateManagerFactory.Latency(speculate: true),
            partyReader: reader,
            askParty: true);

        return (factory, intents);
    }

    private static async Task<ConversationState> Say(StateManagerFactory factory, string prompt) =>
        (await factory.StateManager.BuildStateAsync(SessionId, prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;

    [Theory]
    [InlineData("hi", UserIntent.Greeting)]
    [InlineData("Who is modi", UserIntent.OutOfScope)]
    [InlineData("Start a new trip", null)]
    public async Task BuildStateAsync_ShouldDiscardSpeculation_OnInterruption(string prompt, UserIntent? classified)
    {
        // Arrange: the party question is pending after the seed turn.
        var (factory, intents) = PartyPending();
        var seeded = await Say(factory, SeedPrompt);
        Assert.Null(seeded.PackageState!.Party);

        if (classified is { } intent)
        {
            intents.Enqueue(intent);
        }

        // Act
        var state = await Say(factory, prompt);

        // Assert: the speculative call B and the party read were discarded, never applied.
        Assert.Contains($"{TurnSteps.SpeculationMark}={TurnSteps.Miss}", factory.Timings.Format(), StringComparison.Ordinal);

        if (classified is null)
        {
            Assert.Null(state.PackageState);
            Assert.Equal(UserIntent.Greeting, state.Intent);
        }
        else
        {
            Assert.Null(state.PackageState!.Party);
            Assert.Equal("CUN", state.PackageState.DestinationCode);
        }
    }

    [Fact]
    public async Task BuildStateAsync_ShouldSpeculate_OnTurnAfterResume()
    {
        // Arrange: seed, then "hi" (a resume).
        var (factory, intents) = PartyPending();
        await Say(factory, SeedPrompt);
        intents.Enqueue(UserIntent.Greeting);
        await Say(factory, "hi");
        Assert.Contains($"{TurnSteps.SpeculationMark}={TurnSteps.Miss}", factory.Timings.Format(), StringComparison.Ordinal);

        // Act: a prompt with no trip signal still speculates, as after a Package turn.
        intents.Enqueue(UserIntent.Package);
        var state = await Say(factory, "just me");

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Contains($"{TurnSteps.SpeculationMark}={TurnSteps.Hit}", factory.Timings.Format(), StringComparison.Ordinal);
    }
}
