using System.Globalization;
using MCPClient.API.Models;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.StateManagement.Services;

/// <summary>
/// Lays a control's submitted values over this turn's extraction: the slider's price range, and a
/// list's picked items into the field that list fills. Structured input, so it beats the model's
/// reading of the "Selected price range from …" text. Dates are <see cref="PackageTripDates"/>'s. Pure.
/// </summary>
public static class PackageRequestValues
{
    public static void Apply(PackageExtractionResult current, ChatRequestInputs? inputs)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (inputs is null)
        {
            return;
        }

        // A range with its ends the wrong way round says nothing reliable; the model's reading stands.
        if (inputs.MinPrice > 0 && inputs.MaxPrice > 0 && inputs.MinPrice > inputs.MaxPrice)
        {
            return;
        }

        if (inputs.MinPrice > 0)
        {
            current.MinPrice = inputs.MinPrice.ToString(CultureInfo.InvariantCulture);
        }

        if (inputs.MaxPrice > 0)
        {
            current.MaximumPrice = inputs.MaxPrice.ToString(CultureInfo.InvariantCulture);
        }

        if (inputs.PickedItems is not { Count: > 0 } items)
        {
            return;
        }

        var joined = string.Join(", ", items);

        switch (inputs.SuggestionCd?.Trim().ToUpperInvariant())
        {
            case "TH":
                current.HotelThemes = joined;
                break;
            case "AM":
                current.Amenities = joined;
                break;
            case "AT":
                current.Activities = joined;
                break;
            case "TDS":
                current.DestinationName = items[0];
                break;
            case "PD":
                var digits = new string(items[0].TakeWhile(char.IsDigit).ToArray());
                if (digits.Length > 0)
                {
                    current.Nights = digits;
                }

                break;
        }
    }
}
