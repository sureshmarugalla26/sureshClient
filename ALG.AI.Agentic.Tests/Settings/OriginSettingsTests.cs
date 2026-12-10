using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Origin;

namespace ALG.AI.Agentic.Tests.Settings;

/// <summary>Spec 0014 AC13: the Origins section's startup validation names the exact problem.</summary>
public sealed class OriginSettingsTests
{
    [Theory]
    [InlineData("", "JFK", "Origins:Airports must name at least one airport.")]
    [InlineData(" ; ", "JFK", "Origins:Airports must name at least one airport.")]
    [InlineData("AT=Atlanta", "JFK", "Origins:Airports entry 'AT=Atlanta' must be CODE=Name with a 3-letter code.")]
    [InlineData("Atlanta", "JFK", "Origins:Airports entry 'Atlanta' must be CODE=Name with a 3-letter code.")]
    [InlineData("AT1=Atlanta", "JFK", "Origins:Airports entry 'AT1=Atlanta' must be CODE=Name with a 3-letter code.")]
    [InlineData("ATL=", "JFK", "Origins:Airports has a blank name for ATL.")]
    [InlineData("ATL=Atlanta;atl=Atlanta again", "JFK", "Origins:Airports lists ATL more than once.")]
    [InlineData("ATL=Atlanta", "NY", "Origins:DefaultCode must be a 3-letter code.")]
    public void Validate_ShouldFail_WhenInvalid(string airports, string defaultCode, string expected)
    {
        // Act
        var error = OriginSettings.Validate(new OriginSettings { Airports = airports, DefaultCode = defaultCode });

        // Assert
        Assert.Equal(expected, error);
    }

    [Fact]
    public void Validate_ShouldPass_WhenSeedList()
    {
        Assert.Null(OriginSettings.Validate(TestOrigins.Settings()));
    }

    [Fact]
    public void Validate_ShouldPass_WhenDisabled()
    {
        Assert.Null(OriginSettings.Validate(new OriginSettings { Enabled = false, Airports = "", DefaultCode = "x" }));
    }

    [Fact]
    public void AirportList_ShouldKeepConfiguredOrder()
    {
        // Act
        var codes = new OriginSettings { Airports = "JFK=New York - JFK; LGA=New York - La Guardia ;" }.AirportList.Select(a => a.Code);

        // Assert
        Assert.Equal(new[] { "JFK", "LGA" }, codes);
    }
}
