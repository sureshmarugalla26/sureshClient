using MCPClient.API.Services.FollowUp;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The passport answer: a U.S. passport is needed for every destination except Puerto Rico and the U.S.
/// Virgin Islands (U.S. territories); the U.S. Virgin Islands reply is the business's exact wording.
/// </summary>
public sealed class TravelDocumentsTests
{
    [Theory]
    [InlineData("Do I need a passport for the US Virgin Islands?")]
    [InlineData("passport required for USVI")]
    [InlineData("Do I need a passport to go to St. Thomas?")]
    [InlineData("is a passport needed for st croix")]
    [InlineData("do i need passport for virgin islands")]
    [InlineData("Do I need a pasport for the U.S. Virgin Islands?")]
    public void Answer_ShouldGiveTheUsviLine_WhenTheUsVirginIslandsAreAsked(string message)
    {
        Assert.Equal(TravelDocuments.UsVirginIslandsLine, TravelDocuments.Answer(message, null));
    }

    [Theory]
    [InlineData("Do I need a passport for Puerto Rico?")]
    [InlineData("passport for san juan?")]
    [InlineData("can I travel to Puerto Rico without a passport")]
    public void Answer_ShouldSayNotRequired_WhenPuertoRicoIsAsked(string message)
    {
        Assert.Equal(TravelDocuments.PuertoRicoLine, TravelDocuments.Answer(message, null));
    }

    [Theory]
    [InlineData("Do I need a passport for Jamaica?", "Jamaica")]
    [InlineData("passport required for cancun?", "Cancun")]
    [InlineData("do we need passports for punta cana", "the Dominican Republic")]
    [InlineData("Do I need a passport for the British Virgin Islands?", "the British Virgin Islands")]
    [InlineData("is a passport needed for cabo", "Los Cabos")]
    public void Answer_ShouldSayRequired_WhenAnotherPlaceIsAsked(string message, string place)
    {
        Assert.Equal($"Yes, a valid U.S. passport is required for travel to {place}.", TravelDocuments.Answer(message, null));
    }

    [Fact]
    public void Answer_ShouldNameBoth_WhenATerritoryAndAnotherPlaceAreAsked()
    {
        var answer = TravelDocuments.Answer("Do I need a passport for Puerto Rico or Aruba?", null);

        Assert.Equal(
            "U.S. passports are not required for travel to Puerto Rico, as it is a U.S. territory. A valid U.S. passport is required for travel to Aruba.",
            answer);
    }

    [Theory]
    [InlineData("Do I need a passport?", "CUN", "Yes, a valid U.S. passport is required for travel to Cancun.")]
    [InlineData("do i need a passport", "SJU", TravelDocuments.PuertoRicoLine)]
    [InlineData("What travel documents do I need?", "AUA", "Yes, a valid U.S. passport is required for travel to Aruba.")]
    public void Answer_ShouldUseTheTripDestination_WhenNoPlaceIsNamed(string message, string code, string expected)
    {
        Assert.Equal(expected, TravelDocuments.Answer(message, code));
    }

    [Theory]
    [InlineData("Do I need a passport?")]
    [InlineData("is passport mandatory")]
    public void Answer_ShouldGiveTheGeneralRule_WhenNoPlaceAndNoTrip(string message)
    {
        Assert.Equal(TravelDocuments.GeneralLine, TravelDocuments.Answer(message, null));
    }

    [Theory]
    [InlineData("Cancun packages in March, do I need a passport?")]   // a trip request too: the package flow
    [InlineData("Jamaica 5 nights, passport needed?")]
    [InlineData("book Aruba, do I need a passport")]
    [InlineData("I lost my passport, what do I do?")]                 // not a requirement question
    [InlineData("how do I renew my passport")]
    [InlineData("Cancun in March")]
    [InlineData("tell me about St. Thomas")]
    [InlineData("")]
    [InlineData(null)]
    public void Answer_ShouldBeNull_WhenNotAPurePassportRequirementQuestion(string? message)
    {
        Assert.Null(TravelDocuments.Answer(message, null));
    }
}
