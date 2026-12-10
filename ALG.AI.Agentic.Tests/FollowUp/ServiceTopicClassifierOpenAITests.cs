using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Advisor;
using ALG.AI.Agentic.Tests.ToolCatalog;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services.FollowUp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0013 AC28 and AC32: the safety gate's focused topic classifier. It maps the model's topic name the
/// way IntentService does (whole name, any case, trimmed), returns null with a text-free Warning on a
/// timeout, an error or bad JSON, lets a caller cancel through, and its prompt has no in-scope rule.
/// </summary>
public sealed class ServiceTopicClassifierOpenAITests
{
    private const string Message = "is there a shuttle to my resort";

    private static (ServiceTopicClassifierOpenAI Classifier, TestLogger<ServiceTopicClassifierOpenAI> Logger) Create(IChatClient client, TimeSpan? timeout = null)
    {
        var logger = new TestLogger<ServiceTopicClassifierOpenAI>();
        var settings = new ServiceRedirectSettings { ClassifierTimeout = timeout ?? TimeSpan.FromSeconds(3) };

        return (new ServiceTopicClassifierOpenAI(client, Options.Create(settings), logger), logger);
    }

    [Theory]
    [InlineData("{\"topic\":\"CustomerSupport\"}", ServiceTopic.CustomerSupport)]
    [InlineData("{\"topic\":\"cruises\"}", ServiceTopic.Cruises)]
    [InlineData("{\"topic\":\"CANADAPACKAGES\"}", ServiceTopic.CanadaPackages)]
    [InlineData("{\"topic\":\" GroupBooking \"}", ServiceTopic.GroupBooking)]
    [InlineData("{\"topic\":\"TravelInsurance\"}", ServiceTopic.TravelInsurance)]
    [InlineData("{\"topic\":\"GroundTransportation\"}", ServiceTopic.GroundTransportation)]
    [InlineData("{\"topic\":\"Dominica\"}", ServiceTopic.Dominica)]
    [InlineData("{\"topic\":\"UnsafeRequest\"}", ServiceTopic.UnsafeRequest)]
    // A valid reply with no topic, or one that is not a whole topic name, is "no topic", not a failure.
    [InlineData("{\"topic\":null}", ServiceTopic.None)]
    [InlineData("{}", ServiceTopic.None)]
    [InlineData("{\"topic\":\"None\"}", ServiceTopic.None)]
    [InlineData("{\"topic\":\"Cruises, Dominica\"}", ServiceTopic.None)]
    [InlineData("{\"topic\":\"Spaceflight\"}", ServiceTopic.None)]
    [InlineData("{\"topic\":3}", ServiceTopic.None)]
    public async Task ClassifyAsync_ShouldMapTopic_WhenModelReturnsName(string reply, ServiceTopic expected)
    {
        // Arrange
        var client = new ReplyChatClient(reply);
        var (classifier, _) = Create(client);

        // Act
        var topic = await classifier.ClassifyAsync(Message);

        // Assert
        Assert.Equal(expected, topic);
    }

    [Fact]
    public async Task ClassifyAsync_ShouldSendFocusedPromptInJsonMode_WhenCalled()
    {
        // Arrange
        var client = new ReplyChatClient("{\"topic\":null}");
        var (classifier, _) = Create(client);

        // Act
        await classifier.ClassifyAsync(Message);

        // Assert: one call, the dedicated prompt, the guest message as the user turn, JSON, 20 tokens.
        var messages = Assert.Single(client.Calls);
        Assert.Equal(ServiceTopicPrompt.SystemPrompt(), messages[0].Text);
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Equal(Message, messages[1].Text);
        Assert.Equal(ChatRole.User, messages[1].Role);
        Assert.Equal(ChatResponseFormat.Json, client.Options?.ResponseFormat);
        Assert.Equal(20, client.Options?.MaxOutputTokens);
    }

    public static TheoryData<string> Failures => new() { "timeout", "error", "badJson" };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task ClassifyAsync_ShouldReturnNullAndLogWithoutText_WhenModelFails(string failure)
    {
        // Arrange
        var client = failure switch
        {
            "timeout" => new ReplyChatClient(async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return "{}";
            }),
            "error" => new ReplyChatClient(_ => throw new InvalidOperationException("model down")),
            _ => new ReplyChatClient("the topic is Cruises")
        };
        var (classifier, logger) = Create(client, TimeSpan.FromMilliseconds(50));

        // Act
        var topic = await classifier.ClassifyAsync(Message);

        // Assert
        Assert.Null(topic);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.DoesNotContain("shuttle", warning.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("shuttle", StringComparison.OrdinalIgnoreCase));
        Assert.Null(warning.Exception);
    }

    [Fact]
    public async Task ClassifyAsync_ShouldPropagateCancel_WhenCallerCancels()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var client = new ReplyChatClient(async token =>
        {
            cancellation.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return "{}";
        });
        var (classifier, _) = Create(client);

        // Act / Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => classifier.ClassifyAsync(Message, cancellation.Token));
    }

    // Spec 0013 AC32: the focused prompt names all eight topics and has no in-scope rule.
    [Fact]
    public void SystemPrompt_ShouldNameAllTopicsWithoutInScopeRule_WhenRead()
    {
        // Arrange
        var prompt = ServiceTopicPrompt.SystemPrompt();

        // Assert
        foreach (var topic in Enum.GetNames<ServiceTopic>().Where(name => name != nameof(ServiceTopic.None)))
        {
            Assert.Contains(topic, prompt, StringComparison.Ordinal);
        }

        Assert.Equal(8, Enum.GetNames<ServiceTopic>().Length - 1);
        Assert.DoesNotContain("in-scope wins", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("in-scope", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"topic\"", prompt, StringComparison.Ordinal);
    }
}
