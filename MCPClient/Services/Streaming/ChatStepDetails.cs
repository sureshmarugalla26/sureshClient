using System.Text;
using System.Text.Json;
using MCPClient.API.Intent.Models;
using MCPClient.API.StateManagement.Models;
using Microsoft.Extensions.AI;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Builds the allow-listed, length-capped details of <c>step</c> events from state and tool results.
/// Pure and total: these run on every <c>prompt</c> request too (through the null sink), so they
/// never throw. Null state, a null result and malformed JSON all give details with null fields.
/// Detail values come from what the guest typed: never log them.
/// </summary>
public static class ChatStepDetails
{
    public const int MaxStringLength = 80;
    public const int MaxListItems = 5;

    private const char Ellipsis = '…';

    private static readonly IReadOnlyList<string> NoMissing = Array.Empty<string>();

    private static readonly TripStepDetail EmptyTrip = new(
        null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
        NoMissing, false);

    public static IntentStepDetail Intent(UserIntent intent)
    {
        var name = intent switch
        {
            UserIntent.Package => "package",
            UserIntent.Resort => "resort",
            UserIntent.RestaurantMenu => "menu",
            UserIntent.PowerReview => "reviews",
            UserIntent.ServiceRequest => "service",
            // Spec 0013: a topic redirect reports the value AI-UI already renders as "service request".
            UserIntent.ServiceRedirect => "service",
            UserIntent.Greeting => "greeting",
            UserIntent.OutOfScope => "general",
            _ => "general"
        };

        return new IntentStepDetail(name);
    }

    public static TripStepDetail Trip(
        UserIntent intent,
        PackageConversationState? packageState,
        ResortConversationState? resortState)
    {
        switch (intent)
        {
            case UserIntent.Package when packageState is not null:
                return FromPackage(packageState, MapMissing(packageState.MissingArguments), packageState.FilledArguments < 3);

            case UserIntent.PowerReview when packageState is not null:
                return FromPackage(packageState, NoMissing, false);

            case UserIntent.Resort:
                return EmptyTrip with { HotelName = Cap(resortState?.HotelName) };

            default:
                return EmptyTrip;
        }
    }

    public static SearchStepDetail Search(int count, int shown) => new(count, shown);

    public static LookupStepDetail LookupStarted(string? toolName) =>
        new(ToolLabels.ToPublicLabel(toolName), null, null, null);

    public static LookupStepDetail LookupCompleted(string? toolName, FunctionResultContent result)
    {
        var started = LookupStarted(toolName);

        if (started.Target is not ("resort" or "menu" or "images"))
        {
            return started;
        }

        try
        {
            using var document = ReadResult(result?.Result);

            if (document is null || document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return started;
            }

            var root = document.RootElement;

            return started.Target switch
            {
                "resort" => started with { Name = ReadResortName(root) },
                "menu" => ReadMenu(started, root),
                _ => started with { Count = ReadArrayLength(root, "hotelImages") }
            };
        }
        catch (JsonException)
        {
            // Malformed or unexpected result: the step still completes, with its fields null.
            return started;
        }
    }

    /// <summary>
    /// Control characters become spaces, then the value is trimmed; empty becomes null; longer than
    /// <see cref="MaxStringLength"/> UTF-16 units keeps 79 units (78 if unit 79 starts a surrogate
    /// pair) plus an ellipsis.
    /// </summary>
    public static string? Cap(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var builder = new StringBuilder(value.Length);

        foreach (var c in value)
        {
            builder.Append(char.IsControl(c) ? ' ' : c);
        }

        var text = builder.ToString().Trim();

        if (text.Length == 0)
        {
            return null;
        }

        if (text.Length <= MaxStringLength)
        {
            return text;
        }

        var keep = MaxStringLength - 1;

        if (char.IsHighSurrogate(text[keep - 1]))
        {
            keep--;
        }

        return string.Concat(text.AsSpan(0, keep), Ellipsis.ToString());
    }

    private static TripStepDetail FromPackage(PackageConversationState state, IReadOnlyList<string> missing, bool needsMoreDetails) =>
        new(
            Cap(state.Destination),
            Cap(state.DestinationCode),
            Cap(state.Origin),
            Cap(state.OriginCode),
            Cap(state.Month),
            Cap(state.DepartureDate),
            Cap(state.ReturnDate),
            Cap(state.Nights),
            Cap(state.MinPrice),
            Cap(state.MaxPrice),
            Cap(state.MinHotelRating),
            Cap(state.MaxHotelRating),
            Cap(state.HotelName),
            Cap(state.HotelThemes),
            Cap(state.Amenities),
            Cap(state.Activities),
            missing,
            needsMoreDetails);

    /// <summary>The closed <c>missing</c> vocabulary; unknown values are dropped, order kept.</summary>
    private static IReadOnlyList<string> MapMissing(IEnumerable<string>? missingArguments)
    {
        if (missingArguments is null)
        {
            return NoMissing;
        }

        var missing = new List<string>();

        foreach (var argument in missingArguments)
        {
            var mapped = argument?.ToUpperInvariant() switch
            {
                "DESTINATION" => "destination",
                "TRAVELDATE" => "travelDate",
                "NIGHTS" => "nights",
                _ => null
            };

            if (mapped is not null && !missing.Contains(mapped))
            {
                missing.Add(mapped);
            }
        }

        return missing;
    }

    /// <summary>
    /// The result as a JSON document: <see cref="TextContent"/> text, a string, or a
    /// <see cref="JsonElement"/> of kind String or Object. Anything else gives null.
    /// </summary>
    private static JsonDocument? ReadResult(object? result)
    {
        var text = result switch
        {
            TextContent content => content.Text,
            string value => value,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            JsonElement { ValueKind: JsonValueKind.Object } element => element.GetRawText(),
            _ => null
        };

        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    private static string? ReadResortName(JsonElement root)
    {
        if (!TryGetObject(root, "content", out var content) || !TryGetObject(content, "basicInfo", out var basicInfo))
        {
            return null;
        }

        return Cap(GetString(basicInfo, "resortName")) ?? Cap(GetString(basicInfo, "hotelName"));
    }

    private static LookupStepDetail ReadMenu(LookupStepDetail started, JsonElement root)
    {
        if (!TryGetProperty(root, "data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return started;
        }

        var names = new List<string>();

        foreach (var restaurant in data.EnumerateArray())
        {
            if (restaurant.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = Cap(GetString(restaurant, "restaurantName"));

            if (name is not null && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(name);
            }
        }

        return started with { Count = names.Count, Names = names.Take(MaxListItems).ToList() };
    }

    private static int? ReadArrayLength(JsonElement root, string name) =>
        TryGetProperty(root, name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : null;

    private static bool TryGetObject(JsonElement element, string name, out JsonElement value) =>
        TryGetProperty(element, name, out value) && value.ValueKind == JsonValueKind.Object;

    private static string? GetString(JsonElement element, string name) =>
        TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Property lookup ignoring case, as the orchestrator's result extractors do.</summary>
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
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
}
