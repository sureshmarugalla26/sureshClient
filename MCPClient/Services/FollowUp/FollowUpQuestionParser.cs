using System.Text.Json;
using System.Text.Json.Serialization;
using MCPClient.API.StateManagement.Chat;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Splits the package extractor's follow-up (call C's raw output) into plain question text and
/// options. Moved without behavior change from the <c>AgentOrchestrator</c> package early-return
/// path so the follow-up copied into conversation state is parsed the same way.
/// </summary>
public static class FollowUpQuestionParser
{
    private const string OptionsMarker = "Options:";

    public static (string Question, List<FollowupOptions> Options) Parse(string? followUp)
    {
        var followUpQuestion = string.Empty;
        var followupOptions = new List<FollowupOptions>();

        if (string.IsNullOrWhiteSpace(followUp))
        {
            return (followUpQuestion, followupOptions);
        }

        var followUpValue = followUp.Trim();

        // JSON format:
        // {"question":"Where would you like to escape to?","options":"Discover Antigua, ..."}
        if (followUpValue.StartsWith("{", StringComparison.Ordinal))
        {
            try
            {
                using var jsonDocument =
                    JsonDocument.Parse(followUpValue);

                var root = jsonDocument.RootElement;

                if (root.TryGetProperty("question", out var questionElement) &&
                    questionElement.ValueKind == JsonValueKind.String)
                {
                    followUpQuestion =
                        questionElement.GetString() ?? string.Empty;
                }

                if (root.TryGetProperty("options", out var optionsElement))
                {
                    if (optionsElement.ValueKind == JsonValueKind.String)
                    {
                        followupOptions =
                            SplitOptions(optionsElement.GetString() ?? string.Empty);
                    }
                    else if (optionsElement.ValueKind == JsonValueKind.Array)
                    {
                        // Spec 0009: string items as before, and {question, sublabel?} objects.
                        followupOptions = optionsElement
                            .EnumerateArray()
                            .Select(ReadOption)
                            .OfType<FollowupOptions>()
                            .Where(option =>
                                !string.IsNullOrWhiteSpace(option.Question))
                            .ToList();
                    }
                }
            }
            catch (JsonException)
            {
                followUpQuestion = followUpValue;
            }
        }
        else
        {
            var optionsIndex = followUpValue.IndexOf(
                OptionsMarker,
                StringComparison.OrdinalIgnoreCase);

            if (optionsIndex >= 0)
            {
                followUpQuestion =
                    followUpValue[..optionsIndex].Trim();

                followupOptions = SplitOptions(
                    followUpValue[(optionsIndex + OptionsMarker.Length)..].Trim());
            }
            else
            {
                followUpQuestion = followUpValue;
            }
        }

        return (followUpQuestion, followupOptions);
    }

    /// <summary>
    /// Spec 0005 E17: the trimmed string value of a top-level <c>field</c> property when
    /// <paramref name="followUp"/> is a JSON object; otherwise null (blank, text format, no
    /// <c>field</c>, non-string, or malformed JSON).
    /// </summary>
    /// <summary>
    /// Call C's output with its options replaced by <paramref name="options"/>, keeping its question
    /// and field; written as call C's JSON shape so both resolve sites read it unchanged.
    /// </summary>
    public static string WithOptions(string? followUp, string field, IReadOnlyList<string> options) =>
        Write(Parse(followUp).Question, options, field);

    /// <summary>A follow-up in call C's JSON shape, so both resolve sites read it like call C's own.</summary>
    public static string Write(string question, IReadOnlyList<string> options, string field) =>
        JsonSerializer.Serialize(new { question, options, field });

    /// <summary>
    /// A follow-up whose options may carry a subtitle (spec 0009 section 4.1): each option is written as
    /// a lowercase <c>{question, sublabel?}</c> object, the sublabel omitted when null, so
    /// <see cref="Parse"/> reads it back.
    /// </summary>
    public static string Write(string question, IReadOnlyList<FollowupOptions> options, string field)
    {
        ArgumentNullException.ThrowIfNull(options);

        return JsonSerializer.Serialize(new
        {
            question,
            options = options.Select(option => new WrittenOption(option.Question, option.Sublabel)).ToList(),
            field
        });
    }

    private sealed record WrittenOption(
        [property: JsonPropertyName("question")] string Question,
        [property: JsonPropertyName("sublabel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sublabel);

    // A string item, or an object with a string "question" and an optional string "sublabel"; anything else is skipped.
    private static FollowupOptions? ReadOption(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            return new FollowupOptions { Question = item.GetString() ?? string.Empty };
        }

        if (item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty("question", out var question)
            && question.ValueKind == JsonValueKind.String)
        {
            var sublabel = item.TryGetProperty("sublabel", out var sub) && sub.ValueKind == JsonValueKind.String
                ? sub.GetString()
                : null;

            return new FollowupOptions
            {
                Question = question.GetString() ?? string.Empty,
                Sublabel = string.IsNullOrWhiteSpace(sublabel) ? null : sublabel
            };
        }

        return null;
    }

    public static string? ParseField(string? followUp)
    {
        if (string.IsNullOrWhiteSpace(followUp))
        {
            return null;
        }

        var followUpValue = followUp.Trim();

        if (!followUpValue.StartsWith("{", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var jsonDocument = JsonDocument.Parse(followUpValue);

            var root = jsonDocument.RootElement;

            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("field", out var fieldElement)
                && fieldElement.ValueKind == JsonValueKind.String)
            {
                return fieldElement.GetString()?.Trim();
            }
        }
        catch (JsonException)
        {
            // Malformed JSON: no field.
        }

        return null;
    }

    private static List<FollowupOptions> SplitOptions(string optionsText)
    {
        return optionsText
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(option => new FollowupOptions
            {
                Question = option.Trim()
            })
            .Where(option =>
                !string.IsNullOrWhiteSpace(option.Question))
            .ToList();
    }
}
