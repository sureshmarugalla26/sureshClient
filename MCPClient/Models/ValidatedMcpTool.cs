using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces.Validation;
using Microsoft.Extensions.AI;
using System.Diagnostics;
using System.Text.Json;

namespace MCPClient.API.Models;

public sealed class ValidatedMcpTool : AIFunction
{
	private readonly AIFunction _innerTool;
	private readonly IMcpToolValidator _validator;
	private readonly ILogger<ValidatedMcpTool> _logger;
	private readonly Action? _onInvocationFailure;

	private readonly JsonElement _originalSchema;
	private readonly JsonElement _relaxedSchema;

	private static readonly ActivitySource ActivitySource = new(Constants.ACTIVITY_SOURCE_NAME);

	public ValidatedMcpTool(
		AIFunction innerTool,
		IMcpToolValidator validator,
		ILogger<ValidatedMcpTool> logger,
		Action? onInvocationFailure = null)
	{
		_innerTool = innerTool;
		_validator = validator;
		_logger = logger;
		_onInvocationFailure = onInvocationFailure;

		_originalSchema = innerTool.JsonSchema;
		_relaxedSchema = CreateRelaxedSchema(innerTool.JsonSchema);
	}

	public override string Name => _innerTool.Name;

	public override string Description => _innerTool.Description;

	public override JsonElement JsonSchema => _relaxedSchema;

	public override JsonElement? ReturnJsonSchema => _innerTool.ReturnJsonSchema;

	public override JsonSerializerOptions JsonSerializerOptions =>
		_innerTool.JsonSerializerOptions;

	protected override async ValueTask<object?> InvokeCoreAsync(
		AIFunctionArguments arguments,
		CancellationToken cancellationToken)
	{
		using var activity = ActivitySource.StartActivity(
			Constants.MCPTOOLEXECUTION,
			ActivityKind.Client);

		activity?.SetTag(Constants.MCP_TOOL_NAME, Name);
		activity?.SetTag(Constants.SPANKIND, Constants.TOOL);

		// --------------------------------------------------------
		// STEP 1: CAPTURE MCP TOOL REQUEST
		// --------------------------------------------------------

		var requestJson = JsonSerializer.Serialize(
			arguments,
			JsonSerializerOptions);

		activity?.SetTag(Constants.INPUTVALUE, requestJson);
		activity?.SetTag(Constants.INPUTMIMETYPE, Constants.APPLICATIONJSON);
		activity?.SetTag(Constants.INPUTLENGTH, requestJson.Length);

		_logger.LogInformation(
			"VALIDATED MCP TOOL INVOCATION. Tool={ToolName}",
			Name);

		try
		{
			// ----------------------------------------------------
			// STEP 2: VALIDATE TOOL ARGUMENTS
			// ----------------------------------------------------

			var validationResult = _validator.Validate(
				Name,
				_originalSchema,
				arguments);

			if (!validationResult.IsValid)
			{
				_logger.LogWarning(
					"MCP TOOL VALIDATION FAILED. Tool={ToolName}, Error={Error}",
					Name,
					validationResult.ErrorMessage);

				activity?.SetTag(
					Constants.MCP_TOOL_EXECUTION_STATUS,
					"validation_failed");

				activity?.SetTag(
					Constants.TRACESTATUS,
					Constants.FAILED);

				activity?.SetTag(
					Constants.OUTPUTVALUE,
					validationResult.ErrorMessage);

				activity?.SetTag(
					Constants.OUTPUTMIMETYPE,
					"text/plain");

				activity?.SetTag(
					Constants.OUTPUTLENGTH,
					validationResult.ErrorMessage?.Length ?? 0);

				activity?.SetStatus(
					ActivityStatusCode.Error,
					validationResult.ErrorMessage);

				return validationResult.ErrorMessage;
			}

			_logger.LogInformation(
				"MCP TOOL VALIDATION PASSED. Tool={ToolName}",
				Name);

			activity?.SetTag(
				Constants.MCP_TOOL_EXECUTION_STATUS,
				"executing");

			// ----------------------------------------------------
			// STEP 3: EXECUTE ACTUAL MCP TOOL
			// ----------------------------------------------------

			object? result;

			try
			{
				result = await _innerTool.InvokeAsync(
					arguments,
					cancellationToken);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				_onInvocationFailure?.Invoke();
				throw;
			}

			// ----------------------------------------------------
			// STEP 4: CAPTURE ACTUAL MCP TOOL RESPONSE
			// ----------------------------------------------------

			var responseJson = JsonSerializer.Serialize(
				result,
				JsonSerializerOptions);

			activity?.SetTag(
				Constants.OUTPUTVALUE,
				responseJson);

			activity?.SetTag(
				Constants.OUTPUTMIMETYPE,
				Constants.APPLICATIONJSON);

			activity?.SetTag(
				Constants.OUTPUTLENGTH,
				responseJson.Length);

			_logger.LogInformation(
				"MCP TOOL EXECUTION COMPLETED. Tool={ToolName}",
				Name);

			activity?.SetTag(
				Constants.MCP_TOOL_EXECUTION_STATUS,
				"success");

			activity?.SetTag(
				Constants.TRACESTATUS,
				Constants.SUCCESS);

			activity?.SetStatus(ActivityStatusCode.Ok);

			return result;
		}
		catch (Exception ex)
		{
			// ----------------------------------------------------
			// STEP 5: CAPTURE EXECUTION ERROR
			// ----------------------------------------------------

			activity?.SetTag(
				Constants.MCP_TOOL_EXECUTION_STATUS,
				"failed");

			activity?.SetTag(
				Constants.TRACESTATUS,
				Constants.FAILED);

			activity?.SetTag(
				Constants.ERRORTYPE,
				ex.GetType().FullName);

			activity?.SetTag(
				Constants.ERRORMESSAGE,
				ex.Message);

			activity?.SetStatus(
				ActivityStatusCode.Error,
				ex.Message);

			activity?.AddEvent(
				new ActivityEvent(
					"exception",
					tags: new ActivityTagsCollection
					{
						{ "exception.type", ex.GetType().FullName },
						{ "exception.message", ex.Message },
						{ "exception.stacktrace", ex.StackTrace }
					}));

			_logger.LogError(
				ex,
				"MCP TOOL EXECUTION FAILED. Tool={ToolName}",
				Name);

			throw;
		}
	}

	private static JsonElement CreateRelaxedSchema(JsonElement originalSchema)
	{
		using var document = JsonDocument.Parse(originalSchema.GetRawText());

		var root = document.RootElement;

		if (root.ValueKind != JsonValueKind.Object)
		{
			return root.Clone();
		}

		var schemaDictionary = new Dictionary<string, JsonElement>();

		foreach (var property in root.EnumerateObject())
		{
			if (property.NameEquals("required"))
			{
				continue;
			}

			schemaDictionary[property.Name] = property.Value.Clone();
		}

		return JsonSerializer.SerializeToElement(schemaDictionary);
	}
}