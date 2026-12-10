namespace MCPClient.API.Services.Advisor;

/// <summary>One recommended destination (a sold destination's exact name) and the reason it suits the trip.</summary>
public sealed record DestinationPick(string Destination, string Reason);
