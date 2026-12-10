using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using Microsoft.Extensions.Options;

namespace MCPClient.API.Services;

/// <summary>
/// Spec 0013 section 4.1: registers the PII check. A deliberate exception to flat registration in
/// Program.cs: the real-vs-null choice is behaviour (AC17), and this is the only way to test it
/// without building the whole host.
/// </summary>
public static class PiiDetectionServiceCollectionExtensions
{
    public static IServiceCollection AddPiiDetection(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(PiiDetectionSettings.SectionName);

        services.AddOptions<PiiDetectionSettings>().Bind(section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<PiiDetectionSettings>, PiiDetectionSettingsValidator>();

        // Read once, as a typed section, to choose the implementation.
        var settings = section.Get<PiiDetectionSettings>() ?? new PiiDetectionSettings();

        // Spec 0013 section 4.6: the gate always gets the composite (built-in first, then Azure); only its
        // Azure part depends on Enabled.
        if (settings.Enabled)
        {
            services.AddHttpClient<PiiDetectionService>();
            services.AddTransient<IPiiDetectionService>(provider => new CompositePiiDetectionService(
                provider.GetRequiredService<PiiDetectionService>(),
                provider.GetRequiredService<IOptions<PiiDetectionSettings>>()));
        }
        else
        {
            services.AddTransient<IPiiDetectionService>(provider => new CompositePiiDetectionService(
                new NullPiiDetectionService(),
                provider.GetRequiredService<IOptions<PiiDetectionSettings>>()));
        }

        return services;
    }
}
