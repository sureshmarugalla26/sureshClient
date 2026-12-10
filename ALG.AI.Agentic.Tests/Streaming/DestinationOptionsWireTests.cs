using System.Text;
using System.Text.Json;
using ALG.AI.Agentic.Tests.FollowUp;
using ALG.AI.Agentic.Tests.Latency;
using MCPClient.API.Intent.Models;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>
/// Spec 0009 AC12, end to end through the real ChatController, AgentOrchestrator and state managers:
/// <c>sublabel</c> is on the recommended destinations and absent (not null) on the other options,
/// identically in <c>/chat</c>, <c>/chatOld</c> and the stream's <c>followups</c> event.
/// </summary>
public sealed class DestinationOptionsWireTests
{
    private const string Prompt = "I'm looking for a trip with myself";

    private static OrchestratorHarness Harness() =>
        new(
            UserIntent.Package,
            packageExtractService: new CountingPackageExtractService(() => new PackageExtractionResult(), _ => "Where would you like to go? Options: Cancun, Aruba"),
            destinationAdvisor: new FakeDestinationAdvisor(),
            adviseDestinations: true);

    [Fact]
    public async Task Chat_ShouldSendSublabelsOnPicksOnly()
    {
        // Arrange
        var (controller, _, _) = Harness().Controller(CancellationToken.None);

        // Act
        var result = await controller.Chat(OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        AssertOptions(Serialize(result).GetProperty("data"));
    }

    [Fact]
    public async Task ChatOld_ShouldSendSublabelsOnPicksOnly()
    {
        // Arrange
        var (controller, _, _) = Harness().Controller(CancellationToken.None);

        // Act
        var result = await controller.Prompt(OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        Assert.Equal(200, result.Status);
        AssertOptions(Serialize(result).GetProperty("data"));
    }

    [Fact]
    public async Task Stream_ShouldSendSublabelsOnPicksOnly_InTheFollowupsEvent()
    {
        // Arrange
        var (controller, _, body) = Harness().Controller(CancellationToken.None);

        // Act
        await controller.Stream(OrchestratorHarness.Request(Prompt));

        // Assert
        var followups = Encoding.UTF8.GetString(body.ToArray())
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(raw => raw.StartsWith("event: followups\n", StringComparison.Ordinal))
            .Select(raw => JsonDocument.Parse(raw.Split('\n')[1]["data: ".Length..]).RootElement.Clone())
            .Single();
        AssertOptions(followups);
    }

    [Fact]
    public async Task Chat_ShouldSendNoSublabelAtAll_WhenTheAdvisorIsOff()
    {
        // Arrange: today's behaviour.
        var harness = new OrchestratorHarness(
            UserIntent.Package,
            packageExtractService: new CountingPackageExtractService(() => new PackageExtractionResult(), _ => "Where would you like to go? Options: Cancun, Aruba"),
            destinationAdvisor: new FakeDestinationAdvisor(),
            adviseDestinations: false);
        var (controller, _, _) = harness.Controller(CancellationToken.None);

        // Act
        var result = await controller.Chat(OrchestratorHarness.Request(Prompt), CancellationToken.None);

        // Assert
        var data = Serialize(result).GetProperty("data");
        var options = data.GetProperty("followupOptions").EnumerateArray().ToList();
        Assert.Equal(new[] { "Cancun", "Aruba" }, options.Select(o => o.GetProperty("question").GetString()));
        Assert.All(options, o => Assert.Equal(new[] { "question" }, o.EnumerateObject().Select(p => p.Name)));
    }

    private static void AssertOptions(JsonElement data)
    {
        Assert.Equal(FakeDestinationAdvisor.Intro, data.GetProperty("followUpQuestion").GetString());

        var options = data.GetProperty("followupOptions").EnumerateArray().ToList();
        Assert.Equal(
            new[] { "Aruba", "Cancun", "Curacao", "Help me choose", "See all 14 destinations" },
            options.Select(o => o.GetProperty("question").GetString()));

        foreach (var pick in options.Take(3))
        {
            Assert.Equal(new[] { "question", "sublabel" }, pick.EnumerateObject().Select(p => p.Name));
            Assert.False(string.IsNullOrWhiteSpace(pick.GetProperty("sublabel").GetString()));
        }

        Assert.Equal("Easy-going, sunny and safe to explore alone", options[0].GetProperty("sublabel").GetString());

        foreach (var other in options.Skip(3))
        {
            Assert.Equal(new[] { "question" }, other.EnumerateObject().Select(p => p.Name));
        }

        var component = data.GetProperty("followUpComponent");
        Assert.Equal("TDS", component.GetProperty("suggestionCd").GetString());
        Assert.Equal("List", component.GetProperty("componentType").GetString());
        Assert.Equal(1, component.GetProperty("numberOfSelection").GetInt32());
    }

    private static JsonElement Serialize(object value) =>
        JsonSerializer.SerializeToElement(value, RecordingChatEventSink.SerializerOptions);
}
