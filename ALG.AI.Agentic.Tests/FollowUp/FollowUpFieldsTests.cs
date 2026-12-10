using MCPClient.API.StateManagement.Chat;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Spec 0005 AC18: call C's <c>field</c> values, trimmed and OrdinalIgnoreCase.</summary>
public sealed class FollowUpFieldsTests
{
    [Theory]
    [InlineData("destination")]
    [InlineData("travelDate")]
    [InlineData("nights")]
    [InlineData("other")]
    [InlineData(" Nights ")]
    [InlineData("TRAVELDATE")]
    public void IsRecognised_ShouldReturnTrue_ForKnownFields(string field)
    {
        // Act
        var recognised = FollowUpFields.IsRecognised(field);

        // Assert
        Assert.True(recognised);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bogus")]
    public void IsRecognised_ShouldReturnFalse_ForUnknownFields(string? field)
    {
        // Act
        var recognised = FollowUpFields.IsRecognised(field);

        // Assert
        Assert.False(recognised);
    }
}
