using ALG.AI.Agentic.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Settings;

/// <summary>Spec 0007 section 4.9: the four keys, their defaults in code, and that the rollback switches bind.</summary>
public sealed class PartyAndAdvisorSettingsTests
{
    private static ServiceProvider Provider(Dictionary<string, string?>? values = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values ?? new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddOptions<TripPartySettings>().Bind(configuration.GetSection(TripPartySettings.SectionName));
        services.AddOptions<PackageAdvisorSettings>().Bind(configuration.GetSection(PackageAdvisorSettings.SectionName));

        return services.BuildServiceProvider();
    }

    [Fact]
    public void Settings_ShouldDefaultInCode_WhenTheSectionsAreAbsent()
    {
        // Act
        using var provider = Provider();
        var party = provider.GetRequiredService<IOptions<TripPartySettings>>().Value;
        var advisor = provider.GetRequiredService<IOptions<PackageAdvisorSettings>>().Value;

        // Assert
        Assert.True(party.Ask);
        Assert.Equal(TimeSpan.FromSeconds(4), party.Timeout);
        Assert.False(party.DiagnosticHeader);
        Assert.True(advisor.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(5), advisor.Timeout);
        Assert.Equal("TripParty", TripPartySettings.SectionName);
        Assert.Equal("PackageAdvisor", PackageAdvisorSettings.SectionName);
    }

    [Fact]
    public void Settings_ShouldBindTheRollbackSwitchesAndTimeouts()
    {
        // Act
        using var provider = Provider(new Dictionary<string, string?>
        {
            ["TripParty:Ask"] = "false",
            ["TripParty:Timeout"] = "00:00:01",
            ["TripParty:DiagnosticHeader"] = "true",
            ["PackageAdvisor:Enabled"] = "false",
            ["PackageAdvisor:Timeout"] = "00:00:03"
        });
        var party = provider.GetRequiredService<IOptions<TripPartySettings>>().Value;
        var advisor = provider.GetRequiredService<IOptions<PackageAdvisorSettings>>().Value;

        // Assert
        Assert.False(party.Ask);
        Assert.Equal(TimeSpan.FromSeconds(1), party.Timeout);
        Assert.True(party.DiagnosticHeader);
        Assert.False(advisor.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(3), advisor.Timeout);
    }
}
