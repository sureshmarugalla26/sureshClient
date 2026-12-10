using System.Net;
using ALG.AI.Agentic.Core;
using MCPClient.API.Intent.Models;

namespace MCPClient.API.Services.FollowUp;

/// <summary>
/// Spec 0013 section 4.1: the fixed, brand-approved reply for each service topic. The copy is the
/// business table's text exactly, with no added periods (revision 7), and each link wraps the table's
/// bold phrase. Links and the phone number come from validated settings and are HTML-encoded. Nothing
/// here comes from the model or the guest. Pure.
/// </summary>
public static class ServiceRedirects
{
    /// <summary>The reply for <paramref name="topic"/>. Only called for a detected topic; <see cref="ServiceTopic.None"/> throws.</summary>
    public static string Reply(ServiceTopic topic, ServiceRedirectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return topic switch
        {
            // Row 1 must keep its anchor: the front end replaces a plain-text reply naming the customer
            // service department with canned text (spec 0013 section 7, R1 hazard b).
            ServiceTopic.CustomerSupport =>
                $"Thank you for reaching out. Our {Link(settings.CustomerSupportUrl, "customer service department")} is the best place to help with this, and they’ll be happy to support you",
            ServiceTopic.Cruises =>
                $"Thanks for your question! For cruise details, please contact our {Link(settings.CruisesUrl, "Cruises | CheapCaribbean")}",
            ServiceTopic.CanadaPackages =>
                "Our vacation packages aren’t available for Canada at this time, but I’d be glad to help you with supported destinations like Cancun, Punta Cana, or Montego Bay.",
            ServiceTopic.GroupBooking =>
                $"Please go through the group policy details at {Link(settings.GroupTravelUrl, "Group Travel Inquiry | CheapCaribbean")} or reach out to {WebUtility.HtmlEncode(settings.GroupTravelPhone)}",
            ServiceTopic.TravelInsurance =>
                $"Please go through the travel insurance details at {Link(settings.TravelProtectionUrl, "Travel Protection | CheapCaribbean")}",
            ServiceTopic.GroundTransportation =>
                "We offer many options for ground transportation, which you can add during the checkout process.",
            ServiceTopic.Dominica =>
                $"Thanks for your interest! Currently, we don’t offer vacation packages to Dominica. However, you can explore other available vacation options through {Link(settings.DominicaBeachFinderUrl, "CheapCaribbean’s Budget Beach Finder")}.",
            // None, and UnsafeRequest (the safety gate blocks it before routing), have no reply.
            _ => throw new ArgumentOutOfRangeException(nameof(topic), topic, "Only a detected service topic has a reply.")
        };
    }

    /// <summary>The <c>ChatResponse.Disclaimer</c> anchor shape: opens in a new tab, labelled for screen readers.</summary>
    private static string Link(string url, string text) =>
        $"<a href='{WebUtility.HtmlEncode(url)}' aria-label='{text}, opens in a new tab' rel='noopener' target='_blank'>{text}</a>";
}
