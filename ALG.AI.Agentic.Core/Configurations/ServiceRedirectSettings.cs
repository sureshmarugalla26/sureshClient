namespace ALG.AI.Agentic.Core;

/// <summary>
/// Spec 0013 section 4.5: the links and phone number in the fixed topic replies (customer support,
/// cruises, group travel, travel protection, Dominica). Every key is optional; the defaults below apply
/// when the "ServiceRedirect" section is absent. The reply copy itself is fixed in code.
/// </summary>
public sealed class ServiceRedirectSettings
{
    public const string SectionName = "ServiceRedirect";

    /// <summary>Route a detected service topic to its fixed reply. The rollback switch for topic redirects.</summary>
    public bool Enabled { get; init; } = true;

    public string CustomerSupportUrl { get; init; } = "https://www.cheapcaribbean.com/general/contact/";

    public string CruisesUrl { get; init; } = "https://cruises.cheapcaribbean.com/";

    public string GroupTravelUrl { get; init; } = "https://www.cheapcaribbean.com/group-travel";

    public string TravelProtectionUrl { get; init; } = "https://www.cheapcaribbean.com/general/travel-protection-plus/";

    /// <summary>Hardcodes a departure and months (spec 0013 section 7, R7): override it per environment.</summary>
    public string DominicaBeachFinderUrl { get; init; } =
        "https://beachfinder.cheapcaribbean.com/destination-less/results?st=destination-less&o=JFK&d=DOM&n=4&m=2026-11,2026-12,2027-01,2027-02";

    public string GroupTravelPhone { get; init; } = "(800) 915-2322";

    /// <summary>
    /// Spec 0013 section 4.6: how long the safety gate's focused topic classifier may run; a timeout means
    /// no topic from it, and the turn proceeds.
    /// </summary>
    public TimeSpan ClassifierTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The first problem with these settings, or null when they are valid. A disabled section is not
    /// validated. No value may contain <c>_</c>: the front end turns <c>_…_</c> into emphasis.
    /// </summary>
    public static string? Validate(ServiceRedirectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return null;
        }

        var urls = new (string Key, string Value)[]
        {
            (nameof(CustomerSupportUrl), settings.CustomerSupportUrl),
            (nameof(CruisesUrl), settings.CruisesUrl),
            (nameof(GroupTravelUrl), settings.GroupTravelUrl),
            (nameof(TravelProtectionUrl), settings.TravelProtectionUrl),
            (nameof(DominicaBeachFinderUrl), settings.DominicaBeachFinderUrl)
        };

        foreach (var (key, value) in urls)
        {
            if (!IsHttpsUrl(value) || value.Contains('_'))
            {
                return $"{SectionName}:{key} must be an absolute https URL with no '_'.";
            }
        }

        if (string.IsNullOrWhiteSpace(settings.GroupTravelPhone) || settings.GroupTravelPhone.Contains('_'))
        {
            return $"{SectionName}:{nameof(GroupTravelPhone)} must not be blank or contain '_'.";
        }

        if (settings.ClassifierTimeout <= TimeSpan.Zero)
        {
            return $"{SectionName}:{nameof(ClassifierTimeout)} must be positive.";
        }

        return null;
    }

    internal static bool IsHttpsUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;
}
