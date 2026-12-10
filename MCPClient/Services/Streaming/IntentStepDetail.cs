namespace MCPClient.API.Services.Streaming;

/// <summary>The <c>understand</c> step's completion detail: the effective intent's public name.</summary>
public sealed record IntentStepDetail(string Intent) : ChatStepDetail;
