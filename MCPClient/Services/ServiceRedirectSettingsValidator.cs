using ALG.AI.Agentic.Core;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services;

/// <summary>Spec 0013 section 4.5: startup validation for <see cref="ServiceRedirectSettings"/>, reporting the specific reason.</summary>
public sealed class ServiceRedirectSettingsValidator : IValidateOptions<ServiceRedirectSettings>
{
    public ValidateOptionsResult Validate(string? name, ServiceRedirectSettings options) =>
        ServiceRedirectSettings.Validate(options) is { } error
            ? ValidateOptionsResult.Fail(error)
            : ValidateOptionsResult.Success;
}
