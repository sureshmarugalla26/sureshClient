using ALG.AI.Agentic.Core;
using MCPClient.API.Intent.Root;

namespace MCPClient.API.Services.Origin;

/// <summary>
/// Spec 0014 section 4.2: the one origin a session searches from. A request origin that changed since
/// the last request is a deliberate change in the UI and wins; one that didn't keeps a chat change.
/// Pure.
/// </summary>
public static class SessionOrigin
{
    public static void Apply(ConversationState state, string? requestOrigin, string defaultCode)
    {
        ArgumentNullException.ThrowIfNull(state);

        // Anything but three letters ("Atlanta", "") is not a code: ignored.
        var valid = OriginSettings.IsCode(requestOrigin) ? requestOrigin!.Trim().ToUpperInvariant() : null;

        if (valid is null)
        {
            state.OriginCode ??= defaultCode.ToUpperInvariant();
            return;
        }

        if (!string.Equals(valid, state.RequestOrigin, StringComparison.Ordinal))
        {
            state.OriginCode = valid;
            state.RequestOrigin = valid;
            return;
        }

        state.OriginCode ??= valid;
    }
}
