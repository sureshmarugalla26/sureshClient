namespace MCPClient.API.Models;

/// <summary>
/// The structured inputs the front end sends beside the message: the code of the control involved
/// ("Select Price" sends PR) and that control's values — the calendar's dates (yyyy-MM-dd, format
/// already validated), the slider's price range, a list's picked items. All beat what the model reads
/// from the text.
/// </summary>
public sealed record ChatRequestInputs(
    string? DepartureDate,
    string? ReturnDate,
    string? SuggestionCd = null,
    int MinPrice = 0,
    int MaxPrice = 0,
    IReadOnlyList<string>? PickedItems = null)
{
    /// <summary>
    /// True when the request carries the value of the control its code names: the control was
    /// answered. A code with no value is a request to show that control.
    /// </summary>
    public bool AnswersControl => SuggestionCd?.Trim().ToUpperInvariant() switch
    {
        "PR" => MinPrice > 0 || MaxPrice > 0,
        "TD" => DepartureDate is not null || ReturnDate is not null,
        null or "" => false,
        _ => PickedItems is { Count: > 0 }
    };

    /// <summary>Null when the request carries none of them.</summary>
    public static ChatRequestInputs? From(ALG.AI.Agentic.Core.DTOs.Chat.ChatRequest? request)
    {
        if (request is null)
        {
            return null;
        }

        var picked = (request.PreferedActivityList ?? [])
            .Select(item => item?.PreferedActivity?.Trim())
            .Where(item => !string.IsNullOrEmpty(item))
            .Select(item => item!)
            .ToList();

        var inputs = new ChatRequestInputs(
            Blank(request.DepartureDate),
            Blank(request.ReturnDate),
            Blank(request.SuggestionCd),
            Math.Max(0, request.MinPrice),
            Math.Max(0, request.MaxPrice),
            picked);

        return inputs is { DepartureDate: null, ReturnDate: null, SuggestionCd: null, MinPrice: 0, MaxPrice: 0, PickedItems.Count: 0 }
            ? null
            : inputs;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
