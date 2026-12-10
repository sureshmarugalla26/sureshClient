using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.Configurations;
using Azure.AI.OpenAI;
using Azure.Identity;
using MCPClient;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.OpenAI;
using MCPClient.API.Intent.Root;
using MCPClient.API.Intent.Services;
using MCPClient.API.Interfaces;
using MCPClient.API.Interfaces.Validation;
using MCPClient.API.Services;
using MCPClient.API.Services.Advisor;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Origin;
using MCPClient.API.Services.Validation;
using MCPClient.API.StateManagement.Evaluators;
using MCPClient.API.StateManagement.Extractors;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Services;
using MCPClient.HealthCheck;
using MCPClient.Interface;
using MCPClient.Services;
using MCPClient.Services.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;


var builder = WebApplication.CreateBuilder(args);

//builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

//builder.Configuration.AddAzureKeyVault(new Uri($"https://{builder.Configuration["KeyVaultName"]}.vault.azure.net/"), new DefaultAzureCredential());
// Configuration
builder.Services.AddOptions<MCPServerSettings>().Bind(builder.Configuration.GetSection(MCPServerSettings.SectionName)).ValidateOnStart();
builder.Services.AddOptions<ArizeSettings>().Bind(builder.Configuration.GetSection(ArizeSettings.SectionName)).ValidateOnStart();
builder.Services.AddOptions<ToxicityAnalysisSettings>().Bind(builder.Configuration.GetSection(ToxicityAnalysisSettings.ConfigName));
builder.Services.AddOptions<ContentSafetySettings>().Bind(builder.Configuration.GetSection(ContentSafetySettings.ConfigName));
builder.Services.AddHttpClient<IToxicityAnalysisService, ToxicityAnalysisService>();
builder.Services.AddScoped<IContentSafetyService, ContentSafetyService>();
builder.Services.AddOptions<PackageSearchSettings>()
	.Bind(builder.Configuration.GetSection(PackageSearchSettings.SectionName));
builder.Services.AddOptions<ChatLatencySettings>()
	.Bind(builder.Configuration.GetSection(ChatLatencySettings.SectionName))
	.Validate(settings => settings.ToolCatalogRefreshInterval >= TimeSpan.Zero, "ChatLatency:ToolCatalogRefreshInterval must not be negative.")
	.ValidateOnStart();
// Spec 0007: who is travelling, and the advisor reply. Defaults are in code.
builder.Services.AddOptions<TripPartySettings>()
	.Bind(builder.Configuration.GetSection(TripPartySettings.SectionName))
	.Validate(settings => settings.Timeout > TimeSpan.Zero, "TripParty:Timeout must be positive.")
	.ValidateOnStart();
builder.Services.AddOptions<PackageAdvisorSettings>()
	.Bind(builder.Configuration.GetSection(PackageAdvisorSettings.SectionName))
	.Validate(settings => settings.Timeout > TimeSpan.Zero, "PackageAdvisor:Timeout must be positive.")
	.ValidateOnStart();
// Spec 0009: the destination advisor. Defaults are in code.
builder.Services.AddOptions<DestinationAdvisorSettings>()
	.Bind(builder.Configuration.GetSection(DestinationAdvisorSettings.SectionName))
	.Validate(settings => settings.Timeout > TimeSpan.Zero, "DestinationAdvisor:Timeout must be positive.")
	.ValidateOnStart();
// Spec 0013: the links in the fixed topic replies, and the PII check (disabled unless enabled per environment).
builder.Services.AddOptions<ServiceRedirectSettings>()
	.Bind(builder.Configuration.GetSection(ServiceRedirectSettings.SectionName))
	.ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<ServiceRedirectSettings>, ServiceRedirectSettingsValidator>();
builder.Services.AddPiiDetection(builder.Configuration);
// Spec 0014: the departure airports a guest can change to from the chat (the list is in appsettings.json).
builder.Services.AddOptions<OriginSettings>()
	.Bind(builder.Configuration.GetSection(OriginSettings.SectionName))
	.ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<OriginSettings>, OriginSettingsValidator>();
builder.Services.AddSingleton<OriginCatalog>();
// -------------------- OpenTelemetry / Arize --------------------
var arizeSettings = builder.Configuration.GetSection(ArizeSettings.SectionName).Get<ArizeSettings>() ?? throw new InvalidOperationException("ArizeSettings configuration is missing.");
// CORS
builder.Services.AddCors(options =>
{
	options.AddPolicy("corsapp", policy =>
	{
		policy.AllowAnyOrigin()
			  .AllowAnyMethod()
			  .AllowAnyHeader();
	});
});
builder.Services.AddOpenTelemetry().WithTracing(tracer =>
{
	tracer.AddSource(Constants.ACTIVITY_SOURCE_NAME).SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(arizeSettings.ServiceName)
				.AddAttributes(new Dictionary<string, object>
					{
							{
								"openinference.project.name",arizeSettings.MainShellyModelId
							},
							{
								"model_id",arizeSettings.MainShellyModelId
							},
							{
								"deployment.environment",arizeSettings.Environment
							}
					}))
		.AddAspNetCoreInstrumentation(options =>
		{
			options.Filter = context =>
			{
				var path = context.Request.Path;
				return !path.StartsWithSegments("/health") && !path.StartsWithSegments("/swagger");
			};
		})
		.AddOtlpExporter(options =>
		{
			options.Endpoint = new Uri(arizeSettings.Endpoint);
			options.Protocol = OtlpExportProtocol.HttpProtobuf;
			options.Headers = $"arize-space-id={arizeSettings.SpaceId}," + $"arize-api-key={arizeSettings.ApiKey}";
		});
});
// Controllers and Swagger
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// MCP services
builder.Services.AddSingleton<McpClientFactoryService>();
builder.Services.AddScoped<AgentOrchestrator>();
// Spec 0003 C1: one tool catalog shared across requests.
builder.Services.AddSingleton<IMcpToolSource, McpToolSource>();
builder.Services.AddSingleton<McpToolRegistry>();
// Spec 0006: resort details for the detail panel, straight from the resort content tool.
builder.Services.AddSingleton<IResortDetailsService, MCPClient.API.Services.Resort.ResortDetailsService>();
builder.Services.AddSingleton<IResortQuestionService, MCPClient.API.Services.Resort.ResortQuestionService>();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddScoped<ITurnTimings, TurnTimings>();
builder.Services.AddSingleton<IMcpToolValidator, McpToolValidator>();

builder.Services.AddSingleton<IConversationStateMemory,
	ConversationStateMemory>();


builder.Services.AddScoped<IConversationStateEvaluator,
	ConversationStateEvaluator>();

builder.Services.AddScoped<IConversationStateManager,
	ConversationStateManager>();
builder.Services.AddScoped<
	IPackageConversationStateManager,
	PackageConversationStateManager>();

builder.Services.AddScoped<IPackageParamExtractService,
	PackageParamExtractService>();
builder.Services.AddSingleton<IArizeTracingService, ArizeTracingService>();

// Spec 0007: the AI reader of who is travelling, and the advisor reply on package results.
builder.Services.AddScoped<ITripPartyReader, TripPartyReaderOpenAI>();
builder.Services.AddScoped<IPackageAdvisor, PackageAdvisorOpenAI>();
// Spec 0009: recommends destinations when the guest has not named one.
builder.Services.AddScoped<IDestinationAdvisor, DestinationAdvisorOpenAI>();
// Spec 0013 section 4.6: the safety gate's focused topic classifier, and the per-request topic it hands to routing.
builder.Services.AddScoped<IServiceTopicClassifier, ServiceTopicClassifierOpenAI>();
builder.Services.AddScoped<ServiceTopicContext>();

builder.Services.AddScoped<
	IPackageParamExtractOpenAI,
	PackageParamExtractOpenAI>();

// Azure OpenAI Chat Client
builder.Services.AddSingleton<IChatClient>(sp =>
{
	var endpoint = builder.Configuration[
		"OpenAISettings:OpenAIEndpoint"]
		?? throw new InvalidOperationException(
			"OpenAISettings:OpenAIEndpoint is missing.");

	var apiKey = builder.Configuration[
		"OpenAISettings:OpenAIKey"]
		?? throw new InvalidOperationException(
			"OpenAISettings:OpenAIKey is missing.");

	var deployment = builder.Configuration[
		"OpenAISettings:DeploymentModelName"]
		?? throw new InvalidOperationException(
			"OpenAISettings:DeploymentModelName is missing.");

	var azureClient = new AzureOpenAIClient(
		new Uri(endpoint),
		new System.ClientModel.ApiKeyCredential(apiKey));

	var chatClient = azureClient
		.GetChatClient(deployment)
		.AsIChatClient();

	// Arize: one LLM span (model, tokens, cost) per model call.
	// Use(...) after UseFunctionInvocation sits closer to Azure, so each
	// tool-calling round-trip gets its own span.
	var arize = sp.GetRequiredService<IOptions<ArizeSettings>>().Value;
	var costCalculator = new LlmCostCalculator(arize.ModelPricing);

	return new ChatClientBuilder(chatClient)
		.UseFunctionInvocation(
			configure: functionInvocation =>
			{
				functionInvocation.MaximumIterationsPerRequest = 5;
			})
		.Use(inner => new ArizeChatClient(
			inner,
			sp.GetRequiredService<IArizeTracingService>(),
			costCalculator,
			arize.CaptureLlmMessages,
			sp.GetRequiredService<ILogger<ArizeChatClient>>()))
		.Build();
});

// Intent services
builder.Services.AddScoped<IIntentOpenAIService, IntentOpenAIService>();
builder.Services.AddScoped<IIntentService, IntentService>();

// Resort Menu
builder.Services.AddScoped<IResortConversationStateManager,
	ResortConversationStateManager>();

builder.Services.AddScoped<IResortParamExtractService,
	ResortParamExtractService>();

builder.Services.AddScoped<IResortParamExtractOpenAI,
	ResortParamExtractOpenAI>();

// Restaurant Menu
builder.Services.AddScoped<IRestaurantMenuConversationStateManager,
	RestaurantMenuConversationStateManager>();

builder.Services.AddScoped<IRestaurantMenuParamExtractService,
	RestaurantMenuParamExtractService>();

builder.Services.AddScoped<IRestaurantMenuParamExtractOpenAI,
	RestaurantMenuParamExtractOpenAI>();

// Health Checks
builder.Services
	.AddHealthChecks()
	.AddCheck<McpHealthCheck>("mcp", tags: new[] { "mcp" });

// Logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// Cache
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ConversationStateMemory>();
builder.Services.AddSingleton<IConversationMemory, ConversationMemory>();

// Server API HTTP Client
builder.Services.AddHttpClient("ServerApi", (serviceProvider, client) =>
{
	var settings = serviceProvider
		.GetRequiredService<IOptions<MCPServerSettings>>()
		.Value;

	client.BaseAddress = new Uri(settings.BaseUrl);
});

var app = builder.Build();

app.UseCors("corsapp");

// Swagger for Development, Alpha, and Beta
if (app.Environment.IsDevelopment() ||
    app.Environment.IsEnvironment("Alpha") ||
    app.Environment.IsEnvironment("Beta") )
{
	app.UseSwagger();
	app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.MapGet("/", () => Results.Ok(new
{
	status = "Running",
	application = "MCPClient API",
	environment = app.Environment.EnvironmentName
}));

app.MapHealthChecks("shellyagent/health");
app.MapControllers();

app.Run();