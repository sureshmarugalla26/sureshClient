using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.FollowUp;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Spec 0013, end to end through the real ChatController, AgentOrchestrator and ConversationStateManager
/// (the functional level this repo has): a detected service topic gets its fixed catalogue reply with
/// no extraction and no model answer, the conversation never dead-ends, and the deterministic package
/// rules still win over a topic.
/// </summary>
public sealed class ServiceRedirectFlowTests
{
    private const string WelcomeLine = "Welcome! Great to have you here.";
    private const string BeachQuestion = "Tell me a little about the kind of beach vacation you're in the mood for.";
    private const string NightsQuestion = "How many nights would you like to stay?";
    private static readonly string[] BeachOptions = ["A relaxing escape", "A family adventure", "An adults-only", "Something different"];
    private static readonly string[] NightsOptions = ["3 nights", "5 nights", "7 nights"];

    public static TheoryData<ServiceTopic> AllTopics => ServiceRedirectsTests.AllTopics;

    // A group label is only kept for a message that names a group, so that topic gets one.
    private static string GuestQuestion(ServiceTopic topic) =>
        topic == ServiceTopic.GroupBooking ? "a group trip for 15 people" : "a guest question";

    // ================================================================
    // AC1 / AC2 / AC9: every topic, both routes
    // ================================================================

    [Theory]
    [MemberData(nameof(AllTopics))]
    public async Task PromptRoute_ShouldReturnCatalogueReply_WhenTopicDetected(ServiceTopic topic)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, topic: topic);

        // Act
        var (status, data) = await Prompt(harness, GuestQuestion(topic));

        // Assert
        Assert.Equal(200, status);
        Assert.StartsWith(ServiceRedirectsTests.Expected(topic), data.Assistant, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllTopics))]
    public async Task StreamRoute_ShouldEndWithDoneCarryingCatalogueReply_WhenTopicDetected(ServiceTopic topic)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, topic: topic);

        // Act
        var frames = await Stream(harness, GuestQuestion(topic));

        // Assert: exactly one terminal event, and it is done.
        var done = Assert.Single(frames, f => f.Name == "done");
        Assert.Same(done, frames[^1]);
        Assert.DoesNotContain(frames, f => f.Name == "error");
        Assert.StartsWith(ServiceRedirectsTests.Expected(topic), done.Data.GetProperty("assistant").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StreamRoute_ShouldReportServiceIntentStep_WhenTopicDetected()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, topic: ServiceTopic.Cruises);

        // Act
        var frames = await Stream(harness, "any cruise deals?");

        // Assert
        var understood = Assert.Single(frames, f =>
            f.Name == "step"
            && f.Data.GetProperty("id").GetString() == "understand"
            && f.Data.GetProperty("state").GetString() == "done");
        Assert.Equal("service", understood.Data.GetProperty("detail").GetProperty("intent").GetString());
    }

    // ================================================================
    // AC5: no extraction and no model answer
    // ================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PromptRoute_ShouldSkipExtractionAndAnswerCall_WhenTopicDetected(bool speculate)
    {
        // Arrange: a stored, unsearched trip, and a message that trips the speculation gate.
        var latency = OrchestratorHarness.SwitchesOff();
        latency = new ChatLatencySettings
        {
            ToolCatalogRefreshInterval = latency.ToolCatalogRefreshInterval,
            SpeculativePackageExtraction = speculate,
            DeferResortAndMenuExtraction = latency.DeferResortAndMenuExtraction,
            SkipUnusedPackageFollowUp = latency.SkipUnusedPackageFollowUp
        };
        var memory = Seed(new ConversationState
        {
            Intent = UserIntent.Greeting,
            PackageState = new PackageConversationState { Destination = "Cancun", DestinationCode = "CUN", Month = "March" }
        });
        var before = Snapshot(memory);
        var harness = new OrchestratorHarness(UserIntent.General, latency: latency, memory: memory, topic: ServiceTopic.Cruises);

        // Act
        var (_, data) = await Prompt(harness, "any cruise deals for my trip?");

        // Assert
        Assert.Equal(ServiceRedirectsTests.Cruises, data.Assistant);
        Assert.Equal(before, Snapshot(memory));
        Assert.Equal(0, harness.PackageBuildCalls);
        Assert.Equal(0, harness.Inner.ResponseCalls + harness.Inner.StreamingCalls);
        Assert.Contains(speculate ? "speculation=miss" : "speculation=off", harness.Timings.Format(), StringComparison.Ordinal);
    }

    // ================================================================
    // AC6 / AC23 / AC25: package flow active (branch b)
    // ================================================================

    [Theory]
    [InlineData("do you sell travel insurance?", ServiceTopic.TravelInsurance, false)]
    [InlineData("I need to cancel my booking", ServiceTopic.CustomerSupport, false)]
    [InlineData("I need to cancel my booking", ServiceTopic.CustomerSupport, true)]
    public async Task PromptRoute_ShouldShowNoFollowUpsButKeepPendingQuestion_WhenPackageFlowActive(string message, ServiceTopic topic, bool partyPending)
    {
        // Arrange
        var memory = Seed(partyPending ? PartyPending() : NightsPending());
        var stored = memory.Get(OrchestratorHarness.SessionId)!;
        var question = stored.FollowUpQuestion;
        var options = stored.FollowupOptions.Select(o => o.Question).ToArray();
        var before = Snapshot(memory);
        var harness = new OrchestratorHarness(UserIntent.General, memory: memory, topic: topic);

        // Act
        var (_, data) = await Prompt(harness, message);

        // Assert: the static reply stands alone (no question, options or component on the response), and
        // the stored pending question and options are unchanged, so the trip resumes on the next turn.
        Assert.Equal(ServiceRedirectsTests.Expected(topic), data.Assistant);
        Assert.Equal(string.Empty, data.FollowUpQuestion);
        Assert.Empty(data.FollowupOptions);
        Assert.Null(data.FollowUpComponent);
        Assert.Equal(question, stored.FollowUpQuestion);
        Assert.Equal(options, stored.FollowupOptions.Select(o => o.Question));
        Assert.Equal(before, Snapshot(memory));
        Assert.Equal(0, harness.PackageBuildCalls);
        Assert.True(stored.ResumesPackage);
        Assert.Equal(1, stored.ResumeCount);
    }

    [Theory]
    [InlineData(UserIntent.General)]
    [InlineData(UserIntent.Package)]
    public async Task PromptRoute_ShouldRedirectToGroupTravel_WhenFreeTextPartyExceedsNine(UserIntent modelIntent)
    {
        // Arrange: the party question is pending; General reaches the heuristic party rule, Package "trust non-General".
        var memory = Seed(PartyPending());
        var before = Snapshot(memory);
        var harness = new OrchestratorHarness(modelIntent, memory: memory, topic: ServiceTopic.GroupBooking);

        // Act
        var (_, data) = await Prompt(harness, "me and 12 friends");

        // Assert
        Assert.Equal(ServiceRedirectsTests.GroupBooking, data.Assistant);
        Assert.Equal(before, Snapshot(memory));
        Assert.Equal(0, harness.PackageBuildCalls);
    }

    [Theory]
    [InlineData("Give famlity frined packages")]   // seen live: a misspelt "family friendly" read as a group
    [InlineData("family friendly packages")]
    [InlineData("packages for me and my friends")]
    public async Task PromptRoute_ShouldStayPackage_WhenGroupBookingIsLabelledWithoutAGroup(string message)
    {
        // Arrange: a model labels the message GroupBooking, but it names no group and no party over nine.
        var harness = new OrchestratorHarness(UserIntent.Package, topic: ServiceTopic.GroupBooking);

        // Act
        var (_, data) = await Prompt(harness, message);

        // Assert
        Assert.NotEqual(ServiceRedirectsTests.GroupBooking, data.Assistant);
        Assert.Equal(1, harness.PackageBuildCalls);
    }

    [Theory]
    [InlineData("A family adventure", UserIntent.Package)]   // seen live: the welcome chip sent to group travel
    [InlineData("A family adventure", UserIntent.General)]
    [InlineData("A relaxing escape", UserIntent.Package)]
    [InlineData("An adults-only", UserIntent.Package)]
    public async Task PromptRoute_ShouldStayPackage_WhenWelcomeChipIsLabelledGroupBooking(string chip, UserIntent modelIntent)
    {
        // Arrange: the welcome question is showing and a model labels the picked chip GroupBooking.
        var memory = Seed(new ConversationState { Intent = UserIntent.Greeting });
        var harness = new OrchestratorHarness(modelIntent, memory: memory, topic: ServiceTopic.GroupBooking);

        // Act
        var (_, data) = await Prompt(harness, chip);

        // Assert: no group-travel reply; the turn keeps the model's own intent.
        Assert.NotEqual(ServiceRedirectsTests.GroupBooking, data.Assistant);
        Assert.Equal(modelIntent, memory.Get(OrchestratorHarness.SessionId)!.Intent);
    }

    [Fact]
    public async Task PromptRoute_ShouldAppendOpenQuestionSuffix_WhenNothingPending()
    {
        // Arrange: the flow is active, the search ran, and no options or component are showing.
        var memory = Seed(new ConversationState
        {
            Intent = UserIntent.Package,
            PackageState = new PackageConversationState { Destination = "Cancun", ReadyForMcp = true, PackageSearched = true }
        });
        var harness = new OrchestratorHarness(UserIntent.General, memory: memory, topic: ServiceTopic.Cruises);

        // Act
        var (_, data) = await Prompt(harness, "do you do cruises?");

        // Assert
        Assert.Equal(ServiceRedirectsTests.Cruises + ConversationResume.OpenQuestionSuffix, data.Assistant);
        Assert.Empty(data.FollowupOptions);
    }

    // ================================================================
    // AC7 / AC20: no active flow (branches d and c)
    // ================================================================

    [Fact]
    public async Task PromptRoute_ShouldShowNoFollowUps_WhenNoTripExists()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.General, topic: ServiceTopic.Dominica);

        // Act
        var (_, data) = await Prompt(harness, "packages to Dominica?");

        // Assert: the static reply alone, with no follow-up question or options, and none stored for a later turn.
        Assert.StartsWith(ServiceRedirectsTests.Dominica, data.Assistant, StringComparison.Ordinal);
        Assert.Equal(string.Empty, data.FollowUpQuestion);
        Assert.Empty(data.FollowupOptions);
        Assert.Null(data.FollowUpComponent);
        var stored = harness.Memory.Get(OrchestratorHarness.SessionId)!;
        Assert.Equal(string.Empty, stored.FollowUpQuestion);
        Assert.Empty(stored.FollowupOptions);
    }

    [Fact]
    public async Task PromptRoute_ShouldShowNoChipsButKeepStoredChips_WhenSearchedTripButNoActiveFlow()
    {
        // Arrange: a resort question after a searched trip; its chips are showing.
        var memory = Seed(new ConversationState
        {
            Intent = UserIntent.Resort,
            ResumesPackage = false,
            PackageState = new PackageConversationState { Destination = "Cancun", ReadyForMcp = true, PackageSearched = true },
            FollowUpQuestion = "Want to know more about this resort?",
            FollowupOptions = [new FollowupOptions { Question = "Pools" }, new FollowupOptions { Question = "Dining" }]
        });
        var before = Snapshot(memory);
        var harness = new OrchestratorHarness(UserIntent.General, memory: memory, topic: ServiceTopic.GroundTransportation);

        // Act
        var (_, data) = await Prompt(harness, "how do I get from the airport?");

        // Assert
        Assert.Equal(ServiceRedirectsTests.GroundTransportation, data.Assistant);
        Assert.Empty(data.FollowupOptions);
        Assert.Equal(before, Snapshot(memory));
        var stored = memory.Get(OrchestratorHarness.SessionId)!;
        Assert.Equal(new[] { "Pools", "Dining" }, stored.FollowupOptions.Select(o => o.Question));
        Assert.False(stored.ResumesPackage);
        Assert.Equal(1, stored.ResumeCount);
    }

    // ================================================================
    // AC11 / AC21 / AC26: what a topic never overrides
    // ================================================================

    public static TheoryData<string, ServiceTopic> DeterministicRules => new()
    {
        { "ownChip", ServiceTopic.Cruises },
        { "ownChip", ServiceTopic.GroupBooking },
        { "followUpAnswer", ServiceTopic.Cruises },
        { "followUpAnswer", ServiceTopic.GroupBooking },
        { "somethingDifferent", ServiceTopic.Cruises },
        { "somethingDifferent", ServiceTopic.GroupBooking }
    };

    [Theory]
    [MemberData(nameof(DeterministicRules))]
    public async Task PromptRoute_ShouldStayPackage_WhenDeterministicRuleMatchesDespiteTopic(string rule, ServiceTopic topic)
    {
        // Arrange
        var (memory, message) = rule switch
        {
            "ownChip" => (OrchestratorHarness.NewMemory(), PackageParty.Skip),
            "followUpAnswer" => (Seed(NightsPending()), "5 nights"),
            _ => (Seed(new ConversationState { Intent = UserIntent.Greeting }), "Something different")
        };
        var harness = new OrchestratorHarness(UserIntent.General, memory: memory, topic: topic);

        // Act
        var (_, data) = await Prompt(harness, message);

        // Assert
        Assert.Equal(UserIntent.Package, memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.Equal(1, harness.PackageBuildCalls);
        Assert.DoesNotContain(ServiceRedirectsTests.Expected(topic), data.Assistant ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllTopics))]
    public async Task PromptRoute_ShouldIgnoreTopic_WhenRedirectsDisabled(ServiceTopic topic)
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting, topic: topic, redirect: new ServiceRedirectSettings { Enabled = false });

        // Act
        var (_, data) = await Prompt(harness, "hello there");

        // Assert: routed exactly as with no topic.
        Assert.Equal(WelcomeLine, data.Assistant);
        Assert.Equal(UserIntent.Greeting, harness.Memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.DoesNotContain(ServiceRedirectsTests.Expected(topic), data.Assistant ?? string.Empty, StringComparison.Ordinal);
    }

    public static TheoryData<UserIntent, UserIntent, ServiceTopic> SomethingDifferentCases()
    {
        // Spec 0013 rev 6: stored redirect/OutOfScope/Greeting × model label × topic; always Package.
        var data = new TheoryData<UserIntent, UserIntent, ServiceTopic>();
        foreach (var previous in new[] { UserIntent.ServiceRedirect, UserIntent.OutOfScope, UserIntent.Greeting })
        {
            foreach (var model in new[] { UserIntent.General, UserIntent.Package })
            {
                foreach (var topic in new[] { ServiceTopic.None, ServiceTopic.Cruises })
                {
                    data.Add(previous, model, topic);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SomethingDifferentCases))]
    public async Task PromptRoute_ShouldStartPackage_WhenSomethingDifferentAfterRedirect(UserIntent previous, UserIntent modelIntent, ServiceTopic topic)
    {
        // Arrange: the previous turn showed the first-visit question and chips.
        var memory = Seed(new ConversationState
        {
            Intent = previous,
            FollowUpQuestion = BeachQuestion,
            FollowupOptions = BeachOptions.Select(o => new FollowupOptions { Question = o }).ToList()
        });
        var harness = new OrchestratorHarness(modelIntent, memory: memory, topic: topic);

        // Act
        var (_, data) = await Prompt(harness, "Something different");

        // Assert
        Assert.Equal(UserIntent.Package, memory.Get(OrchestratorHarness.SessionId)!.Intent);
        Assert.Equal(1, harness.PackageBuildCalls);
        Assert.DoesNotContain(ServiceRedirectsTests.Cruises, data.Assistant ?? string.Empty, StringComparison.Ordinal);
    }

    // ================================================================
    // SCAFFOLD
    // ================================================================

    private static ConversationState NightsPending() => new()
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
        FollowUpQuestion = NightsQuestion,
        FollowupOptions = NightsOptions.Select(o => new FollowupOptions { Question = o }).ToList()
    };

    private static ConversationState PartyPending() => new()
    {
        Intent = UserIntent.Package,
        PackageState = new PackageConversationState
        {
            Destination = "Cancun",
            DestinationCode = "CUN",
            Month = "March",
            Nights = "5",
            ReadyForMcp = false,
            PartyAsked = true
        },
        FollowUpQuestion = PackageParty.FallbackQuestion,
        FollowupOptions = PackageParty.Options.Select(o => new FollowupOptions { Question = o }).ToList()
    };

    private static ConversationStateMemory Seed(ConversationState state)
    {
        var memory = OrchestratorHarness.NewMemory();
        state.SessionId = OrchestratorHarness.SessionId;
        memory.Save(OrchestratorHarness.SessionId, state);
        return memory;
    }

    /// <summary>The stored trip, serialized: compared before and after to prove the turn left it alone.</summary>
    private static string Snapshot(ConversationStateMemory memory) =>
        JsonSerializer.Serialize(memory.Get(OrchestratorHarness.SessionId)?.PackageState);

    private static async Task<(int Status, ChatResponseData Data)> Prompt(OrchestratorHarness harness, string message)
    {
        var (controller, _, _) = harness.Controller(CancellationToken.None);
        var result = await controller.Prompt(OrchestratorHarness.Request(message), CancellationToken.None);
        return (result.Status, Assert.IsType<ChatResponseData>(result.Data));
    }

    private static async Task<List<Frame>> Stream(OrchestratorHarness harness, string message)
    {
        var (controller, _, body) = harness.Controller(CancellationToken.None);
        await controller.Stream(OrchestratorHarness.Request(message));
        return Frames(body);
    }

    /// <summary>Parses the SSE body; payloads are read as JSON because the serializer escapes &lt;, ' and ’.</summary>
    private static List<Frame> Frames(MemoryStream body) =>
        Encoding.UTF8.GetString(body.ToArray())
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(raw => !raw.StartsWith(':'))
            .Select(raw =>
            {
                var lines = raw.Split('\n');
                var data = lines[1]["data: ".Length..];
                return new Frame(lines[0]["event: ".Length..], JsonDocument.Parse(data).RootElement.Clone());
            })
            .ToList();

    private sealed record Frame(string Name, JsonElement Data);
}
