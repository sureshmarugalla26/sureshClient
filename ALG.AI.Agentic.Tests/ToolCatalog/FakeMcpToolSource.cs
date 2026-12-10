using MCPClient.API.Interfaces;
using MCPClient.API.Models;
using MCPClient.API.Models.RegisteredMcpTool;
using MCPClient.API.Services.Validation;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace ALG.AI.Agentic.Tests.ToolCatalog;

/// <summary>
/// Hand-written <see cref="IMcpToolSource"/> (spec 0003 §6): counts connects and lists, scripts
/// failures and gates, and hands out connections that record disposal. Tools are real
/// <see cref="ValidatedMcpTool"/>s over <see cref="AIFunctionFactory"/> functions, wired to the
/// registry's <c>onInvocationFailure</c>.
/// </summary>
public sealed class FakeMcpToolSource : IMcpToolSource
{
    public const string PackagesTool = "GetSuggestionPackages";
    public const string ResortTool = "GetResortContent";
    public const string PowerReviewTool = "GetPowerReviews";

    /// <summary>The fixed package array <see cref="PackagesTool"/> returns.</summary>
    public const string PackagesJson =
        "[{\"hotelCode\":\"H1\",\"hotelName\":\"Hotel One\",\"destinationCode\":\"CUN\"},"
        + "{\"hotelCode\":\"H2\",\"hotelName\":\"Hotel Two\",\"destinationCode\":\"CUN\"}]";

    /// <summary>What <see cref="PackagesTool"/> returns; "[]" simulates a search that found nothing.</summary>
    public string PackagesResult { get; set; } = PackagesJson;

    /// <summary>Per-call results for <see cref="PackagesTool"/>, used in order before <see cref="PackagesResult"/>.</summary>
    public Queue<string> PackagesResults { get; } = new();

    /// <summary>The chatInputs argument of every <see cref="PackagesTool"/> call, in order.</summary>
    public List<string> PackageSearches { get; } = new();

    private readonly string[] _toolNames;
    private readonly object _sync = new();
    private int _connectCalls;
    private int _listCalls;
    private int _toolInvocations;

    /// <param name="toolNames">The tools every list returns; none by default (an empty catalog).</param>
    public FakeMcpToolSource(params string[] toolNames)
    {
        _toolNames = toolNames;
    }

    /// <summary>The two tools the orchestrator paths need: the package search and resort content.</summary>
    public static FakeMcpToolSource WithShellyTools() => new(PackagesTool, ResortTool);

    /// <summary>
    /// What <see cref="PowerReviewTool"/> returns, in the "#"-separated format the orchestrator reads
    /// (<c>{"response":"Hotel A#Hotel B"}</c>). Unknown tools still return <c>{}</c>.
    /// </summary>
    public string PowerReviewResult { get; set; } = "{}";

    /// <summary>The resort JSON <see cref="ResortTool"/> returns (the resort name is configurable).</summary>
    public string ResortJson { get; set; } =
        "{\"response\":\"ok\",\"content\":{\"basicInfo\":{\"hotelCode\":\"BNG\",\"hotelName\":\"Beaches Negril Resort\",\"resortName\":\"Beaches Negril\"},\"pools\":5}}";

    public int ConnectCalls => Volatile.Read(ref _connectCalls);

    public int ListCalls => Volatile.Read(ref _listCalls);

    public int ToolInvocations => Volatile.Read(ref _toolInvocations);

    /// <summary>Every connection handed out, in order.</summary>
    public List<FakeConnection> Connections { get; } = new();

    /// <summary>The connection each list ran on, in order.</summary>
    public List<FakeConnection> ListedOn { get; } = new();

    /// <summary>Called with the 1-based connect number; a returned exception is thrown.</summary>
    public Func<int, Exception?>? ConnectFailure { get; set; }

    /// <summary>Called with the 1-based list number; a returned exception is thrown.</summary>
    public Func<int, Exception?>? ListFailure { get; set; }

    /// <summary>Called with the 1-based list number; true makes that list return no tools.</summary>
    public Func<int, bool>? ListReturnsNoTools { get; set; }

    /// <summary>Awaited (with the 1-based connect number) before a connect returns.</summary>
    public Func<int, CancellationToken, Task>? ConnectGate { get; set; }

    /// <summary>Thrown by every tool invocation while set.</summary>
    public Exception? ToolException { get; set; }

    public async Task<IAsyncDisposable> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var number = Interlocked.Increment(ref _connectCalls);

        if (ConnectGate is not null)
        {
            await ConnectGate(number, cancellationToken);
        }

        if (ConnectFailure?.Invoke(number) is { } failure)
        {
            throw failure;
        }

        var connection = new FakeConnection(number);
        lock (_sync)
        {
            Connections.Add(connection);
        }

        return connection;
    }

    public Task<IReadOnlyList<RegisteredMcpTool>> ListToolsAsync(
        IAsyncDisposable connection,
        Action onInvocationFailure,
        CancellationToken cancellationToken = default)
    {
        var number = Interlocked.Increment(ref _listCalls);
        lock (_sync)
        {
            ListedOn.Add((FakeConnection)connection);
        }

        if (ListFailure?.Invoke(number) is { } failure)
        {
            throw failure;
        }

        if (ListReturnsNoTools?.Invoke(number) == true)
        {
            return Task.FromResult<IReadOnlyList<RegisteredMcpTool>>(Array.Empty<RegisteredMcpTool>());
        }

        IReadOnlyList<RegisteredMcpTool> tools = _toolNames
            .Select(name => new RegisteredMcpTool
            {
                ServerName = "fake",
                Tool = new ValidatedMcpTool(
                    CreateFunction(name),
                    new McpToolValidator(NullLogger<McpToolValidator>.Instance),
                    NullLogger<ValidatedMcpTool>.Instance,
                    onInvocationFailure)
            })
            .ToList();

        return Task.FromResult(tools);
    }

    private string NextPackages(AIFunctionArguments arguments)
    {
        lock (_sync)
        {
            PackageSearches.Add(System.Text.Json.JsonSerializer.Serialize(arguments.TryGetValue("chatInputs", out var inputs) ? inputs : null));
            return PackagesResults.Count > 0 ? PackagesResults.Dequeue() : PackagesResult;
        }
    }

    private AIFunction CreateFunction(string name)
    {
        return AIFunctionFactory.Create(
            (AIFunctionArguments arguments) =>
            {
                Interlocked.Increment(ref _toolInvocations);

                if (ToolException is { } exception)
                {
                    throw exception;
                }

                var text = name switch
                {
                    PackagesTool => NextPackages(arguments),
                    ResortTool => ResortJson,
                    PowerReviewTool => PowerReviewResult,
                    _ => "{}"
                };

                return new TextContent(text);
            },
            name);
    }
}

/// <summary>A connection handed out by <see cref="FakeMcpToolSource"/>; records its disposal.</summary>
public sealed class FakeConnection : IAsyncDisposable
{
    private int _disposeCount;

    public FakeConnection(int number)
    {
        Number = number;
    }

    public int Number { get; }

    public bool IsDisposed => Volatile.Read(ref _disposeCount) > 0;

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _disposeCount);
        return ValueTask.CompletedTask;
    }
}
