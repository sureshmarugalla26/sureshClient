using System.Text.Json;
using ALG.AI.Agentic.Tests.FollowUp;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Passport questions, end to end through the real ChatController, AgentOrchestrator and
/// ConversationStateManager: the fixed travel-document answer whatever the intent model calls the
/// message, no package extraction or search, and the trip left as it was.
/// </summary>
public sealed class PassportQuestionFlowTests
{
    [Theory]
    [InlineData(UserIntent.General)]
    [InlineData(UserIntent.Package)]      // the model reads the place as a trip request
    [InlineData(UserIntent.OutOfScope)]   // the model reads an unlisted place as off-topic
    public async Task PromptRoute_ShouldGiveTheUsviLine_WhenAskedWithNoTrip(UserIntent modelIntent)
    {
        // Arrange
        var harness = new OrchestratorHarness(modelIntent);

        // Act
        var data = await Prompt(harness, "Do I need a passport for the US Virgin Islands?");

        // Assert: the business's exact wording, then the trending destinations to lead on.
        Assert.Equal(TravelDocuments.UsVirginIslandsLine, data.Assistant);
        Assert.Equal(ConversationResume.TrendingQuestion, data.FollowUpQuestion);
        Assert.Equal(PackageVocabulary.TrendingDestinations, data.FollowupOptions.Select(o => o.Question));
        Assert.Equal(0, harness.PackageBuildCalls);
    }

    [Fact]
    public async Task PromptRoute_ShouldSayNotRequired_WhenPuertoRicoIsAsked()
    {
        var harness = new OrchestratorHarness(UserIntent.Package);

        var data = await Prompt(harness, "Do I need a passport for Puerto Rico?");

        Assert.Equal(TravelDocuments.PuertoRicoLine, data.Assistant);
        Assert.Equal(0, harness.PackageBuildCalls);
    }

    [Fact]
    public async Task PromptRoute_ShouldAnswerForTheTripAndKeepIt_WhenAskedMidTrip()
    {
        // Arrange: a Cancun trip with the nights question pending.
        var memory = Seed(new ConversationState
        {
            Intent = UserIntent.Package,
            PackageState = new PackageConversationState
            {
                Destination = "Cancun",
                DestinationCode = "CUN",
                Month = "March",
                ReadyForMcp = false,
                MissingArguments = ["Nights"]
            },
            FollowUpQuestion = "How many nights would you like to stay?",
            FollowupOptions = [new FollowupOptions { Question = "3 nights" }, new FollowupOptions { Question = "5 nights" }]
        });
        var before = Snapshot(memory);
        var harness = new OrchestratorHarness(UserIntent.General, memory: memory);

        // Act
        var data = await Prompt(harness, "Do I need a passport?");

        // Assert
        Assert.StartsWith("Yes, a valid U.S. passport is required for travel to Cancun.", data.Assistant, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(memory));
        Assert.Equal(0, harness.PackageBuildCalls);
        Assert.Equal("How many nights would you like to stay?", data.FollowUpQuestion);
        var stored = memory.Get(OrchestratorHarness.SessionId)!;
        Assert.Equal("How many nights would you like to stay?", stored.FollowUpQuestion);
    }

    [Fact]
    public async Task PromptRoute_ShouldKeepThePackageFlow_WhenThePassportQuestionComesWithATripRequest()
    {
        var harness = new OrchestratorHarness(UserIntent.Package);

        var data = await Prompt(harness, "Cancun packages in March, do I need a passport?");

        Assert.NotEqual(TravelDocuments.GeneralLine, data.Assistant);
        Assert.Equal(1, harness.PackageBuildCalls);
    }

    [Fact]
    public async Task PromptRoute_ShouldKeepTheServiceRedirect_WhenTheGateFoundATopic()
    {
        // Existing behaviour: a Canada question gets the Canada reply, not the passport one.
        var harness = new OrchestratorHarness(UserIntent.General, topic: ServiceTopic.CanadaPackages);

        var data = await Prompt(harness, "Do I need a passport for Toronto?");

        Assert.StartsWith(ServiceRedirectsTests.Expected(ServiceTopic.CanadaPackages), data.Assistant, StringComparison.Ordinal);
    }

    private static ConversationStateMemory Seed(ConversationState state)
    {
        var memory = OrchestratorHarness.NewMemory();
        state.SessionId = OrchestratorHarness.SessionId;
        memory.Save(OrchestratorHarness.SessionId, state);
        return memory;
    }

    private static string Snapshot(ConversationStateMemory memory) =>
        JsonSerializer.Serialize(memory.Get(OrchestratorHarness.SessionId)?.PackageState);

    private static async Task<ChatResponseData> Prompt(OrchestratorHarness harness, string message)
    {
        var (controller, _, _) = harness.Controller(CancellationToken.None);
        var result = await controller.Prompt(OrchestratorHarness.Request(message), CancellationToken.None);
        return Assert.IsType<ChatResponseData>(result.Data);
    }
}
