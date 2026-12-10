using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Tests.Streaming;
using MCPClient.API.Models;
using MCPClient.API.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace ALG.AI.Agentic.Tests.ToolCatalog;

/// <summary>
/// Spec 0003 C1: the singleton tool catalog — reuse, refresh, failures, invalidation, single-flight,
/// retired-connection disposal (AC1–AC4) and the live probe (AC5).
/// </summary>
public sealed class McpToolRegistryTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private readonly TestLogger<McpToolRegistry> _logger = new();
    private readonly ManualTimeProvider _clock = new();

    // ---------------------------------------------------------------- AC1

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldReuseSnapshot_WithinInterval()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA", "ToolB");
        await using var registry = CreateRegistry(source, Interval);

        // Act
        var first = await registry.GetToolsWithOutcomeAsync();
        _clock.Advance(Interval - TimeSpan.FromTicks(1));
        var second = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Equal(1, source.ConnectCalls);
        Assert.Equal(1, source.ListCalls);
        Assert.Equal(CatalogOutcome.Loaded, first.Outcome);
        Assert.Equal(CatalogOutcome.Cached, second.Outcome);
        Assert.Equal(new[] { "ToolA", "ToolB" }, first.Tools.Select(t => t.ToolName));
        Assert.Equal(first.Tools.Select(t => t.Tool), second.Tools.Select(t => t.Tool));
    }

    // ---------------------------------------------------------------- AC2

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldRefreshOnSameConnection_AfterInterval()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA", "ToolB");
        await using var registry = CreateRegistry(source, Interval);
        await registry.GetToolsWithOutcomeAsync();

        // Act
        _clock.Advance(Interval);
        var refreshed = await registry.GetToolsWithOutcomeAsync();
        var afterRefresh = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Equal(CatalogOutcome.Refreshed, refreshed.Outcome);
        Assert.Equal(CatalogOutcome.Cached, afterRefresh.Outcome);
        Assert.Equal(1, source.ConnectCalls);
        Assert.Equal(2, source.ListCalls);
        Assert.Same(source.ListedOn[0], source.ListedOn[1]);
        Assert.Equal(2, refreshed.Tools.Count);
    }

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldReconnectAndRetire_WhenRefreshFails()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA", "ToolB")
        {
            ListFailure = n => n == 2 ? new HttpRequestException("refresh failed") : null
        };
        await using var registry = CreateRegistry(source, Interval);
        await registry.GetToolsWithOutcomeAsync();

        // Act
        _clock.Advance(Interval);
        var result = await registry.GetToolsWithOutcomeAsync();

        // Assert: the same operation reconnected and loaded; the old connection is retired, not disposed.
        Assert.Equal(CatalogOutcome.Loaded, result.Outcome);
        Assert.Equal(2, source.ConnectCalls);
        Assert.Same(source.Connections[1], source.ListedOn[2]);
        Assert.False(source.Connections[0].IsDisposed);

        await registry.DisposeAsync();
        Assert.True(source.Connections[0].IsDisposed);
    }

    // ---------------------------------------------------------------- AC3

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetToolsWithOutcomeAsync_ShouldNotCacheFailure_AndDisposeConnection(bool listThrows)
    {
        // Arrange: the first list throws, or returns no tools.
        var source = new FakeMcpToolSource("ToolA", "ToolB")
        {
            ListFailure = n => listThrows && n == 1 ? new HttpRequestException("list failed") : null,
            ListReturnsNoTools = n => !listThrows && n == 1
        };
        await using var registry = CreateRegistry(source, Interval);

        // Act
        var first = await registry.GetToolsWithOutcomeAsync();
        var second = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Equal(CatalogOutcome.Empty, first.Outcome);
        Assert.Empty(first.Tools);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error && e.Message.StartsWith("Failed to initialize MCP server", StringComparison.Ordinal));
        Assert.True(source.Connections[0].IsDisposed);
        Assert.Equal(2, source.ConnectCalls);
        Assert.Equal(CatalogOutcome.Loaded, second.Outcome);
        Assert.False(source.Connections[1].IsDisposed);
    }

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldReturnEmpty_WhenConnectThrowsInvalidOperation()
    {
        // Arrange: what McpClientFactoryService throws when "MCPServer" is missing.
        var source = new FakeMcpToolSource("ToolA")
        {
            ConnectFailure = _ => new InvalidOperationException("MCP endpoint for server 'x' is not configured.")
        };
        await using var registry = CreateRegistry(source, Interval);

        // Act
        var result = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Equal(CatalogOutcome.Empty, result.Outcome);
        Assert.Empty(result.Tools);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldStoreLoad_WhenCallerCancelsWhileInFlight()
    {
        // Arrange
        var connectEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeMcpToolSource("ToolA", "ToolB")
        {
            ConnectGate = async (_, _) =>
            {
                connectEntered.TrySetResult();
                await releaseConnect.Task;
            }
        };
        await using var registry = CreateRegistry(source, Interval);
        using var caller = new CancellationTokenSource();

        // Act
        var cancelledCall = registry.GetToolsWithOutcomeAsync(caller.Token);
        await connectEntered.Task.WaitAsync(TestTimeout);
        caller.Cancel();
        var exception = await Record.ExceptionAsync(() => cancelledCall);

        releaseConnect.SetResult();
        var next = await registry.GetToolsWithOutcomeAsync().WaitAsync(TestTimeout);
        var third = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(2, next.Tools.Count);
        Assert.Equal(CatalogOutcome.Cached, third.Outcome);
        Assert.Equal(1, source.ConnectCalls);
        Assert.False(source.Connections[0].IsDisposed);
    }

    // ---------------------------------------------------------------- AC4: invalidation

    public static TheoryData<Exception> InvalidatingExceptions => new()
    {
        new HttpRequestException("connection reset"),
        new McpProtocolException("Unknown tool: ToolA", McpErrorCode.InvalidParams),
        new InvalidOperationException("tool failed")
    };

    [Theory]
    [MemberData(nameof(InvalidatingExceptions))]
    public async Task GetToolsWithOutcomeAsync_ShouldReconnect_AfterInvocationFailure(Exception toolException)
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA", "ToolB");
        await using var registry = CreateRegistry(source, Interval);
        var tools = (await registry.GetToolsWithOutcomeAsync()).Tools;
        source.ToolException = toolException;

        // Act
        var thrown = await Record.ExceptionAsync(() => tools[0].Tool.InvokeAsync(new AIFunctionArguments()).AsTask());
        source.ToolException = null;
        var next = await registry.GetToolsWithOutcomeAsync();

        // Assert: the exception reaches the caller unchanged, and the next call reconnects.
        Assert.Same(toolException, thrown);
        Assert.Equal(CatalogOutcome.Loaded, next.Outcome);
        Assert.Equal(2, source.ConnectCalls);
        Assert.False(source.Connections[0].IsDisposed);
    }

    public static TheoryData<Exception> CancellationExceptions => new()
    {
        new OperationCanceledException("cancelled"),
        new TaskCanceledException("HTTP timeout")
    };

    [Theory]
    [MemberData(nameof(CancellationExceptions))]
    public async Task GetToolsWithOutcomeAsync_ShouldNotInvalidate_OnToolCancellation(Exception toolException)
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA");
        await using var registry = CreateRegistry(source, Interval);
        var tools = (await registry.GetToolsWithOutcomeAsync()).Tools;
        source.ToolException = toolException;

        // Act
        var thrown = await Record.ExceptionAsync(() => tools[0].Tool.InvokeAsync(new AIFunctionArguments()).AsTask());
        var next = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Same(toolException, thrown);
        Assert.Equal(CatalogOutcome.Cached, next.Outcome);
        Assert.Equal(1, source.ConnectCalls);
    }

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldIgnoreStaleGenerationFailure()
    {
        // Arrange: load (generation 1), then refresh (generation 2).
        var source = new FakeMcpToolSource("ToolA");
        await using var registry = CreateRegistry(source, Interval);
        var oldTools = (await registry.GetToolsWithOutcomeAsync()).Tools;
        _clock.Advance(Interval);
        var refreshed = await registry.GetToolsWithOutcomeAsync();
        source.ToolException = new HttpRequestException("old generation failed");

        // Act: a tool from generation 1 fails after the refresh.
        await Record.ExceptionAsync(() => oldTools[0].Tool.InvokeAsync(new AIFunctionArguments()).AsTask());
        var next = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Equal(CatalogOutcome.Refreshed, refreshed.Outcome);
        Assert.Equal(CatalogOutcome.Cached, next.Outcome);
        Assert.Equal(1, source.ConnectCalls);
    }

    // ---------------------------------------------------------------- AC4: single-flight

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldLoadOnce_UnderConcurrency()
    {
        // Arrange
        var releaseConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeMcpToolSource("ToolA", "ToolB")
        {
            ConnectGate = (_, _) => releaseConnect.Task
        };
        await using var registry = CreateRegistry(source, Interval);

        // Act: 20 concurrent first calls, all made while the load is held open.
        var calls = await StartConcurrentCallsAsync(registry, 20);
        releaseConnect.SetResult();
        var results = await Task.WhenAll(calls).WaitAsync(TestTimeout);

        // Assert
        Assert.Equal(1, source.ConnectCalls);
        Assert.All(results, r => Assert.Equal(CatalogOutcome.Loaded, r.Outcome));
        Assert.All(results, r => Assert.Equal(2, r.Tools.Count));
    }

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldShareFailedLoad_WithQueuedCallers()
    {
        // Arrange: the first connect fails once released.
        var releaseConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeMcpToolSource("ToolA", "ToolB")
        {
            ConnectGate = (n, _) => n == 1 ? releaseConnect.Task : Task.CompletedTask,
            ConnectFailure = n => n == 1 ? new HttpRequestException("MCP server down") : null
        };
        await using var registry = CreateRegistry(source, Interval);

        // Act
        var calls = await StartConcurrentCallsAsync(registry, 20);
        releaseConnect.SetResult();
        var results = await Task.WhenAll(calls).WaitAsync(TestTimeout);
        var connectsAfterFailedLoad = source.ConnectCalls;
        var twentyFirst = await registry.GetToolsWithOutcomeAsync();

        // Assert: one attempt shared by all 20, then the 21st starts a new one.
        Assert.Equal(1, connectsAfterFailedLoad);
        Assert.All(results, r => Assert.Equal(CatalogOutcome.Empty, r.Outcome));
        Assert.All(results, r => Assert.Empty(r.Tools));
        Assert.Equal(2, source.ConnectCalls);
        Assert.Equal(CatalogOutcome.Loaded, twentyFirst.Outcome);
    }

    // ---------------------------------------------------------------- AC4: disposal

    [Fact]
    public async Task GetToolsWithOutcomeAsync_ShouldDisposeRetiredConnection_OnFirstSlowPathAfterGrace()
    {
        // Arrange: interval 0, so every call is a slow-path load that retires the previous connection.
        var source = new FakeMcpToolSource("ToolA");
        var registry = CreateRegistry(source, TimeSpan.Zero);

        await registry.GetToolsWithOutcomeAsync();          // t=0: connection 1
        _clock.Advance(TimeSpan.FromMinutes(1));
        await registry.GetToolsWithOutcomeAsync();          // t=1: retires 1, connection 2

        // Act / Assert: just before the grace, connection 1 survives a slow-path call.
        _clock.Advance(McpToolRegistry.RetiredConnectionGrace - TimeSpan.FromTicks(1));
        await registry.GetToolsWithOutcomeAsync();          // t=6-: retires 2, connection 3
        Assert.False(source.Connections[0].IsDisposed);

        // The first slow-path call after the grace disposes it (and only it).
        _clock.Advance(TimeSpan.FromTicks(1));
        await registry.GetToolsWithOutcomeAsync();          // t=6: connection 1 has been retired 5 min
        Assert.True(source.Connections[0].IsDisposed);
        Assert.False(source.Connections[1].IsDisposed);
        Assert.False(source.Connections[2].IsDisposed);
        Assert.False(source.Connections[3].IsDisposed);

        // DisposeAsync disposes the current and every retired connection.
        await registry.DisposeAsync();
        Assert.All(source.Connections, c => Assert.True(c.IsDisposed));
    }

    // ---------------------------------------------------------------- AC5: probe

    [Fact]
    public async Task ProbeAsync_ShouldConnectEachTime_AndLeaveCacheEmpty()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA", "ToolB");
        await using var registry = CreateRegistry(source, Interval);

        // Act
        var first = await registry.ProbeAsync();
        var second = await registry.ProbeAsync();
        var catalog = await registry.GetToolsWithOutcomeAsync();

        // Assert
        Assert.Equal(2, first);
        Assert.Equal(2, second);
        Assert.True(source.Connections[0].IsDisposed);
        Assert.True(source.Connections[1].IsDisposed);
        Assert.Equal(CatalogOutcome.Loaded, catalog.Outcome);
        Assert.Equal(3, source.ConnectCalls);
    }

    [Fact]
    public async Task ProbeAsync_ShouldReturnZeroAndLogError_OnFailure()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA")
        {
            ListFailure = _ => new HttpRequestException("down")
        };
        await using var registry = CreateRegistry(source, Interval);

        // Act
        var count = await registry.ProbeAsync();

        // Assert
        Assert.Equal(0, count);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error && e.Exception is HttpRequestException);
        Assert.True(source.Connections[0].IsDisposed);
    }

    [Fact]
    public async Task ProbeAsync_ShouldPropagateCancellation()
    {
        // Arrange
        var source = new FakeMcpToolSource("ToolA")
        {
            ConnectFailure = _ => new OperationCanceledException("cancelled")
        };
        await using var registry = CreateRegistry(source, Interval);

        // Act / Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => registry.ProbeAsync());
    }

    private McpToolRegistry CreateRegistry(FakeMcpToolSource source, TimeSpan interval) =>
        new(source, Options.Create(new ChatLatencySettings { ToolCatalogRefreshInterval = interval }), _clock, _logger);

    /// <summary>Starts <paramref name="count"/> calls on pool threads and returns once every one has joined.</summary>
    private static async Task<Task<ToolCatalogResult>[]> StartConcurrentCallsAsync(McpToolRegistry registry, int count)
    {
        var joined = 0;
        var allJoined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = Enumerable.Range(0, count)
            .Select(_ => Task.Run(() =>
            {
                var call = registry.GetToolsWithOutcomeAsync();
                if (Interlocked.Increment(ref joined) == count)
                {
                    allJoined.TrySetResult();
                }

                return call;
            }))
            .ToArray();

        await allJoined.Task.WaitAsync(TestTimeout);
        return calls;
    }
}
