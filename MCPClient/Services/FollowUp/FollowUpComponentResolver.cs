using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Spec 0005 §4.1: derives the follow-up input component. Pure. Call C's own <c>field</c> (E17) wins
/// when recognised; otherwise the state fallback applies: call C asks in a fixed order (Destination,
/// then dates/month, then nights), so the first missing field names the control. "Blank" means
/// <see cref="string.IsNullOrWhiteSpace"/>.
/// </summary>
public static class FollowUpComponentResolver
{
    public static FollowUpComponent? Resolve(
        PackageConversationState? packageState,
        string question,
        IReadOnlyList<FollowupOptions> options,
        string? askedField)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Global rule: only where the SSE followups event fires.
        if (string.IsNullOrEmpty(question) && options.Count == 0)
        {
            return null;
        }

        // Call C's field first (E17); the package state is not consulted when it is recognised.
        if (FollowUpFields.IsRecognised(askedField))
        {
            var field = askedField!.Trim();

            if (string.Equals(field, FollowUpFields.Destination, StringComparison.OrdinalIgnoreCase))
            {
                return ListOrNull(FollowUpComponentCodes.Destinations, options);
            }

            if (string.Equals(field, FollowUpFields.TravelDate, StringComparison.OrdinalIgnoreCase))
            {
                return TravelDates();
            }

            if (string.Equals(field, FollowUpFields.Nights, StringComparison.OrdinalIgnoreCase))
            {
                return ListOrNull(FollowUpComponentCodes.Nights, options);
            }

            if (string.Equals(field, FollowUpFields.Price, StringComparison.OrdinalIgnoreCase))
            {
                return PriceRange();
            }

            if (string.Equals(field, FollowUpFields.Themes, StringComparison.OrdinalIgnoreCase))
            {
                return ListOrNull(FollowUpComponentCodes.Themes, options);
            }

            if (string.Equals(field, FollowUpFields.Amenities, StringComparison.OrdinalIgnoreCase))
            {
                return ListOrNull(FollowUpComponentCodes.Amenities, options);
            }

            if (string.Equals(field, FollowUpFields.Activities, StringComparison.OrdinalIgnoreCase))
            {
                return ListOrNull(FollowUpComponentCodes.Activities, options);
            }

            // other: call C asked about something with no component.
            return null;
        }

        return FromState(packageState, options);
    }

    private static FollowUpComponent? FromState(PackageConversationState? packageState, IReadOnlyList<FollowupOptions> options)
    {
        if (packageState is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(packageState.DestinationCode)
            && string.IsNullOrWhiteSpace(packageState.Destination))
        {
            return ListOrNull(FollowUpComponentCodes.Destinations, options);
        }

        if (string.IsNullOrWhiteSpace(packageState.DepartureDate)
            && string.IsNullOrWhiteSpace(packageState.Month))
        {
            return TravelDates();
        }

        if (string.IsNullOrWhiteSpace(packageState.Nights))
        {
            return ListOrNull(FollowUpComponentCodes.Nights, options);
        }

        // None of the three missing: unreachable today, defensive only.
        return null;
    }

    // Emitted even with no options: the front end opens the calendar from it (E15).
    private static FollowUpComponent TravelDates() => new()
    {
        SuggestionCd = FollowUpComponentCodes.TravelDates,
        ComponentType = FollowUpComponentCodes.TravelDate,
        NumberOfSelection = 0
    };

    // The price slider needs nothing but its code, like the calendar.
    private static FollowUpComponent PriceRange() => new()
    {
        SuggestionCd = FollowUpComponentCodes.Price,
        ComponentType = FollowUpComponentCodes.PriceRange,
        NumberOfSelection = 0
    };

    private static FollowUpComponent? ListOrNull(string suggestionCd, IReadOnlyList<FollowupOptions> options)
    {
        // A list with nothing to pick is no component.
        if (options.Count == 0)
        {
            return null;
        }

        return new FollowUpComponent
        {
            SuggestionCd = suggestionCd,
            ComponentType = FollowUpComponentCodes.List,
            NumberOfSelection = 1
        };
    }
}
