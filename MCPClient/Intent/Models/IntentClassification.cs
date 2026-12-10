namespace MCPClient.API.Intent.Models;

/// <summary>Spec 0013: the classified intent and the service topic the guest asked about (<see cref="ServiceTopic.None"/> when none).</summary>
public sealed record IntentClassification(UserIntent Intent, ServiceTopic Topic);
