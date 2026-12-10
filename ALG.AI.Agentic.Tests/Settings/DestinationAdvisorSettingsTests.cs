using ALG.AI.Agentic.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Settings;

/// <summary>Spec 0009 section 4.2: the destination advisor's keys, their defaults in code, and the rollback switch.</summary>
public sealed class DestinationAdvisorSettingsTests
{
    private static ServiceProvider Provider(Dictionary<string, string?>? values = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values ?? new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddOptions<DestinationAdvisorSettings>().Bind(configuration.GetSection(DestinationAdvisorSettings.SectionName));

        return services.BuildServiceProvider();
    }

    [Fact]
    public void Settings_ShouldDefaultInCode_WhenTheSectionIsAbsent()
    {
        // Act
        using var provider = Provider();
        var settings = provider.GetRequiredService<IOptions<DestinationAdvisorSettings>>().Value;

        // Assert
        Assert.True(settings.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(4), settings.Timeout);
        Assert.Equal("DestinationAdvisor", DestinationAdvisorSettings.SectionName);
    }

    [Fact]
    public void Settings_ShouldBindTheRollbackSwitchAndTimeout()
    {
        // Act
        using var provider = Provider(new Dictionary<string, string?>
        {
            ["DestinationAdvisor:Enabled"] = "false",
            ["DestinationAdvisor:Timeout"] = "00:00:02"
        });
        var settings = provider.GetRequiredService<IOptions<DestinationAdvisorSettings>>().Value;

        // Assert
        Assert.False(settings.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.Timeout);
    }
}
