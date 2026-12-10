using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using MCPClient.API.Interfaces.Validation;
using MCPClient.API.Models;
using MCPClient.API.Models.RegisteredMcpTool;
using ModelContextProtocol.Client;
using System.Diagnostics;

namespace MCPClient.API.Services;

/// <summary>
/// The connect, discovery and registration code that used to run inside
/// <see cref="McpToolRegistry"/> on every request, moved without change (spec 0003 C1 rule 9).
/// </summary>
public sealed class McpToolSource : IMcpToolSource
{
    private static readonly ActivitySource ActivitySource = new(Constants.ACTIVITY_SOURCE_NAME);

    private readonly IConfiguration _configuration;
    private readonly McpClientFactoryService _clientFactory;
    private readonly IMcpToolValidator _validator;
    private readonly ILogger<McpToolSource> _logger;
    private readonly ILogger<ValidatedMcpTool> _validatedToolLogger;

    public McpToolSource(IConfiguration configuration, McpClientFactoryService clientFactory, IMcpToolValidator validator,
        ILogger<McpToolSource> logger, ILogger<ValidatedMcpTool> validatedToolLogger)
    {
        _configuration = configuration;
        _clientFactory = clientFactory;
        _validator = validator;
        _logger = logger;
        _validatedToolLogger = validatedToolLogger;
    }

    public async Task<IAsyncDisposable> ConnectAsync(CancellationToken cancellationToken = default)
    {
        // Runs inside the registry's McpToolRegistry.Initialize span (the current activity).
        var registryActivity = Activity.Current;
        var url = _configuration["MCPServer"];
        registryActivity?.SetTag(Constants.MCP_SERVER_URL, url);

        cancellationToken.ThrowIfCancellationRequested();
        // ----------------------------------------------------
        // CONNECT TO MCP SERVER
        // ----------------------------------------------------
        _logger.LogInformation("Connecting to MCP server {ServerName} at {Url}", Constants.SERVERNAME, url);
        registryActivity?.AddEvent(new ActivityEvent("MCP server connection started"));
        var client = await _clientFactory.CreateAsync(Constants.SERVERNAME, cancellationToken);
        _logger.LogInformation("MCP connection established. Server={ServerName}", Constants.SERVERNAME);
        registryActivity?.AddEvent(new ActivityEvent("MCP server connection established"));

        return client;
    }

    public async Task<IReadOnlyList<RegisteredMcpTool>> ListToolsAsync(
        IAsyncDisposable connection,
        Action onInvocationFailure,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onInvocationFailure);

        if (connection is not McpClient client)
        {
            throw new ArgumentException("The connection was not created by this tool source.", nameof(connection));
        }

        var registeredTools = new List<RegisteredMcpTool>();

        // ----------------------------------------------------
        // MCP TOOL DISCOVERY
        // ----------------------------------------------------
        using var discoveryActivity = ActivitySource.StartActivity(Constants.MCPTOOLDISCOVERY, ActivityKind.Internal);
        discoveryActivity?.SetTag(Constants.MCP_SERVER_NAME, Constants.SERVERNAME);
        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
        discoveryActivity?.SetTag(Constants.MCP_TOOL_DISCOVERED_COUNT, tools.Count);
        discoveryActivity?.SetTag(Constants.TRACESTATUS, Constants.SUCCESS);
        discoveryActivity?.SetStatus(ActivityStatusCode.Ok);
        _logger.LogInformation("MCP server {ServerName} exposed {Count} tools.", Constants.SERVERNAME, tools.Count);

        // ----------------------------------------------------
        // MCP TOOL REGISTRATION
        // ----------------------------------------------------

        foreach (var tool in tools)
        {
            using var registrationActivity = ActivitySource.StartActivity(Constants.MCPTOOLREGISTRATION, ActivityKind.Internal);
            registrationActivity?.SetTag(Constants.MCP_SERVER_NAME, Constants.SERVERNAME);
            registrationActivity?.SetTag(Constants.MCP_TOOL_NAME, tool.Name);
            registrationActivity?.SetTag(Constants.MCP_TOOL_VALIDATION_ENABLED, true);
            try
            {
                // --------------------------------------------
                // WRAP TOOL WITH VALIDATION
                // --------------------------------------------
                var validatedTool = new ValidatedMcpTool(tool, _validator, _validatedToolLogger, onInvocationFailure);
                // --------------------------------------------
                // REGISTER TOOL
                // --------------------------------------------
                registeredTools.Add(new RegisteredMcpTool
                {
                    ServerName = Constants.SERVERNAME,
                    Tool = validatedTool
                });
                registrationActivity?.SetTag(Constants.TRACESTATUS, Constants.SUCCESS);
                registrationActivity?.SetStatus(ActivityStatusCode.Ok);
                _logger.LogInformation("VALIDATED MCP TOOL REGISTERED: Server={ServerName}, Tool={ToolName}", Constants.SERVERNAME, validatedTool.Name);
            }
            catch (Exception ex)
            {
                registrationActivity?.SetTag(Constants.TRACESTATUS, Constants.FAILED);
                registrationActivity?.SetTag(Constants.ERRORTYPE, ex.GetType().FullName);
                registrationActivity?.SetTag(Constants.ERRORMESSAGE, ex.Message);
                registrationActivity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                throw;
            }
        }

        return registeredTools;
    }
}
