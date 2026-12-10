using ALG.AI.Agentic.Core;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services.Origin;

/// <summary>Spec 0014 section 4.5: startup validation for <see cref="OriginSettings"/>, reporting the specific reason.</summary>
public sealed class OriginSettingsValidator : IValidateOptions<OriginSettings>
{
    public ValidateOptionsResult Validate(string? name, OriginSettings options) =>
        OriginSettings.Validate(options) is { } error
            ? ValidateOptionsResult.Fail(error)
            : ValidateOptionsResult.Success;
}
