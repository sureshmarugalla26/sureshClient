using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces.Validation;
using MCPClient.API.Models;
using Microsoft.Extensions.AI;
using System.Diagnostics;
using System.Text.Json;

namespace MCPClient.API.Services.Validation;

public sealed class McpToolValidator : IMcpToolValidator
{
    private readonly ILogger<McpToolValidator> _logger;

    // ================================================================
    // ARIZE / OPENTELEMETRY
    // ================================================================

    private static readonly ActivitySource ActivitySource =
        new(Constants.ACTIVITY_SOURCE_NAME);

    // ================================================================
    // CONSTRUCTOR
    // ================================================================

    public McpToolValidator(
        ILogger<McpToolValidator> logger)
    {
        _logger = logger;
    }

    // ================================================================
    // VALIDATE MCP TOOL ARGUMENTS
    // ================================================================

    public ToolValidationResult Validate(
        string toolName,
        JsonElement schema,
        AIFunctionArguments arguments)
    {
        using var validationActivity =
            ActivitySource.StartActivity(
                Constants.MCPTOOLVALIDATION,
                ActivityKind.Internal);

        try
        {
            // --------------------------------------------------------
            // VALIDATE INPUTS
            // --------------------------------------------------------

            ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
            ArgumentNullException.ThrowIfNull(arguments);

            validationActivity?.SetTag(
                Constants.MCP_TOOL_NAME,
                toolName);

            validationActivity?.SetTag(
                Constants.MCP_TOOL_VALIDATION_ENABLED,
                true);

            _logger.LogInformation(
                "Validating MCP tool arguments. Tool={ToolName}",
                toolName);

            // --------------------------------------------------------
            // VALIDATE JSON SCHEMA
            // --------------------------------------------------------

            if (schema.ValueKind != JsonValueKind.Object)
            {
                _logger.LogInformation(
                    "Tool schema is not an object. Skipping required-parameter validation. Tool={ToolName}",
                    toolName);

                validationActivity?.SetTag(
                    Constants.MCP_TOOL_VALIDATION_STATUS,
                    Constants.SUCCESS);

                validationActivity?.SetTag(
                    Constants.MCP_TOOL_VALIDATION_SKIPPED,
                    true);

                validationActivity?.SetStatus(
                    ActivityStatusCode.Ok);

                return ToolValidationResult.Success();
            }

            // --------------------------------------------------------
            // GET REQUIRED PARAMETERS
            // --------------------------------------------------------

            if (!schema.TryGetProperty(
                    "required",
                    out var requiredElement))
            {
                _logger.LogInformation(
                    "Tool has no required parameters. Tool={ToolName}",
                    toolName);

                validationActivity?.SetTag(
                    Constants.MCP_TOOL_REQUIRED_COUNT,
                    0);

                validationActivity?.SetTag(
                    Constants.MCP_TOOL_VALIDATION_STATUS,
                    Constants.SUCCESS);

                validationActivity?.SetStatus(
                    ActivityStatusCode.Ok);

                return ToolValidationResult.Success();
            }

            if (requiredElement.ValueKind != JsonValueKind.Array)
            {
                validationActivity?.SetTag(
                    Constants.MCP_TOOL_VALIDATION_SKIPPED,
                    true);

                validationActivity?.SetTag(
                    Constants.MCP_TOOL_VALIDATION_STATUS,
                    Constants.SUCCESS);

                validationActivity?.SetStatus(
                    ActivityStatusCode.Ok);

                return ToolValidationResult.Success();
            }

            var requiredProperties =
                requiredElement.EnumerateArray().ToList();

            validationActivity?.SetTag(
                Constants.MCP_TOOL_REQUIRED_COUNT,
                requiredProperties.Count);

            // --------------------------------------------------------
            // VALIDATE REQUIRED PARAMETERS
            // --------------------------------------------------------

            foreach (var requiredProperty in requiredProperties)
            {
                if (requiredProperty.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var parameterName =
                    requiredProperty.GetString();

                if (string.IsNullOrWhiteSpace(parameterName))
                {
                    continue;
                }

                // ----------------------------------------------------
                // CHECK WHETHER ARGUMENT EXISTS
                // ----------------------------------------------------

                if (!arguments.TryGetValue(
                        parameterName,
                        out var value))
                {
                    return CreateValidationFailure(
                        validationActivity,
                        toolName,
                        parameterName,
                        "missing",
                        $"Please provide the required parameter '{parameterName}'.");
                }

                // ----------------------------------------------------
                // CHECK NULL VALUE
                // ----------------------------------------------------

                if (value is null)
                {
                    return CreateValidationFailure(
                        validationActivity,
                        toolName,
                        parameterName,
                        "null",
                        $"Please provide the required parameter '{parameterName}'.");
                }

                // ----------------------------------------------------
                // CHECK EMPTY STRING
                // ----------------------------------------------------

                if (value is string stringValue &&
                    string.IsNullOrWhiteSpace(stringValue))
                {
                    return CreateValidationFailure(
                        validationActivity,
                        toolName,
                        parameterName,
                        "empty",
                        $"Please provide the required parameter '{parameterName}'.");
                }
            }

            // --------------------------------------------------------
            // VALIDATION SUCCESS
            // --------------------------------------------------------

            _logger.LogInformation(
                "MCP tool argument validation passed. Tool={ToolName}",
                toolName);

            validationActivity?.SetTag(
                Constants.MCP_TOOL_VALIDATION_STATUS,
                Constants.SUCCESS);

            validationActivity?.SetStatus(
                ActivityStatusCode.Ok);

            return ToolValidationResult.Success();
        }
        catch (Exception ex)
        {
            // --------------------------------------------------------
            // VALIDATION EXCEPTION
            // --------------------------------------------------------

            validationActivity?.SetTag(
                Constants.MCP_TOOL_VALIDATION_STATUS,
                Constants.FAILED);

            validationActivity?.SetTag(
                Constants.ERRORTYPE,
                ex.GetType().FullName);

            validationActivity?.SetTag(
                Constants.ERRORMESSAGE,
                ex.Message);

            validationActivity?.SetStatus(
                ActivityStatusCode.Error,
                ex.Message);

            _logger.LogError(
                ex,
                "Unexpected error during MCP tool validation. Tool={ToolName}",
                toolName);

            throw;
        }
    }

    // ================================================================
    // CREATE VALIDATION FAILURE
    // ================================================================

    private ToolValidationResult CreateValidationFailure(
        Activity? validationActivity,
        string toolName,
        string parameterName,
        string failureReason,
        string errorMessage)
    {
        _logger.LogWarning(
            "MCP tool argument validation failed. Tool={ToolName}, Parameter={ParameterName}, Reason={Reason}",
            toolName,
            parameterName,
            failureReason);

        validationActivity?.SetTag(
            Constants.MCP_TOOL_VALIDATION_STATUS,
            Constants.FAILED);

        validationActivity?.SetTag(
            Constants.MCP_TOOL_VALIDATION_FAILURE_REASON,
            failureReason);

        validationActivity?.SetTag(
            Constants.MCP_TOOL_VALIDATION_FAILED_PARAMETER,
            parameterName);

        validationActivity?.SetStatus(
            ActivityStatusCode.Error,
            errorMessage);

        return ToolValidationResult.Failure(errorMessage);
    }
}