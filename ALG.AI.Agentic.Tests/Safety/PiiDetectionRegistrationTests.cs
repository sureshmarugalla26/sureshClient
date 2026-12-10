using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using MCPClient.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Safety;

/// <summary>
/// Spec 0013 AC17 (as revised in section 4.6): AddPiiDetection always registers the composite check, whose
/// Azure part is the null check unless PiiDetection:Enabled is true.
/// </summary>
public sealed class PiiDetectionRegistrationTests
{
    private static ServiceProvider Provider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPiiDetection(configuration);

        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddPiiDetection_ShouldRegisterNullService_WhenDisabled()
    {
        // Act: the section is absent, so the in-code default (disabled) applies.
        using var provider = Provider(new Dictionary<string, string?>());

        // Assert
        var composite = Assert.IsType<CompositePiiDetectionService>(provider.GetRequiredService<IPiiDetectionService>());
        Assert.IsType<NullPiiDetectionService>(composite.Azure);
        Assert.False(provider.GetRequiredService<IOptions<PiiDetectionSettings>>().Value.Enabled);
        Assert.True(provider.GetRequiredService<IOptions<PiiDetectionSettings>>().Value.BuiltInEnabled);
    }

    [Fact]
    public void AddPiiDetection_ShouldRegisterRealService_WhenEnabled()
    {
        // Act
        using var provider = Provider(new Dictionary<string, string?>
        {
            ["PiiDetection:Enabled"] = "true",
            ["PiiDetection:Endpoint"] = "https://language.example.com",
            ["PiiDetection:ApiKey"] = "key"
        });

        // Assert
        var composite = Assert.IsType<CompositePiiDetectionService>(provider.GetRequiredService<IPiiDetectionService>());
        Assert.IsType<PiiDetectionService>(composite.Azure);
    }

    [Fact]
    public async Task AddPiiDetection_ShouldStillBlockBuiltInPii_WhenAzureDisabled()
    {
        // Arrange: Azure is off (the committed default), so only the built-in detector can find this.
        using var provider = Provider(new Dictionary<string, string?>());

        // Act
        var found = await provider.GetRequiredService<IPiiDetectionService>().ContainsPiiAsync("my SSN is 123-45-6789");

        // Assert
        Assert.True(found);
    }

    [Fact]
    public void AddPiiDetection_ShouldFailValidation_WhenEnabledWithoutKey()
    {
        // Arrange
        using var provider = Provider(new Dictionary<string, string?>
        {
            ["PiiDetection:Enabled"] = "true",
            ["PiiDetection:Endpoint"] = "https://language.example.com"
        });

        // Act / Assert: the validator is wired, and reports the reason.
        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PiiDetectionSettings>>().Value);
        Assert.Contains("ApiKey", error.Message);
    }
}
