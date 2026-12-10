using System.Text.Json;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Reads the reply text and disclaimer from call D's output. Moved without behavior change from
/// <c>AgentOrchestrator</c> (answer parsing and <c>CleanLlmJsonResponse</c>) so the streaming and
/// non-streaming paths share it.
/// </summary>
public static class LlmAnswerParser
{
    public const string FallbackAnswer = "I was unable to generate a response.";

    public static (string Answer, string Disclaimer) Parse(string? responseText, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        string answer =
            FallbackAnswer;

        string disclaimer =
            string.Empty;

        var jsonResult =
            responseText?.Trim()
            ?? string.Empty;

        if (string.IsNullOrWhiteSpace(jsonResult))
        {
            answer =
                FallbackAnswer;
        }
        else
        {
            jsonResult =
                CleanLlmJsonResponse(
                    jsonResult);

            try
            {
                if (jsonResult.TrimStart().StartsWith(
                        "{",
                        StringComparison.Ordinal))
                {
                    using var document =
                        JsonDocument.Parse(jsonResult);

                    var root =
                        document.RootElement;

                    if (root.TryGetProperty(
                            "answer",
                            out var answerElement) &&
                        answerElement.ValueKind ==
                            JsonValueKind.String)
                    {
                        answer =
                            answerElement.GetString()
                            ?? answer;
                    }

                    if (root.TryGetProperty(
                            "disclaimer",
                            out var disclaimerElement) &&
                        disclaimerElement.ValueKind ==
                            JsonValueKind.String)
                    {
                        disclaimer =
                            disclaimerElement.GetString()
                            ?? string.Empty;
                    }
                }
                else
                {
                    answer = jsonResult;
                }
            }
            catch (JsonException ex)
            {
                logger.LogWarning(
                    ex,
                    "Unable to parse answer from LLM JSON. " +
                    "Using raw response.");

                answer = jsonResult;
            }
        }

        return (answer, disclaimer);
    }

    /// <summary>
    /// Spec 0010: the optional top-level string field <c>nextStep</c> of call D's JSON. Null for plain
    /// text, a missing field, a non-string value or an empty one. <see cref="Parse"/> is unchanged.
    /// </summary>
    public static string? ParseNextStep(string? responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return null;
        }

        var json = CleanLlmJsonResponse(responseText.Trim());

        if (!json.TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);

            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("nextStep", out var element)
                && element.ValueKind == JsonValueKind.String)
            {
                var value = element.GetString();

                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }
        catch (JsonException)
        {
            // Not JSON: there is no next step.
        }

        return null;
    }

    // ================================================================
    // CLEAN LLM JSON
    // ================================================================

    private static string CleanLlmJsonResponse(string jsonResult)
    {
        if (string.IsNullOrWhiteSpace(jsonResult))
        {
            return jsonResult;
        }
        var json = jsonResult.Trim();
        // Remove Markdown code fences.
        if (json.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = json.IndexOf('\n');
            if (firstNewLine >= 0)
            {
                json = json[(firstNewLine + 1)..];
            }
            var lastFence = json.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
            {
                json = json[..lastFence];
            }
            json = json.Trim();
        }

        var firstBrace = json.IndexOf('{');
        var lastBrace = json.LastIndexOf('}');
        if (firstBrace >= 0 && lastBrace > firstBrace)
        {
            json = json.Substring(firstBrace, lastBrace - firstBrace + 1);
        }
        return json.Trim();
    }
}
