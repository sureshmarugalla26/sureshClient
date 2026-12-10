using System.Text.Json;
using ALG.AI.Agentic.Tests.Latency;
using ALG.AI.Agentic.Tests.Streaming;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Models;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;
using CoreChatRequest = ALG.AI.Agentic.Core.DTOs.Chat.ChatRequest;
using PreferedActivity = ALG.AI.Agentic.Core.DTOs.Chat.PreferedActivityList;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The front end submits a control with its code and its value ("Selected price range from $1965 to
/// $3819" comes with PR, 1965 and 3819). That is the answer, never a request to show the control
/// again — which is what looped "What's your budget per person?".
/// </summary>
public sealed class ControlAnswerTests
{
    private const string SessionId = StateManagerFactory.SessionId;

    // ---------------------------------------------------------------- answer or request

    [Theory]
    // code, min, max, departure, return, items | answers
    [InlineData("PR", 0, 0, null, null, null, false)]          // "Select Price": show the slider
    [InlineData("PR", 1965, 3819, null, null, null, true)]     // the slider's submission
    [InlineData("PR", 300, 0, null, null, null, true)]         // one end is still a value
    [InlineData("pr", 0, 6000, null, null, null, true)]        // any case
    [InlineData("TD", 0, 0, null, null, null, false)]          // "Pick Dates"
    [InlineData("TD", 0, 0, "2026-11-09", "2026-11-13", null, true)]
    [InlineData("TH", 0, 0, null, null, null, false)]          // "Themes"
    [InlineData("TH", 0, 0, null, null, "Wedding", true)]      // the list's submission
    [InlineData("PR", 0, 0, null, null, "Wedding", false)]     // items are not a price
    [InlineData(null, 500, 900, null, null, null, false)]      // no code: nothing to answer
    public void AnswersControl_ShouldNeedTheCodesOwnValue(
        string? code, int min, int max, string? departure, string? returnDate, string? item, bool expected)
    {
        var inputs = new ChatRequestInputs(departure, returnDate, code, min, max, item is null ? null : [item]);

        Assert.Equal(expected, inputs.AnswersControl);
    }

    [Fact]
    public void From_ShouldReadTheValuesTheFrontEndSends()
    {
        var request = new CoreChatRequest
        {
            SuggestionCd = "TH",
            MinPrice = 0,
            MaxPrice = 0,
            PreferedActivityList = [new() { PreferedActivity = " Wedding " }, new() { PreferedActivity = "" }, new() { PreferedActivity = null }]
        };

        var inputs = ChatRequestInputs.From(request)!;

        Assert.Equal(["Wedding"], inputs.PickedItems);
        Assert.True(inputs.AnswersControl);
        Assert.Null(ChatRequestInputs.From(new CoreChatRequest { PreferedActivityList = [] }));
        Assert.Equal(1965, ChatRequestInputs.From(new CoreChatRequest { MinPrice = 1965 })!.MinPrice);
    }

    // ---------------------------------------------------------------- a value sent with its code

    [Theory]
    [InlineData("TDS", "Cancun", true)]
    [InlineData("TDS", "Punta Cana", true)]                  // part of "Dominican Republic - Punta Cana"
    [InlineData("TDS", "what about Curacao instead", true)]
    [InlineData("TDS", "Destinations", false)]               // the control's own label: show the list
    [InlineData("TDS", "where can I go?", false)]
    [InlineData("TH", "Adults Only", true)]
    [InlineData("TH", "Themes", false)]
    [InlineData("AM", "Spa", true)]
    [InlineData("AT", "Golf", true)]
    [InlineData("PD", "7 Nights", true)]
    [InlineData("PD", "Number of Nights", false)]
    [InlineData("PR", "$1,000 to $2,000", true)]
    [InlineData("PR", "Select Price", false)]
    [InlineData("TD", "November 2026", true)]
    [InlineData("TD", "Pick Dates", false)]
    [InlineData(null, "Cancun", false)]
    [InlineData("TDS", "", false)]
    public void MessageAnswers_ShouldTellAValueFromARequest(string? code, string message, bool expected)
    {
        Assert.Equal(expected, PackageControlRequest.MessageAnswers(code, message));
    }

    [Fact]
    public async Task ChangeDestination_ThenTapAPlace_SentWithItsCode_ShouldSearchIt_NotLoop()
    {
        // The front end sends a tapped "Cancun" with TDS ("cancun" is a Destinations alias); answering
        // that with the destination list again was the loop.
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Punta Cana", Month = "December" }
                : new PackageExtractionResult { DestinationName = "Cancun" }),
            StateManagerFactory.Latency());

        await Build(factory, "Punta Cana in December", null);
        var listQuestion = (await Build(factory, "Change destination (Punta Cana)", null)).FollowUpQuestion;
        var picked = await Build(factory, "Cancun", new ChatRequestInputs(null, null, "TDS"));

        Assert.Equal(PackageControlRequest.DestinationQuestion, listQuestion);
        Assert.NotEqual(PackageControlRequest.DestinationQuestion, picked.FollowUpQuestion);
        Assert.Equal("Cancun", picked.PackageState!.Destination);
        Assert.Equal("December", picked.PackageState.Month);
        Assert.True(picked.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task ControlLabelWithItsCode_ShouldStillShowTheList()
    {
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationName = "Punta Cana", Month = "December" }),
            StateManagerFactory.Latency());

        var state = await Build(factory, "Destinations", new ChatRequestInputs(null, null, "TDS"));

        Assert.Equal(PackageControlRequest.DestinationQuestion, state.FollowUpQuestion);
    }

    // ---------------------------------------------------------------- values applied

    [Theory]
    // code, min, max, items | expected min, max, themes, amenities, activities, destination, nights
    [InlineData("PR", 1965, 3819, null, "1965", "3819", null, null, null, null, null)]
    [InlineData("PR", 300, 0, null, "300", null, null, null, null, null, null)]
    [InlineData("PR", 3819, 1965, null, null, null, null, null, null, null, null)]       // reversed range: ignored
    [InlineData("TH", 0, 0, "Wedding|Romance", null, null, "Wedding, Romance", null, null, null, null)]
    [InlineData("AM", 0, 0, "Spa", null, null, null, "Spa", null, null, null)]
    [InlineData("AT", 0, 0, "Golf", null, null, null, null, "Golf", null, null)]
    [InlineData("TDS", 0, 0, "Cancun", null, null, null, null, null, "Cancun", null)]
    [InlineData("PD", 0, 0, "5 Nights", null, null, null, null, null, null, "5")]
    [InlineData("PD", 0, 0, "a week", null, null, null, null, null, null, null)]          // unreadable nights: ignored
    [InlineData("ZZ", 0, 0, "Wedding", null, null, null, null, null, null, null)]         // unknown list: ignored
    public void Apply_ShouldPutEachValueInItsField(
        string code, int min, int max, string? items,
        string? expectedMin, string? expectedMax, string? themes, string? amenities, string? activities, string? destination, string? nights)
    {
        var current = new PackageExtractionResult();

        PackageRequestValues.Apply(current, new ChatRequestInputs(null, null, code, min, max, items?.Split('|')));

        Assert.Equal(expectedMin, current.MinPrice);
        Assert.Equal(expectedMax, current.MaximumPrice);
        Assert.Equal(themes, current.HotelThemes);
        Assert.Equal(amenities, current.Amenities);
        Assert.Equal(activities, current.Activities);
        Assert.Equal(destination, current.DestinationName);
        Assert.Equal(nights, current.Nights);
    }

    [Fact]
    public void Apply_ShouldDoNothing_WithoutInputs()
    {
        var current = new PackageExtractionResult { MinPrice = "500" };

        PackageRequestValues.Apply(current, null);

        Assert.Equal("500", current.MinPrice);
        Assert.Throws<ArgumentNullException>(() => PackageRequestValues.Apply(null!, null));
    }

    // ---------------------------------------------------------------- the loop, whole turn

    [Fact]
    public async Task PriceSubmission_ShouldBeTheAnswer_NotAnotherPriceQuestion()
    {
        // Arrange: "Select Price" shows the slider; the slider then submits PR with the range. The
        // model reads nothing from either text and calls the second turn General.
        var intents = new Queue<UserIntent>([UserIntent.General]);
        var factory = new StateManagerFactory(
            new GatedIntentService(() => intents.Dequeue()),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "MBJ", Month = "December" }),
            StateManagerFactory.Latency());

        // Act
        // The session state is one cached object, so the first turn's question is read before the second.
        var askedQuestion = (await Build(factory, "Select Price", new ChatRequestInputs(null, null, "PR"))).FollowUpQuestion;
        var answered = await Build(factory, "Selected price range from $1965 to $3819", new ChatRequestInputs(null, null, "PR", 1965, 3819));

        // Assert
        Assert.Equal(PackageControlRequest.PriceQuestion, askedQuestion);
        Assert.Equal(UserIntent.Package, answered.Intent);
        Assert.NotEqual(PackageControlRequest.PriceQuestion, answered.FollowUpQuestion);
        Assert.NotEqual("PR", answered.FollowUpComponent?.SuggestionCd);
        Assert.Equal("1965", answered.PackageState!.MinPrice);
        Assert.Equal("3819", answered.PackageState.MaxPrice);
        Assert.True(answered.PackageState.ReadyForMcp); // destination and month known: it searches
    }

    [Fact]
    public async Task ListSubmission_ShouldSetItsField_AndNotAskAgain()
    {
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "MBJ", Month = "December" }),
            StateManagerFactory.Latency());

        await Build(factory, "Themes", new ChatRequestInputs(null, null, "TH"));
        var answered = await Build(factory, "Wedding, Romance", new ChatRequestInputs(null, null, "TH", PickedItems: ["Wedding", "Romance"]));

        Assert.Equal("Wedding, Romance", answered.PackageState!.HotelThemes);
        Assert.NotEqual(PackageControlRequest.ThemesQuestion, answered.FollowUpQuestion);
    }

    [Fact]
    public async Task PriceSubmission_EndToEnd_ShouldSearch_NotReaskTheBudget()
    {
        // Arrange
        var tools = FakeMcpToolSource.WithShellyTools();
        var harness = new OrchestratorHarness(
            UserIntent.General,
            toolSource: tools,
            packageExtractService: new CountingPackageExtractService(() => new PackageExtractionResult { DestinationCode = "MBJ", Month = "December" }));
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        var ask = OrchestratorHarness.Request("Select Price");
        ask.SuggestionCd = "PR";
        var answer = OrchestratorHarness.Request("Selected price range from $1965 to $3819");
        answer.SuggestionCd = "PR";
        answer.MinPrice = 1965;
        answer.MaxPrice = 3819;

        // Act
        var first = Data(await controller.Prompt(ask, CancellationToken.None));
        var second = Data(await controller.Prompt(answer, CancellationToken.None));

        // Assert: the first shows the slider; the second searches with the range instead of asking again.
        Assert.Equal(PackageControlRequest.PriceQuestion, first.GetProperty("followUpQuestion").GetString());
        Assert.NotEqual(PackageControlRequest.PriceQuestion, second.GetProperty("followUpQuestion").GetString());
        Assert.Equal(1, tools.ToolInvocations);
        Assert.Equal(2, second.GetProperty("packages").GetArrayLength());
    }

    private static JsonElement Data(ALG.AI.Agentic.Core.CommonResponse result) =>
        JsonSerializer.SerializeToElement(result, RecordingChatEventSink.SerializerOptions).GetProperty("data");

    private static async Task<ConversationState> Build(StateManagerFactory factory, string prompt, ChatRequestInputs? inputs) =>
        (await factory.StateManager.BuildStateAsync(SessionId, prompt, StateManagerFactory.Origin, inputs, new NullChatEventSink())).State;
}
