using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MCPClient.API.Models.Resort;

namespace MCPClient.API.Services.Resort;

/// <summary>
/// Turns <c>GetResortContent</c>'s content into <see cref="ResortDetails"/> (spec 0006 §4.2). The
/// stored content packs entries into one string per section - rooms as "roomType:…,description:…",
/// activities as "activityname:…,description-…", dining as "restaurantName:…, description-…,
/// Cuisine: …" - and keeps HTML in policies; this unpacks and cleans them. Pure.
/// </summary>
public static class ResortDetailsMapper
{
    private const int MaxNearby = 8;
    private const int MaxAmenities = 40;
    private const int MaxReviews = 6;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(200);
    private static readonly Regex Tag = new("<[^>]+>", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Space = new(@"\s+", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex CheckIn = new(@"Check\s*In:\s*-?\s*(?<value>[^,]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, Timeout);
    private static readonly Regex CheckOut = new(@"Check\s*Out:\s*-?\s*(?<value>[^,]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, Timeout);

    /// <param name="content">The tool response's <c>content</c> object.</param>
    public static ResortDetails Map(JsonElement content, string hotelCode)
    {
        var details = MapFacts(content, hotelCode);

        return details with { SuggestedQuestions = ResortQuestions.Suggest(details) };
    }

    private static ResortDetails MapFacts(JsonElement content, string hotelCode)
    {
        var basic = Child(content, "basicInfo");
        var details = Child(content, "details");
        var dining = Child(content, "dining");
        var activities = Child(content, "activities");

        return new ResortDetails
        {
            HotelCode = Text(basic, "hotelCode") ?? hotelCode,
            DestinationCode = Text(basic, "destinationCode"),
            Name = Text(basic, "resortName") ?? Text(basic, "hotelName"),
            Address = Clean(Text(basic, "address")),
            Rating = Text(basic, "hotelRating"),
            Overview = new ResortOverview
            {
                About = Clean(Text(content, "aboutHotel")),
                Themes = SplitList(Text(content, "themes")),
                CheckIn = Match(CheckIn, Clean(Text(details, "hotel policies"))),
                CheckOut = Match(CheckOut, Clean(Text(details, "hotel policies"))),
                Nearby = SplitList(Clean(Text(details, "hotel transportation"))).Take(MaxNearby).ToList()
            },
            Rooms = Entries(Text(Child(content, "rooms"), "HotelRoomTypes"), "roomType:"),
            Dining = new ResortDining
            {
                Summary = SplitList(Text(dining, "diningcount"))
                    .Select(item => item.Replace(":", ": ", StringComparison.Ordinal).Replace(":  ", ": ", StringComparison.Ordinal))
                    .ToList(),
                Venues = Venues(Text(dining, "OnsiteDining"))
            },
            Amenities = Amenities(Child(Child(content, "amenities"), "amenities")),
            Activities = Entries(Text(activities, "onsiteRecreation"), "activityname:")
                .Concat(Entries(Text(activities, "offsiteRecreation"), "activityname:"))
                .ToList(),
            PetPolicy = PetPolicy(Child(content, "petPolicy")),
            Reviews = Reviews(Child(content, "reviews"))
        };
    }

    /// <summary>"roomType:A,description:x roomType:B,description:y" → [(A, x), (B, y)].</summary>
    public static IReadOnlyList<ResortEntry> Entries(string? packed, string marker)
    {
        if (string.IsNullOrWhiteSpace(packed))
        {
            return [];
        }

        return Chunks(packed, marker)
            .Select(chunk =>
            {
                var (name, description) = SplitDescription(chunk);
                return name.Length == 0 ? null : new ResortEntry(name, description);
            })
            .Where(entry => entry is not null)
            .Select(entry => entry!)
            .ToList();
    }

    /// <summary>Strips HTML tags and entities and collapses whitespace; null when nothing is left.</summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var plain = WebUtility.HtmlDecode(Tag.Replace(text, " "));
        plain = Space.Replace(plain, " ").Trim().Trim(',').Trim();

        return plain.Length == 0 ? null : plain;
    }

    private static IReadOnlyList<ResortDiningVenue> Venues(string? packed)
    {
        if (string.IsNullOrWhiteSpace(packed))
        {
            return [];
        }

        return Chunks(packed, "restaurantName:")
            .Select(chunk =>
            {
                string? cuisine = null;
                var at = chunk.IndexOf("Cuisine:", StringComparison.OrdinalIgnoreCase);
                if (at >= 0)
                {
                    cuisine = Clean(chunk[(at + "Cuisine:".Length)..]);
                    chunk = chunk[..at];
                }

                var (name, description) = SplitDescription(chunk);
                return name.Length == 0 ? null : new ResortDiningVenue(name, description, cuisine);
            })
            .Where(venue => venue is not null)
            .Select(venue => venue!)
            .ToList();
    }

    // The text after each marker, marker excluded.
    private static IEnumerable<string> Chunks(string packed, string marker)
    {
        var starts = new List<int>();
        var index = packed.IndexOf(marker, StringComparison.OrdinalIgnoreCase);

        while (index >= 0)
        {
            starts.Add(index);
            index = packed.IndexOf(marker, index + marker.Length, StringComparison.OrdinalIgnoreCase);
        }

        for (var i = 0; i < starts.Count; i++)
        {
            var from = starts[i] + marker.Length;
            var to = i + 1 < starts.Count ? starts[i + 1] : packed.Length;
            yield return packed[from..to];
        }
    }

    // "Junior Suite,description:2 Double Beds…" or "Children's pool,description-There is…".
    private static (string Name, string? Description) SplitDescription(string chunk)
    {
        var at = chunk.IndexOf("description", StringComparison.OrdinalIgnoreCase);

        if (at < 0)
        {
            return (CleanName(chunk), null);
        }

        var description = chunk[(at + "description".Length)..].TrimStart(':', '-', ' ');

        return (CleanName(chunk[..at]), Clean(description));
    }

    private static string CleanName(string name) =>
        (Clean(name) ?? string.Empty).TrimEnd('*', ',', ' ').Trim();

    private static IReadOnlyList<string> Amenities(JsonElement amenities)
    {
        if (amenities.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return amenities.EnumerateObject()
            .SelectMany(property => SplitList(property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null))
            .Select(item => item.Trim())
            .Where(item => item.Length is > 2 and <= 60)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxAmenities)
            .ToList();
    }

    private static string? PetPolicy(JsonElement policies)
    {
        if (policies.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var text = string.Join(" ", policies.EnumerateArray()
            .Select(policy => Clean(Text(policy, "polocy") ?? Text(policy, "policy")))
            .Where(policy => policy is not null));

        return text.Length == 0 ? null : text;
    }

    private static ResortReviews? Reviews(JsonElement reviews)
    {
        if (reviews.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var categories = Array(reviews, "service properties")
            .Select(item => (Name: Text(item, "service property name"), Rating: Number(item, "service property rating out of 5")))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => new ResortReviewCategory(item.Name!.Trim(), Math.Round(item.Rating, 1)))
            .ToList();

        var recent = Array(reviews, "Hotel Reviews")
            .Select(item => new ResortReview(
                Clean(Text(item, "review title")),
                Clean(Text(item, "review comment")),
                (int)Math.Round(Number(item, "review rating"))))
            .Where(review => review.Comment is not null || review.Title is not null)
            .Take(MaxReviews)
            .ToList();

        var count = (int)Number(reviews, "total review count");
        var average = Math.Round(Number(reviews, "total average rating"), 1);

        if (count == 0 && average == 0 && categories.Count == 0 && recent.Count == 0)
        {
            return null;
        }

        return new ResortReviews
        {
            AverageRating = average,
            ReviewCount = count,
            RecommendedPercent = (int)Math.Round(Number(reviews, "recommended ratio") * 100),
            Categories = categories,
            Recent = recent
        };
    }

    private static IReadOnlyList<string> SplitList(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(item => item.Length > 0)
                .ToList();

    private static string? Match(Regex regex, string? text)
    {
        if (text is null)
        {
            return null;
        }

        var match = regex.Match(text);

        return match.Success ? match.Groups["value"].Value.Trim() : null;
    }

    // Case-insensitive property access: the content mixes camelCase and the source file's own names.
    private static JsonElement Child(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return default;
    }

    private static string? Text(JsonElement element, string name)
    {
        var value = Child(element, name);

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static decimal Number(JsonElement element, string name)
    {
        var value = Child(element, name);

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    private static IEnumerable<JsonElement> Array(JsonElement element, string name)
    {
        var value = Child(element, name);

        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
    }
}
