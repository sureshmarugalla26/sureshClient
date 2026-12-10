using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Streaming;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Only the 14 business-listed destinations are sold. A package request for any other place is told so,
/// is offered the trending destinations, and searches nothing.
/// </summary>
public sealed class SupportedDestinationsTests
{
    private static readonly string[] Listed =
    [
        "Cancun", "Cozumel", "Puerto Vallarta & Riviera Nayarit", "Los Cabos",
        "Antigua", "Aruba", "Curacao", "Jamaica - Montego Bay", "Nassau & Paradise Island", "Turks and Caicos",
        "Dominican Republic - Puerto Plata", "Dominican Republic - Punta Cana", "Puerto Rico - San Juan", "St. Martin / St. Maarten"
    ];

    [Fact]
    public void Destinations_ShouldBeExactlyTheListedFourteen()
    {
        Assert.Equal(Listed.Order(), PackageVocabulary.Destinations.Order());
    }

    [Fact]
    public void TrendingDestinations_ShouldAllBeSupported()
    {
        Assert.All(PackageVocabulary.TrendingDestinations, name => Assert.False(SupportedDestinations.IsUnsupported(name, null)));
    }

    [Theory]
    // Every listed name and the ways guests say them.
    [InlineData("Cancun")]
    [InlineData("Riviera Maya")]
    [InlineData("Playa del Carmen")]
    [InlineData("Cabo")]
    [InlineData("Cabo San Lucas")]
    [InlineData("Puerto Vallarta")]
    [InlineData("Riviera Nayarit")]
    [InlineData("Bahamas")]
    [InlineData("Paradise Island")]
    [InlineData("Nassau")]
    [InlineData("Jamaica")]
    [InlineData("Montego Bay")]
    [InlineData("Negril")]
    [InlineData("Punta Cana")]
    [InlineData("Puerto Plata")]
    [InlineData("Dominican Republic")]
    [InlineData("San Juan")]
    [InlineData("Puerto Rico")]
    [InlineData("St Martin")]
    [InlineData("Saint Maarten")]
    [InlineData("Sint Maarten")]
    [InlineData("Turks & Caicos")]
    [InlineData("Providenciales")]
    [InlineData("curacao")]
    [InlineData("Cancun, Mexico")]
    // Not a place: left to the normal questions.
    [InlineData("somewhere warm")]
    [InlineData("the Caribbean")]
    [InlineData("Mexico")]
    [InlineData("a beach")]
    [InlineData("")]
    [InlineData(null)]
    public void IsUnsupported_ShouldBeFalse_ForListedDestinationsAndVagueWishes(string? name)
    {
        Assert.False(SupportedDestinations.IsUnsupported(name, null));
    }

    [Theory]
    [InlineData("Goa", null)]
    [InlineData("Bali", null)]
    [InlineData("Paris", null)]
    [InlineData("Hawaii", null)]
    [InlineData("Maldives", null)]
    [InlineData("Barbados", null)]          // sold before; not on the business list
    [InlineData("St. Lucia", null)]
    [InlineData("Costa Rica", null)]
    [InlineData("Grand Cayman", null)]
    [InlineData(null, "BGI")]                // a code that is not listed
    [InlineData("Barbados", "BGI")]
    public void IsUnsupported_ShouldBeTrue_ForOtherPlaces(string? name, string? code)
    {
        Assert.True(SupportedDestinations.IsUnsupported(name, code));
    }

    [Theory]
    [InlineData("Cancún")]
    [InlineData("Curaçao")]
    [InlineData("Bávaro")]
    public void IsUnsupported_ShouldBeFalse_WhenTheListedNameIsAccented(string name)
    {
        Assert.False(SupportedDestinations.IsUnsupported(name, null));
    }

    [Theory]
    [InlineData("Cancn", "Cancun")]
    [InlineData("cancum", "Cancun")]
    [InlineData("Cnacun", "Cancun")]
    [InlineData("Arubba", "Aruba")]
    [InlineData("Jamacia", "Jamaica")]
    [InlineData("Cozmel", "Cozumel")]
    [InlineData("Punta Kana", "Punta Cana")]
    [InlineData("Montego Bey", "Montego Bay")]
    [InlineData("Providenciles", "Providenciales")]
    [InlineData("Puerto Vallarte", "Puerto Vallarta")]
    [InlineData("Los Cabbos", "Los Cabos")]
    [InlineData("Cancn, Mexico", "Cancun")]
    [InlineData("Cancn beach", "Cancun")]
    public void Correct_ShouldReturnTheListedSpelling_WhenATypoAway(string typed, string expected)
    {
        // Act / Assert
        Assert.Equal(expected, SupportedDestinations.Correct(typed));
    }

    [Theory]
    [InlineData("Cancun")]                   // already listed
    [InlineData("Punta Cana")]
    [InlineData("Cancun, Mexico")]
    [InlineData("Goa")]                      // other places stay other places
    [InlineData("Bali")]
    [InlineData("Cuba")]
    [InlineData("Paris")]
    [InlineData("Turkey")]
    [InlineData("Barbados")]
    [InlineData("St. Lucia")]
    [InlineData("Costa Rica")]
    [InlineData("San Jose, Costa Rica")]
    [InlineData("somewhere warm")]           // a wish, not a place
    [InlineData("")]
    [InlineData(null)]
    public void Correct_ShouldReturnNull_WhenListedOrNotClose(string? typed)
    {
        // Act / Assert
        Assert.Null(SupportedDestinations.Correct(typed));
    }

    [Theory]
    [InlineData("pakage to cancn in march", "Cancn", "Cancun")]
    [InlineData("punta kana in march", "Punta Kana", "Punta Cana")]
    public async Task MisspelledDestination_ShouldBeSearchedAsTheListedName_AndNotRefused(string prompt, string extracted, string expected)
    {
        // Arrange: the model keeps the guest's typo.
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationName = extracted, Month = "March" }),
            StateManagerFactory.Latency());

        // Act
        var state = await Build(factory, prompt);

        // Assert
        Assert.NotEqual(SupportedDestinations.UnsupportedQuestion, state.FollowUpQuestion);
        Assert.False(state.PackageState!.UnsupportedDestination);
        Assert.Equal(expected, state.PackageState.Destination);
    }

    [Theory]
    [InlineData(null, "PUJ")]
    [InlineData("Punta Cana", "PUJ")]
    public void IsUnsupported_ShouldBeFalse_ForAListedCode(string? name, string code)
    {
        Assert.False(SupportedDestinations.IsUnsupported(name, code));
    }

    [Theory]
    [InlineData("i want packages to goa", "Goa")]
    [InlineData("Barbados in March", "Barbados")]
    public async Task UnsupportedDestination_ShouldOfferTheTrendingDestinations_AndNotSearch(string prompt, string extracted)
    {
        // Arrange: the model reads the place as the destination.
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationName = extracted, Month = "March" }),
            StateManagerFactory.Latency());

        // Act
        var state = await Build(factory, prompt);

        // Assert
        Assert.Equal(UserIntent.Package, state.Intent);
        Assert.Equal(SupportedDestinations.UnsupportedQuestion, state.FollowUpQuestion);
        Assert.Equal(PackageVocabulary.TrendingDestinations, state.FollowupOptions.Select(o => o.Question));
        Assert.False(state.PackageState!.ReadyForMcp);
        Assert.Null(state.PackageState.Destination);
        Assert.Equal("March", state.PackageState.Month);   // the rest of the request is kept
    }

    [Fact]
    public async Task UnsupportedDestination_ShouldKeepTheTripsDestination_WhenOneWasChosen()
    {
        var turn = 0;
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => turn++ == 0
                ? new PackageExtractionResult { DestinationName = "Aruba", Month = "March" }
                : new PackageExtractionResult { DestinationName = "Goa" }),
            StateManagerFactory.Latency());

        await Build(factory, "Aruba in March");
        var state = await Build(factory, "what about Goa");

        Assert.Equal(SupportedDestinations.UnsupportedQuestion, state.FollowUpQuestion);
        Assert.Equal("Aruba", state.PackageState!.Destination);
        Assert.False(state.PackageState.ReadyForMcp);
    }

    [Fact]
    public async Task SupportedDestination_ShouldBeAnOrdinaryTurn()
    {
        var factory = new StateManagerFactory(
            new GatedIntentService(UserIntent.Package),
            new CountingPackageExtractService(() => new PackageExtractionResult { DestinationName = "Punta Cana", Month = "March" }),
            StateManagerFactory.Latency());

        var state = await Build(factory, "Punta Cana in March");

        Assert.NotEqual(SupportedDestinations.UnsupportedQuestion, state.FollowUpQuestion);
        Assert.Equal("Punta Cana", state.PackageState!.Destination);
    }

    private static async Task<ConversationState> Build(StateManagerFactory factory, string prompt) =>
        (await factory.StateManager.BuildStateAsync(StateManagerFactory.SessionId, prompt, StateManagerFactory.Origin, new NullChatEventSink())).State;
}
