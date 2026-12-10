using ALG.AI.Agentic.Core;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services;

/// <summary>Spec 0013 section 4.5: startup validation for <see cref="PiiDetectionSettings"/>, reporting the specific reason.</summary>
public sealed class PiiDetectionSettingsValidator : IValidateOptions<PiiDetectionSettings>
{
    public ValidateOptionsResult Validate(string? name, PiiDetectionSettings options) =>
        PiiDetectionSettings.Validate(options) is { } error
            ? ValidateOptionsResult.Fail(error)
            : ValidateOptionsResult.Success;
}
