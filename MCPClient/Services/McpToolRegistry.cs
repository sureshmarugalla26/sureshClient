using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using MCPClient.API.Models;
using MCPClient.API.Models.RegisteredMcpTool;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace MCPClient.API.Services;

/// <summary>
/// Singleton MCP tool catalog shared across requests (spec 0003 C1). A loaded catalog is reused for
/// <see cref="ChatLatencySettings.ToolCatalogRefreshInterval"/>, refreshed on the same connection
/// after that, and dropped on any failure or tool-invocation exception. Loads are single-flight and
/// failures are never cached.
/// </summary>
public sealed class McpToolRegistry : IAsyncDisposable
{
    /// <summary>How long a replaced connection stays open for tool calls already in flight.</summary>
    public static readonly TimeSpan RetiredConnectionGrace = TimeSpan.FromMinutes(5);

    // ================================================================
    // ARIZE / OPENTELEMETRY
    // ================================================================
    private static readonly ActivitySource ActivitySource = new(Constants.ACTIVITY_SOURCE_NAME);

    private readonly IMcpToolSource _source;
    private readonly TimeSpan _refreshInterval;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<McpToolRegistry> _logger;

    private readonly object _sync = new();
    private readonly CancellationTokenSource _shutdown = new();

    // Guarded by _sync.
    private readonly List<RetiredConnection> _retired = [];
    private Task<ToolCatalogResult>? _inflight;
    private bool _disposed;

    private volatile CatalogSnapshot? _snapshot;

    // ================================================================
    // CONSTRUCTOR
    // ================================================================
    public McpToolRegistry(IMcpToolSource source, IOptions<ChatLatencySettings> options,
        TimeProvider timeProvider, ILogger<McpToolRegistry> logger)
    {
        _source = source;
        _refreshInterval = options.Value.ToolCatalogRefreshInterval;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    // ================================================================
    // GET REGISTERED TOOLS
    // ================================================================

    /// <summary>The catalog's tools and how they were obtained (cached, loaded, refreshed or empty).</summary>
    public async Task<ToolCatalogResult> GetToolsWithOutcomeAsync(CancellationToken cancellationToken = default)
    {
        // Fast path: no lock.
        var snapshot = _snapshot;
        if (snapshot is not null && IsFresh(snapshot))
        {
            return new ToolCatalogResult(snapshot.Tools.ToList(), CatalogOutcome.Cached);
        }

        // Slow path: join the in-flight operation, or start one.
        Task<ToolCatalogResult> operation;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _inflight ??= RunOperationAsync();
            operation = _inflight;
        }

        var result = await operation.WaitAsync(cancellationToken);
        return result with { Tools = result.Tools.ToList() };
    }

    /// <summary>
    /// Discovers MCP servers and their tools; the catalog is kept across requests.
    /// </summary>
    public async Task<IReadOnlyList<RegisteredMcpTool>> GetToolsAsync(CancellationToken cancellationToken = default)
    {
        return (await GetToolsWithOutcomeAsync(cancellationToken)).Tools;
    }

    /// <summary>
    /// A live connect + list + dispose for <c>/health</c>; never touches the cache. Returns the tool
    /// count, or 0 (logged as an error) on any failure except cancellation, which propagates.
    /// </summary>
    public async Task<int> ProbeAsync(CancellationToken cancellationToken = default)
    {
        IAsyncDisposable? connection = null;
        try
        {
            connection = await _source.ConnectAsync(cancellationToken);
            var tools = await _source.ListToolsAsync(connection, static () => { }, cancellationToken);
            return tools.Count;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MCP probe failed. Server={ServerName}", Constants.SERVERNAME);
            return 0;
        }
        finally
        {
            if (connection is not null)
            {
                await DisposeConnectionAsync(connection);
            }
        }
    }

    // ================================================================
    // SINGLE-FLIGHT OPERATION
    // ================================================================

    private async Task<ToolCatalogResult> RunOperationAsync()
    {
        // Return before doing any work, so _inflight is assigned (under the caller's lock) before
        // the finally below can clear it, even when every await completes synchronously.
        await Task.Yield();

        try
        {
            return await LoadOrRefreshAsync(_shutdown.Token);
        }
        finally
        {
            lock (_sync)
            {
                _inflight = null;
            }
        }
    }

    private async Task<ToolCatalogResult> LoadOrRefreshAsync(CancellationToken cancellationToken)
    {
        await SweepRetiredAsync();

        var snapshot = _snapshot;

        if (snapshot is not null && IsFresh(snapshot))
        {
            // Another operation stored a fresh catalog after this caller missed the fast path.
            return new ToolCatalogResult(snapshot.Tools, CatalogOutcome.Cached);
        }

        if (snapshot is not null && !snapshot.Generation.Invalidated && _refreshInterval > TimeSpan.Zero)
        {
            var refreshed = await TryRefreshAsync(snapshot, cancellationToken);
            if (refreshed is not null)
            {
                return refreshed;
            }
        }

        if (snapshot is not null)
        {
            Retire(snapshot);
        }

        return await LoadAsync(cancellationToken);
    }

    private async Task<ToolCatalogResult?> TryRefreshAsync(CatalogSnapshot snapshot, CancellationToken cancellationToken)
    {
        var generation = new CatalogGeneration();
        try
        {
            var tools = await _source.ListToolsAsync(snapshot.Connection, generation.Invalidate, cancellationToken);
            if (tools.Count == 0)
            {
                _logger.LogWarning("MCP tool catalog refresh returned no tools; reconnecting. Server={ServerName}", Constants.SERVERNAME);
                return null;
            }

            Store(new CatalogSnapshot(snapshot.Connection, tools, _timeProvider.GetUtcNow(), generation));
            return new ToolCatalogResult(tools, CatalogOutcome.Refreshed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "MCP tool catalog refresh failed; reconnecting. Server={ServerName}", Constants.SERVERNAME);
            return null;
        }
    }

    private async Task<ToolCatalogResult> LoadAsync(CancellationToken cancellationToken)
    {
        // --------------------------------------------------------
        // ROOT ACTIVITY: MCP REGISTRY INITIALIZATION
        // --------------------------------------------------------
        using var registryActivity = ActivitySource.StartActivity(Constants.MCPTOOLREGISTRYINITIALIZATION, ActivityKind.Internal);
        registryActivity?.SetTag(Constants.MCP_SERVER_NAME, Constants.SERVERNAME);

        IAsyncDisposable? connection = null;
        try
        {
            connection = await _source.ConnectAsync(cancellationToken);

            var generation = new CatalogGeneration();
            var tools = await _source.ListToolsAsync(connection, generation.Invalidate, cancellationToken);

            if (tools.Count == 0)
            {
                throw new InvalidOperationException("The MCP server exposed no tools.");
            }

            Store(new CatalogSnapshot(connection, tools, _timeProvider.GetUtcNow(), generation));
            connection = null;

            registryActivity?.SetTag(Constants.MCP_TOOL_DISCOVERED_COUNT, tools.Count);
            registryActivity?.SetTag(Constants.MCP_TOOL_REGISTERED_COUNT, tools.Count);
            registryActivity?.SetTag(Constants.MCP_SERVER_COUNT, 1);
            registryActivity?.SetTag(Constants.TRACESTATUS, Constants.SUCCESS);
            registryActivity?.SetStatus(ActivityStatusCode.Ok);
            _logger.LogInformation("MCP capability registry initialized. Servers={ServerCount}, Tools={ToolCount}", 1, tools.Count);

            return new ToolCatalogResult(tools, CatalogOutcome.Loaded);
        }
        catch (OperationCanceledException)
        {
            registryActivity?.SetTag(Constants.TRACESTATUS, Constants.FAILED);
            registryActivity?.SetStatus(ActivityStatusCode.Error, "MCP initialization cancelled");
            throw;
        }
        catch (Exception ex)
        {
            registryActivity?.SetTag(Constants.TRACESTATUS, Constants.FAILED);
            registryActivity?.SetTag(Constants.ERRORTYPE, ex.GetType().FullName);
            registryActivity?.SetTag(Constants.ERRORMESSAGE, ex.Message);
            registryActivity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            _logger.LogError(ex, "Failed to initialize MCP server {ServerName}", Constants.SERVERNAME);
            _logger.LogInformation("MCP capability registry initialized. Servers={ServerCount}, Tools={ToolCount}", 0, 0);

            return new ToolCatalogResult([], CatalogOutcome.Empty);
        }
        finally
        {
            // A connection that was never stored was never handed to a request: dispose it now.
            if (connection is not null)
            {
                await DisposeConnectionAsync(connection);
            }
        }
    }

    private bool IsFresh(CatalogSnapshot snapshot) =>
        !snapshot.Generation.Invalidated
        && _timeProvider.GetUtcNow() - snapshot.LoadedAt < _refreshInterval;

    private void Store(CatalogSnapshot snapshot)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                // Shutting down: the caller's finally disposes a connection it still owns; a refresh
                // reuses the stored connection, which DisposeAsync already disposed.
                throw new OperationCanceledException("The MCP tool registry is shutting down.");
            }

            _snapshot = snapshot;
        }
    }

    // ================================================================
    // RETIRED CONNECTIONS
    // ================================================================

    private void Retire(CatalogSnapshot snapshot)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_snapshot, snapshot))
            {
                _snapshot = null;
            }

            if (!_disposed)
            {
                _retired.Add(new RetiredConnection(snapshot.Connection, _timeProvider.GetUtcNow()));
            }
        }
    }

    private async Task SweepRetiredAsync()
    {
        List<IAsyncDisposable> due;
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow();
            due = _retired
                .Where(r => now - r.RetiredAt >= RetiredConnectionGrace)
                .Select(r => r.Connection)
                .ToList();
            _retired.RemoveAll(r => due.Contains(r.Connection));
        }

        foreach (var connection in due)
        {
            await DisposeConnectionAsync(connection);
        }
    }

    // ================================================================
    // DISPOSE MCP CLIENTS
    // ================================================================

    public async ValueTask DisposeAsync()
    {
        List<IAsyncDisposable> connections;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            connections = _retired.Select(r => r.Connection).ToList();
            _retired.Clear();

            if (_snapshot is { } snapshot)
            {
                connections.Add(snapshot.Connection);
                _snapshot = null;
            }
        }

        _shutdown.Cancel();

        foreach (var connection in connections.Distinct())
        {
            await DisposeConnectionAsync(connection);
        }
    }

    private async Task DisposeConnectionAsync(IAsyncDisposable connection)
    {
        try
        {
            await connection.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while disposing MCP client.");
        }
    }

    private sealed record CatalogSnapshot(
        IAsyncDisposable Connection,
        IReadOnlyList<RegisteredMcpTool> Tools,
        DateTimeOffset LoadedAt,
        CatalogGeneration Generation);

    private sealed record RetiredConnection(IAsyncDisposable Connection, DateTimeOffset RetiredAt);

    /// <summary>One load or refresh; a tool from it that throws marks it invalid.</summary>
    private sealed class CatalogGeneration
    {
        private volatile bool _invalidated;

        public bool Invalidated => _invalidated;

        public void Invalidate() => _invalidated = true;
    }
}
