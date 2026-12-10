namespace MCPClient.API.Services.Advisor;

/// <summary>One shown package as the advisor sees it: facts only. The price is whole dollars, as the summary writes it.</summary>
public sealed record AdvisorPackageFact(
    string? Hotel,
    string? PricePerPerson,
    string? Nights,
    string? Departure,
    string? Stars,
    string? Themes,
    IReadOnlyList<string> Amenities);
