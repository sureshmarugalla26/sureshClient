using System.Text.Json;
using MCPClient.API.Interfaces;
using MCPClient.API.Models.Resort;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;

namespace MCPClient.API.Services.Resort;

/// <summary>
/// Reads a resort's details straight from <c>GetResortContent</c> - no model call - and caches them
/// per hotel for <see cref="CacheFor"/>, since resort content changes rarely (spec 0006 §4.2).
/// </summary>
public sealed class ResortDetailsService : IResortDetailsService
{
    public const string ToolName = "GetResortContent";

    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(30);

    public const string ImagesToolName = "GetHotelImages";

    /// <summary>The image tool asks a model to pick photos (~20 s), so its answer is kept longer.</summary>
    public static readonly TimeSpan ImagesCacheFor = TimeSpan.FromHours(6);

    public const string ImagesPrompt = "Show photos of the resort: exterior, rooms, pools, beach, restaurants and spa.";

    private readonly McpToolRegistry _toolRegistry;
    private readonly IMemoryCache _cache;
    private readonly ILogger<ResortDetailsService> _logger;

    public ResortDetailsService(McpToolRegistry toolRegistry, IMemoryCache cache, ILogger<ResortDetailsService> logger)
    {
        _toolRegistry = toolRegistry;
        _cache = cache;
        _logger = logger;
    }

    public async Task<ResortDetails?> GetAsync(string hotelCode, string? destinationCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hotelCode);

        var key = $"resort-details:{hotelCode.Trim().ToUpperInvariant()}:{destinationCode?.Trim().ToUpperInvariant()}";

        if (_cache.TryGetValue(key, out ResortDetails? cached))
        {
            return cached;
        }

        var tool = (await _toolRegistry.GetToolsAsync(cancellationToken))
            .FirstOrDefault(t => string.Equals(t.ToolName, ToolName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"{ToolName} MCP tool was not found.");

        var arguments = new AIFunctionArguments { ["hotelCode"] = hotelCode.Trim() };
        if (!string.IsNullOrWhiteSpace(destinationCode))
        {
            arguments["destinationCode"] = destinationCode.Trim();
        }

        var result = await tool.Tool.InvokeAsync(arguments, cancellationToken);
        var content = ContentOf(result);

        if (content is null)
        {
            _logger.LogInformation("Resort details not found. HotelCode={HotelCode}, DestinationCode={DestinationCode}", LogSafe.Clean(hotelCode), LogSafe.Clean(destinationCode));
            return null;
        }

        var details = ResortDetailsMapper.Map(content.Value, hotelCode.Trim());
        _cache.Set(key, details, CacheFor);

        return details;
    }

    public async Task<IReadOnlyList<ResortImage>> GetImagesAsync(string hotelCode, string destinationCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hotelCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationCode);

        var key = $"resort-images:{hotelCode.Trim().ToUpperInvariant()}:{destinationCode.Trim().ToUpperInvariant()}";

        if (_cache.TryGetValue(key, out IReadOnlyList<ResortImage>? cached) && cached is not null)
        {
            return cached;
        }

        var tool = (await _toolRegistry.GetToolsAsync(cancellationToken))
            .FirstOrDefault(t => string.Equals(t.ToolName, ImagesToolName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"{ImagesToolName} MCP tool was not found.");

        var result = await tool.Tool.InvokeAsync(
            new AIFunctionArguments
            {
                ["prompt"] = ImagesPrompt,
                ["hotelCode"] = hotelCode.Trim(),
                ["destinationCode"] = destinationCode.Trim()
            },
            cancellationToken);

        var images = ImagesOf(result);

        // An empty answer is not kept: the next open asks again.
        if (images.Count > 0)
        {
            _cache.Set(key, images, ImagesCacheFor);
        }

        return images;
    }

    /// <summary>The photos in an image tool response: <c>hotelImages[] { imageurl, category }</c>, de-duplicated.</summary>
    public static IReadOnlyList<ResortImage> ImagesOf(object? result)
    {
        var json = TextOf(result);

        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("structuredContent", out var structured))
            {
                root = structured;
            }

            if (root.ValueKind != JsonValueKind.Object || !TryGet(root, "hotelImages", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return list.EnumerateArray()
                .Select(item => (Url: TryGet(item, "imageurl", out var url) ? url.GetString() : null,
                                 Category: TryGet(item, "category", out var category) ? category.GetString() : null))
                .Where(item => Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                .DistinctBy(item => item.Url, StringComparer.OrdinalIgnoreCase)
                .Select(item => new ResortImage(item.Url!, string.IsNullOrWhiteSpace(item.Category) ? null : item.Category.Trim()))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? TextOf(object? result) => result switch
    {
        null => null,
        TextContent text => text.Text,
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
        JsonElement element => TextBlock(element) ?? element.GetRawText(),
        _ => result.ToString()
    };

    /// <summary>
    /// The tool response's <c>content</c> object, from whichever shape the tool call returns: a text
    /// block holding the JSON, the JSON itself, or nothing (a resort without content).
    /// </summary>
    public static JsonElement? ContentOf(object? result)
    {
        var json = TextOf(result);

        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            foreach (var name in new[] { "structuredContent", "content", "Content" })
            {
                if (root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty(name, out var content)
                    && content.ValueKind == JsonValueKind.Object)
                {
                    return content.Clone();
                }
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A serialized text block: {"$type":"text","Text":"…"}.
    private static string? TextBlock(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in new[] { "Text", "text" })
        {
            if (element.TryGetProperty(name, out var text) && text.ValueKind == JsonValueKind.String)
            {
                return text.GetString();
            }
        }

        return null;
    }
}
