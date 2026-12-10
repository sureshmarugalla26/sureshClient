using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Streaming;
using MCPClient.API.Services;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Safety;

/// <summary>
/// Spec 0013 AC30: the built-in detector runs first and, when it finds PII, Azure Language is never called.
/// With <c>BuiltInEnabled=false</c> only Azure decides.
/// </summary>
public sealed class CompositePiiDetectionServiceTests
{
    private const string CardMessage = "my card is 4111 1111 1111 1111";
    private const string CleanMessage = "Cancun all inclusive for 5 nights";

    private static CompositePiiDetectionService Composite(OrchestratorHarness.FakePiiDetection azure, bool builtInEnabled = true) =>
        new(azure, Options.Create(new PiiDetectionSettings { BuiltInEnabled = builtInEnabled }));

    [Fact]
    public async Task ContainsPiiAsync_ShouldSkipAzure_WhenBuiltInFinds()
    {
        // Arrange
        var azure = new OrchestratorHarness.FakePiiDetection();

        // Act
        var found = await Composite(azure).ContainsPiiAsync(CardMessage);

        // Assert
        Assert.True(found);
        Assert.Equal(0, azure.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContainsPiiAsync_ShouldAskAzure_WhenBuiltInFindsNothing(bool azureResult)
    {
        // Arrange
        var azure = new OrchestratorHarness.FakePiiDetection { Result = azureResult };

        // Act
        var found = await Composite(azure).ContainsPiiAsync(CleanMessage);

        // Assert
        Assert.Equal(azureResult, found);
        Assert.Equal(1, azure.Calls);
    }

    [Fact]
    public async Task ContainsPiiAsync_ShouldSkipBuiltIn_WhenDisabled()
    {
        // Arrange: Azure says no, so only the built-in detector could say yes.
        var azure = new OrchestratorHarness.FakePiiDetection { Result = false };

        // Act
        var found = await Composite(azure, builtInEnabled: false).ContainsPiiAsync(CardMessage);

        // Assert
        Assert.False(found);
        Assert.Equal(1, azure.Calls);
    }

    [Fact]
    public async Task ContainsPiiAsync_ShouldPropagateCancel_WhenCallerCancelsDuringAzureCheck()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var azure = new OrchestratorHarness.FakePiiDetection { CancelDuringCheck = cancellation };

        // Act / Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Composite(azure).ContainsPiiAsync(CleanMessage, cancellation.Token));
    }
}
