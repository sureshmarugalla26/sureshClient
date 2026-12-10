using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Call C chooses what to ask, and asked "Where would you like to escape to?" with Punta Cana already
/// given. When it asks for something known, the server asks for what is actually missing.
/// </summary>
public sealed class FollowUpTopicTests
{
    private const string AskDestination = """{"question":"Where would you like to escape to?","options":["Relax in Punta Cana"],"field":"destination"}""";
    private const string AskDates = """{"question":"When are you planning to travel?","options":["Travel in September"],"field":"travelDate"}""";
    private const string AskNights = """{"question":"How long would you like to stay?","options":["3 Nights"],"field":"nights"}""";

    [Fact]
    public async Task KnownDestination_AskedAgain_ShouldAskForTheDatesInstead()
    {
        var state = await Turn(new PackageExtractionResult { DestinationCode = "PUJ", DestinationName = "Punta Cana", Nights = "7" }, AskDestination);
        var (question, options) = FollowUpQuestionParser.Parse(state.FollowUpQuestion);

        Assert.Equal(PackageControlRequest.DatesQuestion, question);
        Assert.Equal(PackageVocabulary.MonthQuickPicks(FixedClock.Today), options.Select(o => o.Question));
        Assert.Equal(FollowUpFields.TravelDate, FollowUpQuestionParser.ParseField(state.FollowUpQuestion));
    }

    [Fact]
    public async Task KnownMonth_AskedAgain_ShouldAskForTheDestinationInstead()
    {
        var state = await Turn(new PackageExtractionResult { Month = "December" }, AskDates);
        var (question, options) = FollowUpQuestionParser.Parse(state.FollowUpQuestion);

        Assert.Equal(PackageControlRequest.DestinationQuestion, question);
        Assert.Equal(PackageVocabulary.Destinations, options.Select(o => o.Question));
    }

    [Fact]
    public async Task KnownNights_AskedAgain_WithNothingMissing_ShouldAskNothing()
    {
        var state = await Turn(new PackageExtractionResult { DestinationCode = "PUJ", Month = "December", Nights = "7" }, AskNights);

        Assert.Equal(string.Empty, state.FollowUpQuestion);
    }

    [Theory]
    [InlineData(AskDestination)]                                     // destination really is missing
    [InlineData("Where would you like to escape to?")]               // no field: call C's own text stands
    [InlineData("""{"question":"Any must-have amenities?","options":["Spa"],"field":"other"}""")]
    public async Task QuestionAboutSomethingMissingOrUnnamed_ShouldBeLeftAlone(string callC)
    {
        var state = await Turn(new PackageExtractionResult(), callC);

        Assert.Equal(callC, state.FollowUpQuestion);
    }

    [Fact]
    public async Task ImpossibleDates_ThenADatesQuestion_ShouldStillAskForDates()
    {
        // Dates were cleared as unusable, so asking for them again is right, not a repeat.
        var state = await Turn(new PackageExtractionResult { DestinationCode = "PUJ", Month = "December", DepartureDate = "2026-11-13", ReturnDate = "2026-11-09" }, AskDates);

        Assert.Equal(FollowUpFields.TravelDate, FollowUpQuestionParser.ParseField(state.FollowUpQuestion));
        Assert.Equal("When are you planning to travel?", FollowUpQuestionParser.Parse(state.FollowUpQuestion).Question);
    }

    private static Task<PackageConversationState> Turn(PackageExtractionResult extraction, string callC)
    {
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => extraction, _ => callC),
            StateManagerFactory.Latency());

        return factory.PackageStateManager.BuildStateAsync(
            StateManagerFactory.SessionId,
            "trip",
            StateManagerFactory.Origin,
            factory.PackageStateManager.ExtractCurrentAsync("trip"),
            PackageFollowUpPolicy.Always);
    }
}
