namespace MCPClient.API.Intent.Models;

/// <summary>
/// Spec 0013: a service the guest asked about that Shelly does not book itself. The classifier reports
/// it next to the intent; each one has a fixed reply (<c>ServiceRedirects</c>).
/// </summary>
public enum ServiceTopic
{
    None = 0,

    CustomerSupport,

    Cruises,

    CanadaPackages,

    GroupBooking,

    TravelInsurance,

    GroundTransportation,

    Dominica,

    /// <summary>
    /// Spec 0013 section 4.6: a request for something unsafe (drugs, hacking, forged documents, weapons,
    /// hurting someone). Found only by the safety gate's rules and focused classifier, never by the intent
    /// classifier, and always blocked with the content-safety reply; it has no redirect reply.
    /// </summary>
    UnsafeRequest
}
