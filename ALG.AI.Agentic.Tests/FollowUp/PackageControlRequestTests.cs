using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The front end asks for a control by code ("Select Price" sends PR): the reply is that control,
/// with its question and quick-picks, without a model guessing it and without a search.
/// </summary>
public sealed class PackageControlRequestTests
{
    private const string SessionId = StateManagerFactory.SessionId;
    private static readonly string[] Months = ["November 2026", "December 2026", "January 2027"];

    public static TheoryData<string, string, string, string, int, string[]> Controls => new()
    {
        // code, question, suggestionCd, componentType, numberOfSelection, options
        { "PR", PackageControlRequest.PriceQuestion, "PR", "Price", 0, PackageVocabulary.PriceBands.ToArray() },
        { "TD", PackageControlRequest.DatesQuestion, "TD", "TravelDate", 0, Months },
        { "PD", PackageControlRequest.NightsQuestion, "PD", "List", 1, PackageVocabulary.Nights.ToArray() },
        { "TDS", PackageControlRequest.DestinationQuestion, "TDS", "List", 1, PackageVocabulary.Destinations.ToArray() },
        { "TH", PackageControlRequest.ThemesQuestion, "TH", "List", 1, PackageVocabulary.HotelThemes.ToArray() },
        { "AM", PackageControlRequest.AmenitiesQuestion, "AM", "List", 1, PackageVocabulary.Amenities.ToArray() },
        { "AT", PackageControlRequest.ActivitiesQuestion, "AT", "List", 1, PackageVocabulary.Activities.ToArray() },
        { " pr ", PackageControlRequest.PriceQuestion, "PR", "Price", 0, PackageVocabulary.PriceBands.ToArray() } // trimmed, any case
    };

    [Theory]
    [MemberData(nameof(Controls))]
    public async Task RequestedControl_ShouldAnswerWithIt_WithoutAskingTheModelOrSearching(
        string code, string question, string suggestionCd, string componentType, int numberOfSelection, string[] options)
    {
        // Arrange: the intent model must not be asked.
        var intentCalls = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(() => { intentCalls++; return UserIntent.General; }),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN", Month = "December" }),
            StateManagerFactory.Latency());

        // Act
        var state = await Build(factory, "Select Price", new ChatRequestInputs(null, null, code));

        // Assert
        Assert.Equal(0, intentCalls);
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.False(state.PackageState!.ReadyForMcp); // nothing searched until the user picks
        Assert.Equal(question, state.FollowUpQuestion);
        Assert.Equal(suggestionCd, state.FollowUpComponent?.SuggestionCd);
        Assert.Equal(componentType, state.FollowUpComponent?.ComponentType);
        Assert.Equal(numberOfSelection, state.FollowUpComponent?.NumberOfSelection);

        if (code.Trim() != "TD")
        {
            Assert.Equal(options, state.FollowupOptions.Select(o => o.Question));
        }
        else
        {
            Assert.Equal(3, state.FollowupOptions.Count); // month quick-picks from today
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CP")]  // Change Preferences is answered by its text, not by code
    [InlineData("ZZ")]
    public void UnknownCode_ShouldNotBeAControl(string? code)
    {
        Assert.Null(PackageControlRequest.For(code, Months));
    }

    [Fact]
    public async Task UnknownCode_ShouldRunTheOrdinaryTurn()
    {
        var intentCalls = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(() => { intentCalls++; return UserIntent.Package; }),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN", Month = "December" }),
            StateManagerFactory.Latency());

        var state = await Build(factory, "something", new ChatRequestInputs(null, null, "ZZ"));

        Assert.Equal(1, intentCalls);
        Assert.True(state.PackageState!.ReadyForMcp);
    }

    [Fact]
    public async Task ControlCodeAlone_ShouldNotCountAsPickedDates()
    {
        // Calendar shown, then "Select Price" with PR: a price request, not a date answer.
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "CUN" }, _ => """{"question":"When?","options":[],"field":"travelDate"}"""),
            StateManagerFactory.Latency());

        await Build(factory, "Cancun", null);
        var state = await Build(factory, "Select Price", new ChatRequestInputs(null, null, "PR"));

        Assert.Null(state.PackageState!.DepartureDate);
        Assert.Equal("PR", state.FollowUpComponent?.SuggestionCd);
    }

    [Fact]
    public async Task SelectPrice_EndToEnd_ShouldReturnThePriceSlider_AndNotSearch()
    {
        // Arrange
        var tools = FakeMcpToolSource.WithShellyTools();
        var harness = new OrchestratorHarness(
            UserIntent.General,
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "MBJ", Month = "December" }));
        var (controller, _, _) = harness.Controller(CancellationToken.None);
        var request = OrchestratorHarness.Request("Select Price");
        request.SuggestionCd = "PR";

        // Act
        var result = await controller.Prompt(request, CancellationToken.None);
        var data = JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(0, tools.ToolInvocations);
        Assert.Equal(PackageControlRequest.PriceQuestion, data.GetProperty("assistant").GetString());
        Assert.Equal(PackageControlRequest.PriceQuestion, data.GetProperty("followUpQuestion").GetString());
        Assert.Equal("PR", data.GetProperty("followUpComponent").GetProperty("suggestionCd").GetString());
        Assert.Equal("Price", data.GetProperty("followUpComponent").GetProperty("componentType").GetString());
        Assert.Equal(
            PackageVocabulary.PriceBands,
            data.GetProperty("followupOptions").EnumerateArray().Select(o => o.GetProperty("question").GetString()));
    }

    [Fact]
    public void ChatRequestInputs_ShouldCarryTheCode()
    {
        var request = new ALG.AI.Agentic.Core.DTOs.Chat.ChatRequest { SuggestionCd = " PR " };

        Assert.Equal("PR", ChatRequestInputs.From(request)!.SuggestionCd);
        Assert.Null(ChatRequestInputs.From(new ALG.AI.Agentic.Core.DTOs.Chat.ChatRequest { SuggestionCd = " " }));
    }

    private static async Task<ConversationState> Build(StateManagerFactory factory, string prompt, ChatRequestInputs? inputs) =>
        (await factory.StateManager.BuildStateAsync(SessionId, prompt, StateManagerFactory.Origin, inputs, new NullChatEventSink())).State;
}
