using MCPClient.API.Models.Resort;

namespace MCPClient.API.Interfaces;

/// <summary>One resort's details for the panel (spec 0006), read from the resort content tool.</summary>
public interface IResortDetailsService
{
    /// <summary>The resort's details, or null when it has no content.</summary>
    Task<ResortDetails?> GetAsync(string hotelCode, string? destinationCode, CancellationToken cancellationToken = default);

    /// <summary>The resort's photos (slow: the image tool asks a model to pick them), or empty.</summary>
    Task<IReadOnlyList<ResortImage>> GetImagesAsync(string hotelCode, string destinationCode, CancellationToken cancellationToken = default);
}
