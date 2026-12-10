using MCPClient.API.Intent.Root;
using MCPClient.API.Services.Origin;

namespace ALG.AI.Agentic.Tests.Origin;

/// <summary>Spec 0014 AC8: the one session origin, and when a request origin replaces it.</summary>
public sealed class SessionOriginTests
{
    [Theory]
    [InlineData("JFK", "JFK")]
    [InlineData("mli", "MLI")]
    [InlineData(" ATL ", "ATL")]
    [InlineData("XYZ", "XYZ")]
    [InlineData("Atlanta", "JFK")]
    [InlineData("", "JFK")]
    [InlineData(null, "JFK")]
    public void Apply_ShouldStartFromRequestOrDefault_WhenFirstTurn(string? request, string expected)
    {
        // Arrange
        var state = new ConversationState();

        // Act
        SessionOrigin.Apply(state, request, "JFK");

        // Assert
        Assert.Equal(expected, state.OriginCode);
    }

    [Fact]
    public void Apply_ShouldKeepChatOrigin_WhenRequestOriginUnchanged()
    {
        // Arrange: the UI sent JFK, then the guest changed to MLI in the chat.
        var state = new ConversationState();
        SessionOrigin.Apply(state, "JFK", "JFK");
        state.OriginCode = "MLI";

        // Act: the UI has not synced yet and sends JFK again.
        SessionOrigin.Apply(state, "JFK", "JFK");

        // Assert
        Assert.Equal("MLI", state.OriginCode);
    }

    [Fact]
    public void Apply_ShouldTakeRequestOrigin_WhenRequestOriginChanged()
    {
        // Arrange
        var state = new ConversationState();
        SessionOrigin.Apply(state, "JFK", "JFK");
        state.OriginCode = "MLI";

        // Act: the UI changed the origin (header, or syncing selectedOrg).
        SessionOrigin.Apply(state, "ATL", "JFK");

        // Assert
        Assert.Equal("ATL", state.OriginCode);
        Assert.Equal("ATL", state.RequestOrigin);
    }

    [Fact]
    public void Apply_ShouldKeepOrigin_WhenRequestOriginInvalid()
    {
        // Arrange
        var state = new ConversationState();
        SessionOrigin.Apply(state, "JFK", "JFK");
        state.OriginCode = "MLI";

        // Act
        SessionOrigin.Apply(state, "New York", "JFK");

        // Assert
        Assert.Equal("MLI", state.OriginCode);
        Assert.Equal("JFK", state.RequestOrigin);
    }
}
