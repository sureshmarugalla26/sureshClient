namespace ALG.AI.Agentic.Core;

/// <summary>
/// Spec 0013 section 4.5: the Azure AI Language PII check in the chat safety gate. Every key is
/// optional; the defaults below apply when the "PiiDetection" section is absent. Disabled by default:
/// each environment enables it through App Service settings, and the key never enters the repo.
/// </summary>
public sealed class PiiDetectionSettings
{
    public const string SectionName = "PiiDetection";

    /// <summary>Check every prompt for PII before anything else. The rollback switch for the check.</summary>
    public bool Enabled { get; init; }

    /// <summary>The Azure AI Language resource endpoint, e.g. <c>https://my-language.cognitiveservices.azure.com</c>.</summary>
    public string Endpoint { get; init; } = string.Empty;

    public string ApiKey { get; init; } = string.Empty;

    /// <summary>
    /// The PII categories that block a prompt, as one CSV string so an environment replaces the list
    /// (the binder never appends to it). Person, DateTime, Age and Organization are left out on purpose:
    /// travel dates, party descriptions and resort names must not be blocked. Address is in (spec 0013
    /// section 4.6).
    /// </summary>
    public string Categories { get; init; } =
        "CreditCardNumber,USSocialSecurityNumber,USBankAccountNumber,InternationalBankingAccountNumber,USDriversLicenseNumber,USUKPassportNumber,Email,PhoneNumber,Address";

    /// <summary>
    /// Spec 0013 section 4.6: run the offline built-in detector before Azure. On by default, whatever
    /// <see cref="Enabled"/> says, and never validated.
    /// </summary>
    public bool BuiltInEnabled { get; init; } = true;

    /// <summary>An entity at or above this score blocks the prompt.</summary>
    public double MinConfidence { get; init; } = 0.8;

    /// <summary>How long the check may run; a timeout lets the prompt through.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary><see cref="Categories"/> split on commas, trimmed, with blanks dropped.</summary>
    public IReadOnlyList<string> CategoryList =>
        Categories?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>The first problem with these settings, or null when they are valid. A disabled section is not validated.</summary>
    public static string? Validate(PiiDetectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return null;
        }

        if (!ServiceRedirectSettings.IsHttpsUrl(settings.Endpoint))
        {
            return $"{SectionName}:{nameof(Endpoint)} must be an absolute https URL.";
        }

        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            return $"{SectionName}:{nameof(ApiKey)} must not be blank.";
        }

        if (settings.CategoryList.Count == 0)
        {
            return $"{SectionName}:{nameof(Categories)} must name at least one category.";
        }

        if (!(settings.MinConfidence > 0 && settings.MinConfidence <= 1))
        {
            return $"{SectionName}:{nameof(MinConfidence)} must be greater than 0 and at most 1.";
        }

        if (settings.Timeout <= TimeSpan.Zero)
        {
            return $"{SectionName}:{nameof(Timeout)} must be positive.";
        }

        return null;
    }
}
