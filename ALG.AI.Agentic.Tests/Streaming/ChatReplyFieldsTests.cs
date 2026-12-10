using System.Text.Json;
using ALG.AI.Agentic.Tests.Advisor;
using ALG.AI.Agentic.Tests.FollowUp;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient;
using MCPClient.API.Intent.Models;
using MCPClient.API.Models.Chat;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;
using ChatApiResponse = MCPClient.API.Models.Chat.ChatResponse;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Spec 0012 AC1, AC2, AC4, AC5: the reply fields the split dropped (resortContent, powerPackages,
/// isPowerReviewFlag), package excursions, and the saved-history rule. Real orchestrator and controller
/// over a <see cref="FakeMcpToolSource"/>; the tool results are what the server returns.
/// </summary>
public sealed class ChatReplyFieldsTests
{
    private const string Prompt = "Tell me about this resort";

    // A resort answer as the server's GetResortContent returns it (section keys in camelCase).
    private const string ResortWithContent =
        "{\"response\":\"Resort content retrieved successfully.\",\"content\":{"
        + "\"basicInfo\":{\"hotelCode\":\"DSP\",\"destinationCode\":\"PUJ\",\"hotelName\":\"Dreams Sands\"},"
        + "\"details\":{\"hotel policies\":\"No smoking\"},"
        + "\"aboutHotel\":\"A lovely place\"}}";

    private static IReadOnlyList<IReadOnlyList<ChatResponseUpdate>> ToolThenAnswer(string tool, string answer) =>
        new IReadOnlyList<ChatResponseUpdate>[]
        {
            new List<ChatResponseUpdate>
            {
                new(ChatRole.Assistant, new List<AIContent>
                {
                    new FunctionCallContent("t1", tool, new Dictionary<string, object?> { ["hotelCode"] = "DSP" })
                }) { MessageId = "m1" }
            },
            new List<ChatResponseUpdate>
            {
                new(ChatRole.Assistant, JsonSerializer.Serialize(new { answer })) { MessageId = "a1" }
            }
        };

    private static OrchestratorHarness ResortTurn(string resortJson)
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.ResortJson = resortJson;

        return new OrchestratorHarness(UserIntent.General, ToolThenAnswer(FakeMcpToolSource.ResortTool, "It is lovely."), toolSource: tools);
    }

    private static async Task<(ChatApiResponse Response, RecordingChatEventSink Sink)> Stream(OrchestratorHarness harness)
    {
        var sink = new RecordingChatEventSink();
        var response = await harness.Orchestrator.HandleAsync(
            OrchestratorHarness.SessionId, Prompt, OrchestratorHarness.Origin, OrchestratorHarness.Request(Prompt), sink, CancellationToken.None);

        return (response, sink);
    }

    private static JsonElement Done(RecordingChatEventSink sink) => sink.Events.Single(e => e.Name == "done").Payload;

    // ================================================================
    // AC1 - resortContent
    // ================================================================

    [Fact]
    public async Task Reply_ShouldHoldFlattenedResortContent_AndStreamAResortContentEvent_WhenTheResortToolReturnedContent()
    {
        // Arrange
        var harness = ResortTurn(ResortWithContent);

        // Act
        var (response, sink) = await Stream(harness);

        // Assert: an object section's properties move up; other sections keep their key.
        var content = response.Data.ResortContent!;
        Assert.Equal("DSP", content["hotelCode"].GetString());
        Assert.Equal("PUJ", content["destinationCode"].GetString());
        Assert.Equal("No smoking", content["hotel policies"].GetString());
        Assert.Equal("A lovely place", content["aboutHotel"].GetString());
        Assert.False(content.ContainsKey("basicInfo"));
        Assert.Equal("true", response.Data.IsResortFlag);

        var resort = Assert.Single(sink.Events, e => e.Name == "resortContent");
        Assert.Equal("true", resort.Payload.GetProperty("isResortFlag").GetString());
        Assert.Equal("DSP", resort.Payload.GetProperty("resortContent").GetProperty("hotelCode").GetString());
    }

    [Fact]
    public async Task Reply_ShouldStreamAnEmptyResortContentEvent_WhenTheContentIsAnEmptyObject()
    {
        var harness = ResortTurn("{\"response\":\"ok\",\"content\":{}}");

        var (response, sink) = await Stream(harness);

        Assert.NotNull(response.Data.ResortContent);
        Assert.Empty(response.Data.ResortContent!);
        var resort = Assert.Single(sink.Events, e => e.Name == "resortContent");
        Assert.Empty(resort.Payload.GetProperty("resortContent").EnumerateObject());
    }

    [Fact]
    public async Task Reply_ShouldHaveNullResortContentAndNoEvent_WhenTheResortWasNotFound()
    {
        // The server returns an empty response, with no content, when nothing resolved.
        var harness = ResortTurn("{}");

        var (response, sink) = await Stream(harness);

        Assert.Null(response.Data.ResortContent);
        Assert.Equal("true", response.Data.IsResortFlag);
        Assert.DoesNotContain(sink.Events, e => e.Name == "resortContent");
    }

    [Fact]
    public async Task Reply_ShouldHaveNullResortContentAndNoEvent_WhenTheResortToolDidNotRun()
    {
        var harness = new OrchestratorHarness(UserIntent.Greeting);

        var (response, sink) = await Stream(harness);

        Assert.Null(response.Data.ResortContent);
        Assert.DoesNotContain(sink.Events, e => e.Name == "resortContent");
    }

    // Only a section that is not an object keeps its own name; an object section's properties move up under their own names.
    private const string ResortWithTwoSections =
        "{\"response\":\"ok\",\"content\":{\"details\":{\"hotel policies\":\"No smoking\"},\"aboutHotel\":\"A lovely place\"}}";

    [Fact]
    public async Task PromptRoute_ShouldSerializeResortContentKeysWithTheirExactCase()
    {
        // Arrange: asserted on the serialized JSON, because the dictionary itself compares keys case-insensitively.
        var harness = ResortTurn(ResortWithTwoSections);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        var content = JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions)
            .GetProperty("data").GetProperty("resortContent");
        var keys = content.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "aboutHotel", "hotel policies" }, keys);
        Assert.Equal("A lovely place", content.GetProperty("aboutHotel").GetString());
        Assert.Equal("No smoking", content.GetProperty("hotel policies").GetString());
    }

    [Fact]
    public async Task ResortContentEvent_ShouldCarryTheKeysWithTheirExactCase()
    {
        var harness = ResortTurn(ResortWithTwoSections);

        var (_, sink) = await Stream(harness);

        var resort = Assert.Single(sink.Events, e => e.Name == "resortContent");
        var keys = resort.Payload.GetProperty("resortContent").EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "aboutHotel", "hotel policies" }, keys);
    }

    [Fact]
    public async Task PromptRoute_ShouldCarryResortContent_InTheJsonData()
    {
        // Arrange
        var harness = ResortTurn(ResortWithContent);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        var data = JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");
        Assert.Equal("DSP", data.GetProperty("resortContent").GetProperty("hotelCode").GetString());
        Assert.Equal("false", data.GetProperty("isPowerReviewFlag").GetString());
    }

    // ================================================================
    // AC2 - powerPackages and isPowerReviewFlag
    // ================================================================

    private static OrchestratorHarness ReviewTurn(string reviewResult)
    {
        var tools = new FakeMcpToolSource(FakeMcpToolSource.PackagesTool, FakeMcpToolSource.ResortTool, FakeMcpToolSource.PowerReviewTool)
        {
            PowerReviewResult = reviewResult
        };

        return new OrchestratorHarness(UserIntent.General, ToolThenAnswer(FakeMcpToolSource.PowerReviewTool, "Here are the reviews."), toolSource: tools);
    }

    [Fact]
    public async Task FinalReply_ShouldHoldPowerPackagesAndFlagTrue_AndStreamAPowerPackagesEvent_WhenReviewResultsCame()
    {
        // Arrange
        var harness = ReviewTurn("{\"response\":\"Coral Reef#Dreams Sands\"}");

        // Act
        var (response, sink) = await Stream(harness);

        // Assert
        Assert.Equal(new[] { "Coral Reef", "Dreams Sands" }, response.Data.PowerPackages.Select(p => p.HotelName));
        Assert.Equal("true", response.Data.IsPowerReviewFlag);

        var power = Assert.Single(sink.Events, e => e.Name == "powerPackages");
        Assert.Equal("true", power.Payload.GetProperty("isPowerReviewFlag").GetString());
        Assert.Equal(2, power.Payload.GetProperty("powerPackages").GetArrayLength());
        Assert.Equal("true", Done(sink).GetProperty("isPowerReviewFlag").GetString());
    }

    [Fact]
    public async Task FinalReply_ShouldHaveFlagTrueEmptyListAndNoEvent_WhenTheReviewToolRanWithNoResults()
    {
        var harness = ReviewTurn("{}");

        var (response, sink) = await Stream(harness);

        Assert.Equal("true", response.Data.IsPowerReviewFlag);
        Assert.Empty(response.Data.PowerPackages);
        Assert.DoesNotContain(sink.Events, e => e.Name == "powerPackages");
    }

    [Fact]
    public async Task FinalReply_ShouldHaveFlagFalse_WhenTheReviewToolDidNotRun()
    {
        var harness = ResortTurn(ResortWithContent);

        var (response, sink) = await Stream(harness);

        Assert.Equal("false", response.Data.IsPowerReviewFlag);
        Assert.Empty(response.Data.PowerPackages);
        Assert.DoesNotContain(sink.Events, e => e.Name == "powerPackages");
        Assert.Equal("false", Done(sink).GetProperty("isPowerReviewFlag").GetString());
    }

    private static OrchestratorHarness NamedToolTurn(string toolName)
    {
        var tools = new FakeMcpToolSource(FakeMcpToolSource.PackagesTool, FakeMcpToolSource.ResortTool, toolName);

        return new OrchestratorHarness(UserIntent.General, ToolThenAnswer(toolName, "Done."), toolSource: tools);
    }

    [Theory]
    [InlineData("PowerReviewX")]
    [InlineData("MyPowerReview")]
    [InlineData("PowerReview")]
    public async Task FinalReply_ShouldSetTheFlagTrue_WhenAToolNameMerelyContainsPowerReview(string toolName)
    {
        var (response, _) = await Stream(NamedToolTurn(toolName));

        Assert.Equal("true", response.Data.IsPowerReviewFlag);
    }

    [Theory]
    [InlineData("getpowerreviews")]
    [InlineData("POWERREVIEW")]
    public async Task FinalReply_ShouldMatchThePowerReviewToolNameCaseInsensitively(string toolName)
    {
        // Pins the current behaviour: the check is OrdinalIgnoreCase, so a differently cased tool name still sets the flag.
        var (response, _) = await Stream(NamedToolTurn(toolName));

        Assert.Equal("true", response.Data.IsPowerReviewFlag);
    }

    [Fact]
    public async Task FinalReply_ShouldSetTheFlagFalse_WhenNoToolNameContainsPowerReview()
    {
        var (response, _) = await Stream(NamedToolTurn("GetPowerRankings"));

        Assert.Equal("false", response.Data.IsPowerReviewFlag);
    }

    [Fact]
    public async Task DonePayload_ShouldCarryTheFlagBeforeSteps()
    {
        var harness = ReviewTurn("{}");

        var (_, sink) = await Stream(harness);

        var names = Done(sink).EnumerateObject().Select(p => p.Name).ToList();
        Assert.True(names.IndexOf("isPowerReviewFlag") >= 0);
        Assert.True(names.IndexOf("isPowerReviewFlag") < names.IndexOf("steps"));
    }

    [Fact]
    public async Task BlockedReply_ShouldHaveANullFlag()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        harness.Toxicity.Scores = new ToxicityScores { Toxic = 0.9 };
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request("bad words"), CancellationToken.None);

        // Assert
        var data = Assert.IsType<ChatResponseData>(result.Data);
        Assert.Null(data.IsPowerReviewFlag);
        Assert.Null(data.ResortContent);
        Assert.Empty(data.PowerPackages);
    }

    [Fact]
    public async Task ErrorReply_ShouldHaveANullFlag()
    {
        // Arrange: a request without a message is answered with an error reply.
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request(string.Empty), CancellationToken.None);

        // Assert
        Assert.Equal(400, result.Status);
        var data = Assert.IsType<ChatResponseData>(result.Data);
        Assert.Null(data.IsPowerReviewFlag);
        var json = JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");
        Assert.Equal(JsonValueKind.Null, json.GetProperty("isPowerReviewFlag").ValueKind);
    }

    [Fact]
    public async Task PackageFollowUpReply_ShouldHaveANullFlag()
    {
        // Arrange: a package turn that still has to ask a question returns early.
        var state = new PackageConversationState
        {
            ReadyForMcp = false,
            FilledArguments = 1,
            MissingArguments = new List<string> { "destination" },
            FollowUpQuestion = "Where would you like to escape to? Options: Cancun, Aruba"
        };
        var harness = new OrchestratorHarness(UserIntent.Package, packageState: state);

        // Act
        var (response, sink) = await Stream(harness);

        // Assert
        Assert.Null(response.Data.IsPowerReviewFlag);
        Assert.Equal(JsonValueKind.Null, Done(sink).GetProperty("isPowerReviewFlag").ValueKind);
    }

    // ================================================================
    // AC4, AC5 - excursions, and what is saved
    // ================================================================

    private const string PackagesWithExcursions =
        "[{\"hotelCode\":\"H1\",\"hotelName\":\"Resort 1\",\"destinationCode\":\"CUN\",\"destinationName\":\"Cancun\",\"packagePrice\":\"812\","
        + "\"excursions\":[{\"dest_Code\":\"CUN\",\"week_Day\":\"Sunday\",\"productName\":\"Snorkel Tour\",\"bookLink\":\"https://example.test/snorkel\"}]},"
        + "{\"hotelCode\":\"H2\",\"hotelName\":\"Resort 2\",\"destinationCode\":\"CUN\",\"destinationName\":\"Cancun\",\"packagePrice\":\"912\",\"excursions\":[]},"
        + "{\"hotelCode\":\"H3\",\"hotelName\":\"Resort 3\",\"destinationCode\":\"CUN\",\"destinationName\":\"Cancun\",\"packagePrice\":\"1012\"}]";

    private static OrchestratorHarness PackageTurn()
    {
        var tools = FakeMcpToolSource.WithShellyTools();
        tools.PackagesResult = PackagesWithExcursions;

        return new OrchestratorHarness(
            UserIntent.Package,
            OrchestratorHarness.AnswerScript("{\"answer\":\"Here are three resorts.\"}"),
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() => new PackageExtractionResult
            {
                DestinationCode = "CUN",
                DestinationName = "Cancun",
                Month = "December"
            }),
            partyReader: new FakeTripPartyReader { Fixed = new TripPartyRead(Party.Family, null, null) });
    }

    [Fact]
    public async Task Reply_ShouldCarryExcursionsWithTheirJsonNames_AndOmitTheKeyWhenNull()
    {
        // Arrange
        var harness = PackageTurn();
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        var packages = JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions)
            .GetProperty("data").GetProperty("packages");
        Assert.Equal(3, packages.GetArrayLength());

        var first = packages[0].GetProperty("excursions");
        var excursion = Assert.Single(first.EnumerateArray());
        Assert.Equal("CUN", excursion.GetProperty("dest_Code").GetString());
        Assert.Equal("Sunday", excursion.GetProperty("week_Day").GetString());
        Assert.Equal("Snorkel Tour", excursion.GetProperty("productName").GetString());
        Assert.Equal("https://example.test/snorkel", excursion.GetProperty("bookLink").GetString());

        Assert.Equal(0, packages[1].GetProperty("excursions").GetArrayLength());
        Assert.False(packages[2].TryGetProperty("excursions", out _));
    }

    [Fact]
    public async Task Conversation_ShouldSaveWithoutExcursions_WhileTheReplyAndStreamKeepThem()
    {
        // Arrange
        var harness = PackageTurn();

        // Act
        var (response, sink) = await Stream(harness);

        // Assert: the returned reply still has them…
        Assert.Equal(3, response.Data.Packages.Count);
        Assert.Equal("Snorkel Tour", Assert.Single(response.Data.Packages[0].Excursions!).ProductName);

        // …and so does the stream's packages event…
        var packagesEvent = Assert.Single(sink.Events, e => e.Name == "packages");
        Assert.Equal(1, packagesEvent.Payload.GetProperty("packages")[0].GetProperty("excursions").GetArrayLength());

        // …but the saved assistant message has no excursions key anywhere, and keeps the codes.
        var saved = harness.Memory.Get(OrchestratorHarness.SessionId)!.Messages.Last(m => m.Role == "assistant").Content;
        Assert.DoesNotContain("excursions", saved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Snorkel Tour", saved);
        Assert.Contains("\"HotelCode\":\"H1\"", saved);
        Assert.Contains("\"DestinationCode\":\"CUN\"", saved);
        Assert.Contains("\"HotelCode\":\"H3\"", saved);
    }

    [Fact]
    public async Task Conversation_ShouldSaveTheAnswerAsTheAssistantText()
    {
        // Arrange
        var harness = PackageTurn();

        // Act
        var (response, _) = await Stream(harness);

        // Assert
        var saved = harness.Memory.Get(OrchestratorHarness.SessionId)!.Messages.Last(m => m.Role == "assistant").Content;
        using var document = JsonDocument.Parse(saved);
        var answer = document.RootElement.GetProperty("answer").GetString();
        Assert.False(string.IsNullOrWhiteSpace(response.Data.Assistant));
        Assert.Equal(response.Data.Assistant, answer);
    }

    [Fact]
    public async Task Conversation_ShouldSaveWithoutResortContent_WhileTheReplyAndStreamKeepIt()
    {
        // Arrange
        var harness = ResortTurn(ResortWithContent);

        // Act
        var (response, sink) = await Stream(harness);

        // Assert: the returned reply and the stream still have it…
        Assert.Equal("DSP", response.Data.ResortContent!["hotelCode"].GetString());
        var resortEvent = Assert.Single(sink.Events, e => e.Name == "resortContent");
        Assert.Equal("A lovely place", resortEvent.Payload.GetProperty("resortContent").GetProperty("aboutHotel").GetString());

        // …but the saved assistant message has no resortContent key in any casing, none of its values,
        // and keeps the answer and the other data.
        var saved = harness.Memory.Get(OrchestratorHarness.SessionId)!.Messages.Last(m => m.Role == "assistant").Content;
        Assert.DoesNotContain("resortContent", saved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("A lovely place", saved);
        Assert.DoesNotContain("No smoking", saved);
        using var document = JsonDocument.Parse(saved);
        Assert.Equal(response.Data.Assistant, document.RootElement.GetProperty("answer").GetString());
        Assert.Equal("true", document.RootElement.GetProperty("data").GetProperty("IsResortFlag").GetString());
    }

    [Fact]
    public void SavedChatHistory_ShouldOmitExcursionsAndResortContent_WithoutAlteringTheReply()
    {
        // Arrange: one reply that has both.
        var response = new ChatApiResponse
        {
            Data = new ChatResponseData
            {
                Assistant = "Here you go.",
                Packages =
                [
                    new Package
                    {
                        HotelCode = "H1",
                        DestinationCode = "CUN",
                        Excursions = [new ALG.AI.Agentic.Core.DTOs.Packages.Excursion { ProductName = "Snorkel Tour" }]
                    }
                ],
                ResortContent = new Dictionary<string, JsonElement>
                {
                    ["hotelCode"] = JsonSerializer.SerializeToElement("DSP"),
                    ["aboutHotel"] = JsonSerializer.SerializeToElement("A lovely place")
                }
            }
        };

        // Act
        var saved = MCPClient.API.Services.SavedChatHistory.Serialize(response);

        // Assert
        Assert.DoesNotContain("excursions", saved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("resortContent", saved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Snorkel Tour", saved);
        Assert.DoesNotContain("A lovely place", saved);
        Assert.Contains("\"HotelCode\":\"H1\"", saved);
        Assert.Contains("\"DestinationCode\":\"CUN\"", saved);

        Assert.Equal("Snorkel Tour", Assert.Single(response.Data.Packages[0].Excursions!).ProductName);
        Assert.Equal("A lovely place", response.Data.ResortContent!["aboutHotel"].GetString());
    }
}
