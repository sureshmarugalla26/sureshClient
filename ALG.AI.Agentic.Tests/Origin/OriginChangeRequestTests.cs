using MCPClient.API.Services.Origin;

namespace ALG.AI.Agentic.Tests.Origin;

/// <summary>Spec 0014 AC3 and AC17: which whole messages change the origin, and to what.</summary>
public sealed class OriginChangeRequestTests
{
    private static readonly OriginCatalog Catalog = TestOrigins.Catalog();

    [Theory]
    [InlineData("change origin to MLI", "MLI")]
    [InlineData("Change my origin to Moline", "MLI")]
    [InlineData("fly from Atlanta", "ATL")]
    [InlineData("Actually, I'm flying out of Newark please", "EWR")]
    [InlineData("switch my departure airport to bos", "BOS")]
    [InlineData("set home airport to Denver", "DEN")]
    [InlineData("update departure city to St Louis", "STL")]
    [InlineData("we are departing from Boston", "BOS")]
    [InlineData("I am leaving from Dallas.", "DFW")]
    [InlineData("my origin is Orlando", "MCO")]
    [InlineData("origin: MLI", "MLI")]
    [InlineData("change origin to LaGuardia", "LGA")]
    [InlineData("Can you change origin to MLI?", "MLI")]
    [InlineData("I’m flying out of O’Hare", "ORD")]
    [InlineData("change origin to Atlnta", "ATL")]
    [InlineData("fly from Honolulu", "HNL")]
    [InlineData("change origin to ATL", "ATL")]
    [InlineData("change origin Tampa", "TPA")]
    [InlineData("change the origin to Tampa", "TPA")]
    [InlineData("change origin from JFK to Tampa", "TPA")]
    [InlineData("set origin city Atlanta", "ATL")]
    [InlineData("Chanhe origin to San jose", "SJC")]
    [InlineData("chnage my origin to Tampa", "TPA")]
    public void Recognise_ShouldResolve_WhenCuePhrase(string message, string expected)
    {
        // Act
        var recognition = OriginChangeRequest.Recognise(message, Catalog);

        // Assert
        Assert.NotNull(recognition);
        Assert.Equal(expected, recognition.Match?.Code);
    }

    [Theory]
    [InlineData("change origin to Hawaii", "HNL,ITO,KOA,LIH,OGG")]
    [InlineData("fly from New York instead", "JFK,LGA")]
    [InlineData("pls fly from chicago thanks", "MDW,ORD")]
    public void Recognise_ShouldOfferTheChoices_WhenTheNameFitsSeveralAirports(string message, string expected)
    {
        var recognition = OriginChangeRequest.Recognise(message, Catalog);

        Assert.NotNull(recognition);
        Assert.Null(recognition.Match);
        Assert.True(recognition.Ambiguous);
        Assert.Equal(expected, string.Join(",", recognition.Choices!.Select(m => m.Code).Order()));
    }

    [Theory]
    [InlineData("Hawaii-Honolulu-Oahu (HNL)", "HNL")]
    [InlineData("New York - La Guardia (LGA)", "LGA")]               // a long option: 5 words
    [InlineData("Washington DC - Reagan National (DCA)", "DCA")]
    [InlineData("Maui", "OGG")]
    [InlineData("kona please", "KOA")]
    public void RecogniseChoice_ShouldReadTheAnswer_WhenWhichAirportWasAsked(string message, string expected)
    {
        var recognition = OriginChangeRequest.RecogniseChoice(message, OriginChangeRequest.ChoiceQuestion, Catalog);

        Assert.Equal(expected, recognition?.Match?.Code);
    }

    [Theory]
    [InlineData("Maui", "How many nights would you like to stay?")]   // not asked: an ordinary message
    [InlineData("Cancun in March", OriginChangeRequest.ChoiceQuestion)] // asked, but not an airport
    public void RecogniseChoice_ShouldReturnNull_WhenNotAnAnswerToWhichAirport(string message, string pending)
    {
        Assert.Null(OriginChangeRequest.RecogniseChoice(message, pending, Catalog));
    }

    [Theory]
    // AC6: an origin change, but not an offered airport.
    [InlineData("fly from Albany")]
    [InlineData("fly from Toronto")]
    [InlineData("change origin to XYZ")]
    public void Recognise_ShouldReturnNotFound_WhenAirportNotOffered(string message)
    {
        // Act
        var recognition = OriginChangeRequest.Recognise(message, Catalog);

        // Assert
        Assert.NotNull(recognition);
        Assert.False(recognition.Found);
    }

    [Theory]
    // AC17: trip requests and questions are not origin changes.
    [InlineData("fly from Atlanta to Cancun in March")]
    [InlineData("Cancun from Atlanta")]
    [InlineData("Can we fly from Atlanta?")]
    [InlineData("fly from Atlanta for 7 nights")]
    [InlineData("fly from Atlanta on 2026-12-01")]
    [InlineData("fly from Atlanta or Boston")]
    [InlineData("fly from the big airport near my house please")]
    [InlineData("what is the origin of the name Aruba")]
    [InlineData("Punta Cana packages")]
    [InlineData("change departure date")]
    [InlineData("change origin Albany")]
    [InlineData("")]
    public void Recognise_ShouldReturnNull_WhenNotAnOriginChange(string message)
    {
        Assert.Null(OriginChangeRequest.Recognise(message, Catalog));
    }

    [Fact]
    public void Recognise_ShouldReturnNull_WhenDisabled()
    {
        Assert.Null(OriginChangeRequest.Recognise("change origin to MLI", TestOrigins.Catalog(enabled: false)));
    }
}
