using MCPClient.API.Intent.Models;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// POST api/chat/chat is the route the front end calls on every non-streaming host, so it must run
/// the agent exactly as POST api/chat/chatOld does (it used to return a hard-coded sample). Called
/// in-process: model binding and [ApiController] validation are not exercised here.
/// </summary>
public sealed class ChatControllerChatRouteTests
{
    [Fact]
    public async Task ChatRoute_ShouldRunTheAgent_LikeChatOld()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Chat(OrchestratorHarness.Request("hi"), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Null(result.ErrorMessage);
        var data = Assert.IsType<MCPClient.API.Models.Chat.ChatResponseData>(result.Data);
        Assert.Equal("hi", data.User);
        Assert.Equal("Welcome! Great to have you here.", data.Assistant);
        Assert.Equal(1, harness.SavedLines);
    }

    [Fact]
    public async Task ChatRoute_ShouldRejectBlankMessage_LikeChatOld()
    {
        // Arrange
        var harness = new OrchestratorHarness(UserIntent.Greeting);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Chat(OrchestratorHarness.Request("  "), CancellationToken.None);

        // Assert
        Assert.Equal(400, result.Status);
        Assert.Equal("Message is required.", result.ErrorMessage);
        Assert.Equal(0, harness.SavedLines);
    }
}
