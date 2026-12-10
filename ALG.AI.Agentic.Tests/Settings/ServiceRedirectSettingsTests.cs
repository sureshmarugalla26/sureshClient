using ALG.AI.Agentic.Core;
using MCPClient.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Settings;

/// <summary>Spec 0013 AC18: the ServiceRedirect keys, their defaults in code, and what validation refuses.</summary>
public sealed class ServiceRedirectSettingsTests
{
    [Fact]
    public void Validate_ShouldAcceptDefaults_WhenSectionIsAbsent()
    {
        // Arrange
        var settings = new ServiceRedirectSettings();

        // Act
        var error = ServiceRedirectSettings.Validate(settings);

        // Assert
        Assert.Null(error);
        Assert.True(settings.Enabled);
        Assert.Equal("ServiceRedirect", ServiceRedirectSettings.SectionName);
        Assert.Equal("(800) 915-2322", settings.GroupTravelPhone);
        Assert.Equal(TimeSpan.FromSeconds(3), settings.ClassifierTimeout);
    }

    // Spec 0013 section 4.6: the focused topic classifier's timeout must be positive.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_ShouldReturnError_WhenClassifierTimeoutNotPositive(int seconds)
    {
        // Act
        var error = ServiceRedirectSettings.Validate(new ServiceRedirectSettings { ClassifierTimeout = TimeSpan.FromSeconds(seconds) });

        // Assert
        Assert.NotNull(error);
        Assert.Contains("ClassifierTimeout", error);
    }

    [Theory]
    [InlineData("CustomerSupportUrl", "/general/contact/")]
    [InlineData("CruisesUrl", "http://cruises.cheapcaribbean.com/")]
    [InlineData("GroupTravelUrl", "")]
    [InlineData("TravelProtectionUrl", "   ")]
    [InlineData("DominicaBeachFinderUrl", "https://beachfinder.cheapcaribbean.com/a_b")]
    public void Validate_ShouldReturnError_WhenUrlIsInvalid(string key, string value)
    {
        // Arrange
        var settings = Bind(new Dictionary<string, string?> { [$"ServiceRedirect:{key}"] = value });

        // Act
        var error = ServiceRedirectSettings.Validate(settings);

        // Assert
        Assert.NotNull(error);
        Assert.Contains(key, error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("(800)_915-2322")]
    public void Validate_ShouldReturnError_WhenPhoneIsBlankOrHasUnderscore(string phone)
    {
        // Act
        var error = ServiceRedirectSettings.Validate(new ServiceRedirectSettings { GroupTravelPhone = phone });

        // Assert
        Assert.NotNull(error);
        Assert.Contains("GroupTravelPhone", error);
    }

    [Fact]
    public void Validate_ShouldIgnoreValues_WhenDisabled()
    {
        // Arrange
        var settings = new ServiceRedirectSettings { Enabled = false, CruisesUrl = "http://cruises.cheapcaribbean.com/", GroupTravelPhone = "", ClassifierTimeout = TimeSpan.Zero };

        // Act / Assert
        Assert.Null(ServiceRedirectSettings.Validate(settings));
    }

    [Fact]
    public void Validator_ShouldFailWithTheReason_WhenSettingsInvalid()
    {
        // Arrange
        var validator = new ServiceRedirectSettingsValidator();

        // Act
        var failed = validator.Validate(null, new ServiceRedirectSettings { CruisesUrl = "http://x.example/" });
        var passed = validator.Validate(null, new ServiceRedirectSettings());

        // Assert
        Assert.True(failed.Failed);
        Assert.Contains("CruisesUrl", failed.FailureMessage);
        Assert.True(passed.Succeeded);
    }

    private static ServiceRedirectSettings Bind(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddOptions<ServiceRedirectSettings>().Bind(configuration.GetSection(ServiceRedirectSettings.SectionName));

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<ServiceRedirectSettings>>().Value;
    }
}
