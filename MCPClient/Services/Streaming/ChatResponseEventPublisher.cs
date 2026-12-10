using MCPClient.API.Interfaces;
using ChatApiResponse = MCPClient.API.Models.Chat.ChatResponse;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Maps an assembled chat response to its stream events, in this order: the fallback
/// <c>delta</c> (only when nothing was streamed), <c>packages</c>, <c>powerPackages</c>,
/// <c>resortContent</c>, <c>hotelImages</c>, <c>restaurantMenu</c>, then <c>followups</c>.
/// </summary>
public sealed class ChatResponseEventPublisher
{
    public async Task PublishAsync(ChatApiResponse response, IChatEventSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(sink);

        var data = response.Data;

        if (!sink.HasSentDelta && !string.IsNullOrEmpty(data.Assistant))
        {
            await sink.DeltaAsync(data.Assistant, cancellationToken);
        }

        if (data.Packages is { Count: > 0 })
        {
            await sink.EventAsync(
                "packages",
                // The note goes only when there is one, like followUpComponent: the fold must equal
                // the prompt route's data, which omits a null note.
                data.PackagesNote is null
                    ? new { packages = data.Packages, packagesFlag = data.PackagesFlag }
                    : new { packages = data.Packages, packagesFlag = data.PackagesFlag, packagesNote = data.PackagesNote },
                cancellationToken);
        }

        if (data.PowerPackages is { Count: > 0 })
        {
            await sink.EventAsync(
                "powerPackages",
                new { powerPackages = data.PowerPackages, isPowerReviewFlag = data.IsPowerReviewFlag },
                cancellationToken);
        }

        if (data.ResortContent is not null)
        {
            await sink.EventAsync(
                "resortContent",
                new { resortContent = data.ResortContent, isResortFlag = data.IsResortFlag },
                cancellationToken);
        }

        if (data.HotelImages is { Count: > 0 })
        {
            await sink.EventAsync(
                "hotelImages",
                new { hotelImages = data.HotelImages, isImageFlag = data.IsImageFlag },
                cancellationToken);
        }

        if (data.RestaurantMenu is { Count: > 0 })
        {
            await sink.EventAsync(
                "restaurantMenu",
                new { restaurantMenu = data.RestaurantMenu, isMenuFlag = data.IsMenuFlag },
                cancellationToken);
        }

        if (!string.IsNullOrEmpty(data.FollowUpQuestion) || data.FollowupOptions is { Count: > 0 })
        {
            // Spec 0005: two shapes, so "followUpComponent": null is never written (the stream's
            // serializer options write nulls).
            object payload = data.FollowUpComponent is null
                ? new { followUpQuestion = data.FollowUpQuestion, followupOptions = data.FollowupOptions }
                : new
                {
                    followUpQuestion = data.FollowUpQuestion,
                    followupOptions = data.FollowupOptions,
                    followUpComponent = data.FollowUpComponent
                };

            await sink.EventAsync("followups", payload, cancellationToken);
        }
    }

    /// <summary>
    /// The payload of the terminal <c>done</c> event for a successful turn. <paramref name="steps"/>
    /// is the turn's final step record (spec 0002); it is sent only here, never saved.
    /// </summary>
    public static object CreateDonePayload(ChatApiResponse response, IReadOnlyList<ChatStep>? steps = null)
    {
        ArgumentNullException.ThrowIfNull(response);

        var data = response.Data;

        // Spec 0014: two shapes, so "selectedOrg": null is never written (the stream's serializer options
        // write nulls) - a blocked reply's done omits it, as the prompt route does.
        if (data.SelectedOrg is null)
        {
            return new
            {
                status = response.Status,
                errorMessage = response.ErrorMessage,
                user = data.User,
                assistant = data.Assistant,
                disclaimer = data.Disclaimer,
                packagesFlag = data.PackagesFlag,
                isResortFlag = data.IsResortFlag,
                isMenuFlag = data.IsMenuFlag,
                isPowerReviewFlag = data.IsPowerReviewFlag,
                isImageFlag = data.IsImageFlag,
                resortImagesFlag = data.ResortImagesFlag,
                steps = steps ?? Array.Empty<ChatStep>()
            };
        }

        return new
        {
            status = response.Status,
            errorMessage = response.ErrorMessage,
            user = data.User,
            assistant = data.Assistant,
            disclaimer = data.Disclaimer,
            packagesFlag = data.PackagesFlag,
            isResortFlag = data.IsResortFlag,
            isMenuFlag = data.IsMenuFlag,
            isPowerReviewFlag = data.IsPowerReviewFlag,
            isImageFlag = data.IsImageFlag,
            resortImagesFlag = data.ResortImagesFlag,
            selectedOrg = data.SelectedOrg,
            steps = steps ?? Array.Empty<ChatStep>()
        };
    }
}
