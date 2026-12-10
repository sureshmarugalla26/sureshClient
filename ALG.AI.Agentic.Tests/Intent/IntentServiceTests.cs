using ALG.AI.Agentic.Tests.Advisor;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.OpenAI;
using MCPClient.API.Intent.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.Intent;

/// <summary>
/// Spec 0013 AC8 and AC24: ClassifyAsync maps the classifier's raw "topic" to a service topic only
/// for an exact name, and never returns the routing-only ServiceRedirect intent.
/// </summary>
public sealed class IntentServiceTests
{
    private static IntentService Service(string reply) =>
        new(new IntentOpenAIService(new ReplyChatClient(reply), NullLogger<IntentOpenAIService>.Instance));

    [Theory]
    [InlineData("\"Spaceflight\"")]
    [InlineData("\"3\"")]
    [InlineData("3")]
    [InlineData("\"Cruises, Dominica\"")]
    [InlineData("\"None\"")]
    [InlineData("null")]
    [InlineData("{\"name\":\"Cruises\"}")]
    [InlineData("[\"Cruises\"]")]
    // Spec 0013 section 4.6: only the safety gate finds UnsafeRequest; IntentService never maps it.
    [InlineData("\"UnsafeRequest\"")]
    [InlineData(null)]
    public async Task ClassifyAsync_ShouldReturnNoneTopic_WhenTopicInvalid(string? topicJson)
    {
        // Arrange: null means no topic field at all.
        var reply = topicJson is null
            ? "{\"intent\":\"Resort\",\"confidence\":0.9}"
            : $"{{\"intent\":\"Resort\",\"confidence\":0.9,\"topic\":{topicJson}}}";

        // Act
        var result = await Service(reply).ClassifyAsync("anything");

        // Assert: the intent is parsed exactly as without a topic.
        Assert.Equal(ServiceTopic.None, result.Topic);
        Assert.Equal(UserIntent.Resort, result.Intent);
    }

    [Theory]
    [InlineData("cruises", ServiceTopic.Cruises)]
    [InlineData(" Dominica ", ServiceTopic.Dominica)]
    [InlineData("CustomerSupport", ServiceTopic.CustomerSupport)]
    [InlineData("CANADAPACKAGES", ServiceTopic.CanadaPackages)]
    [InlineData("groupbooking", ServiceTopic.GroupBooking)]
    [InlineData("TravelInsurance", ServiceTopic.TravelInsurance)]
    [InlineData("GroundTransportation", ServiceTopic.GroundTransportation)]
    public async Task ClassifyAsync_ShouldMapTopic_WhenNameMatches(string topic, ServiceTopic expected)
    {
        // Act
        var result = await Service($"{{\"intent\":\"General\",\"topic\":\"{topic}\"}}").ClassifyAsync("anything");

        // Assert
        Assert.Equal(expected, result.Topic);
        Assert.Equal(UserIntent.General, result.Intent);
    }

    [Theory]
    [InlineData("\"ServiceRedirect\"")]
    [InlineData("42")]
    public async Task ClassifyAsync_ShouldReturnGeneral_WhenIntentIsServiceRedirectOrUndefined(string intentJson)
    {
        // Act
        var result = await Service($"{{\"intent\":{intentJson},\"topic\":\"Cruises\"}}").ClassifyAsync("anything");

        // Assert: ServiceRedirect is produced only by routing; the topic is still read.
        Assert.Equal(UserIntent.General, result.Intent);
        Assert.Equal(ServiceTopic.Cruises, result.Topic);
    }

    [Fact]
    public async Task ClassifyAsync_ShouldReturnGeneral_WhenIntentIsOriginChange()
    {
        // Act
        var result = await Service("{\"intent\":\"OriginChange\"}").ClassifyAsync("change origin to MLI");

        // Assert: spec 0014 AC17 - OriginChange is produced only by routing.
        Assert.Equal(UserIntent.General, result.Intent);
    }

    [Fact]
    public async Task ClassifyAsync_ShouldKeepDefinedIntent_WhenNotServiceRedirect()
    {
        // Act
        var result = await Service("{\"intent\":\"ServiceRequest\"}").ClassifyAsync("Book this hotel");

        // Assert: the accept half of the guard.
        Assert.Equal(UserIntent.ServiceRequest, result.Intent);
        Assert.Equal(ServiceTopic.None, result.Topic);
    }
}
