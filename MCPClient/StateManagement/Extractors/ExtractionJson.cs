using System.Text.Json;
using System.Text.RegularExpressions;

namespace MCPClient.API.StateManagement.Extractors;

/// <summary>
/// Reads the extraction model's JSON, mending the slips it makes - a property name with a stray
/// first character ($returnDate"), a code fence, a trailing comma - rather than losing every value
/// in the reply over one of them. Pure.
/// </summary>
public static class ExtractionJson
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    // A line that starts a property with something other than a quote: `  $returnDate": …`.
    private static readonly Regex BrokenName = new(
        @"(?m)^(?<indent>\s*)[^""\s{}\[\],:](?<name>[A-Za-z_][A-Za-z0-9_]*)""\s*:",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private static readonly Regex TrailingComma = new(@",(\s*[}\]])", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>The parsed value, or null when the text is not JSON even after mending.</summary>
    public static T? Read<T>(string? text) where T : class
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(text, Options);
        }
        catch (JsonException)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(Mend(text), Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public static string Mend(string text)
    {
        var mended = text.Trim();

        if (mended.StartsWith("```", StringComparison.Ordinal))
        {
            var start = mended.IndexOf('{');
            var end = mended.LastIndexOf('}');
            mended = start >= 0 && end > start ? mended[start..(end + 1)] : mended;
        }

        mended = BrokenName.Replace(mended, match => $"{match.Groups["indent"].Value}\"{match.Groups["name"].Value}\":");

        return TrailingComma.Replace(mended, "$1");
    }
}
