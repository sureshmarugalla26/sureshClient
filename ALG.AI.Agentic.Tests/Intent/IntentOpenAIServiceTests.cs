using ALG.AI.Agentic.Tests.Advisor;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.OpenAI;
using MCPClient.API.Intent.Root;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.Intent;

/// <summary>Spec 0010: the classifier reads OutOfScope, and sees the pending follow-up question.</summary>
public sealed class IntentOpenAIServiceTests
{
    [Fact]
    public async Task DetectIntentAsync_ShouldReturnOutOfScope_WhenModelSaysOutOfScope()
    {
        // Arrange
        var service = new IntentOpenAIService(new ReplyChatClient("{\"intent\":\"OutOfScope\"}"), NullLogger<IntentOpenAIService>.Instance);

        // Act
        var result = await service.DetectIntentAsync("Who is modi");

        // Assert
        Assert.NotNull(result);
        Assert.Equal(UserIntent.OutOfScope, result!.Intent);
    }

    [Fact]
    public async Task DetectIntentAsync_ShouldSendPendingQuestionAndResumedIntent_InContext()
    {
        // Arrange
        var client = new ReplyChatClient("{\"intent\":\"Package\"}");
        var service = new IntentOpenAIService(client, NullLogger<IntentOpenAIService>.Instance);
        var state = new ConversationState
        {
            Intent = UserIntent.Greeting,
            ResumesPackage = true,
            FollowUpQuestion = "How many nights?"
        };

        // Act
        await service.DetectIntentAsync("5", state);

        // Assert
        var text = Normalised(client);
        Assert.Contains("Pending Follow-up Question:\nHow many nights?", text);
        Assert.Contains("Previous Intent:\nPackage", text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DetectIntentAsync_ShouldSendNoneAsPendingQuestion_WhenThereIsNoQuestion(string? question)
    {
        // Arrange
        var client = new ReplyChatClient("{\"intent\":\"General\"}");
        var service = new IntentOpenAIService(client, NullLogger<IntentOpenAIService>.Instance);
        var state = new ConversationState { Intent = UserIntent.Greeting, ResumesPackage = true, FollowUpQuestion = question };

        // Act
        await service.DetectIntentAsync("hello", state);

        // Assert
        Assert.Contains("Pending Follow-up Question:\nNone", Normalised(client));
    }

    [Fact]
    public async Task DetectIntentAsync_ShouldKeepTheStoredIntent_WhenThePackageFlowWasNotResumed()
    {
        // Arrange
        var client = new ReplyChatClient("{\"intent\":\"General\"}");
        var service = new IntentOpenAIService(client, NullLogger<IntentOpenAIService>.Instance);
        var state = new ConversationState { Intent = UserIntent.Greeting, ResumesPackage = false };

        // Act
        await service.DetectIntentAsync("hello", state);

        // Assert
        Assert.Contains("Previous Intent:\nGreeting", Normalised(client));
    }

    // Spec 0013 AC24: the model never sees the routing-only label, so it cannot echo it back.
    [Fact]
    public async Task DetectIntentAsync_ShouldSendServiceRequest_WhenStoredIntentIsServiceRedirect()
    {
        // Arrange
        var client = new ReplyChatClient("{\"intent\":\"General\"}");
        var service = new IntentOpenAIService(client, NullLogger<IntentOpenAIService>.Instance);
        var state = new ConversationState { Intent = UserIntent.ServiceRedirect, ResumesPackage = false };

        // Act
        await service.DetectIntentAsync("ok thanks", state);

        // Assert
        var text = Normalised(client);
        Assert.Contains("Previous Intent:\nServiceRequest", text);
        Assert.DoesNotContain("ServiceRedirect", text);
    }

    private static string Normalised(ReplyChatClient client) =>
        string.Join("\n", client.LastMessages.Select(m => m.Text)).ReplaceLineEndings("\n");
}
