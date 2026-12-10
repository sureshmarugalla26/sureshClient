using ALG.AI.Agentic.Core;
using MCPClient.API.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ALG.AI.Agentic.Tests.Settings;

/// <summary>Spec 0013 AC18: the PiiDetection keys, their defaults in code, and what validation refuses when enabled.</summary>
public sealed class PiiDetectionSettingsTests
{
    private static PiiDetectionSettings Valid() => new()
    {
        Enabled = true,
        Endpoint = "https://language.example.com",
        ApiKey = "key"
    };

    [Fact]
    public void Validate_ShouldAcceptDefaults_WhenSectionIsAbsent()
    {
        // Arrange
        var settings = new PiiDetectionSettings();

        // Act / Assert
        Assert.Null(PiiDetectionSettings.Validate(settings));
        Assert.False(settings.Enabled);
        Assert.Equal(0.8, settings.MinConfidence);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.Timeout);
        // Spec 0013 section 4.6: Address joins the eight original categories, and the built-in detector is on.
        Assert.Equal(9, settings.CategoryList.Count);
        Assert.Contains("Address", settings.CategoryList);
        Assert.True(settings.BuiltInEnabled);
        Assert.Equal("PiiDetection", PiiDetectionSettings.SectionName);
        Assert.Null(PiiDetectionSettings.Validate(Valid()));
    }

    [Fact]
    public void Validate_ShouldReturnError_WhenApiKeyBlank()
    {
        Assert.Contains("ApiKey", PiiDetectionSettings.Validate(new PiiDetectionSettings { Enabled = true, Endpoint = "https://language.example.com", ApiKey = " " }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://language.example.com")]
    [InlineData("language.example.com")]
    public void Validate_ShouldReturnError_WhenEndpointNotHttps(string endpoint)
    {
        Assert.Contains("Endpoint", PiiDetectionSettings.Validate(new PiiDetectionSettings { Enabled = true, Endpoint = endpoint, ApiKey = "key" }));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" , ,")]
    public void Validate_ShouldReturnError_WhenCategoriesHaveNoEntries(string categories)
    {
        Assert.Contains("Categories", PiiDetectionSettings.Validate(new PiiDetectionSettings { Enabled = true, Endpoint = "https://language.example.com", ApiKey = "key", Categories = categories }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.1)]
    public void Validate_ShouldReturnError_WhenMinConfidenceOutOfRange(double minConfidence)
    {
        Assert.Contains("MinConfidence", PiiDetectionSettings.Validate(new PiiDetectionSettings { Enabled = true, Endpoint = "https://language.example.com", ApiKey = "key", MinConfidence = minConfidence }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_ShouldReturnError_WhenTimeoutNotPositive(int seconds)
    {
        Assert.Contains("Timeout", PiiDetectionSettings.Validate(new PiiDetectionSettings { Enabled = true, Endpoint = "https://language.example.com", ApiKey = "key", Timeout = TimeSpan.FromSeconds(seconds) }));
    }

    [Fact]
    public void Validate_ShouldAcceptMinConfidenceOfOne_WhenEnabled()
    {
        Assert.Null(PiiDetectionSettings.Validate(new PiiDetectionSettings { Enabled = true, Endpoint = "https://language.example.com", ApiKey = "key", MinConfidence = 1 }));
    }

    [Fact]
    public void Validate_ShouldIgnoreValues_WhenDisabled()
    {
        // Arrange
        var settings = new PiiDetectionSettings { Enabled = false, ApiKey = "", MinConfidence = 5, Timeout = TimeSpan.FromSeconds(-1), Endpoint = "http://x", Categories = "" };

        // Act / Assert
        Assert.Null(PiiDetectionSettings.Validate(settings));
    }

    [Fact]
    public void CategoryList_ShouldReplaceDefaults_WhenCategoriesOverridden()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PiiDetection:Categories"] = "Email" })
            .Build();
        var services = new ServiceCollection();
        services.AddOptions<PiiDetectionSettings>().Bind(configuration.GetSection(PiiDetectionSettings.SectionName));
        using var provider = services.BuildServiceProvider();

        // Act
        var settings = provider.GetRequiredService<IOptions<PiiDetectionSettings>>().Value;

        // Assert
        Assert.Equal(["Email"], settings.CategoryList);
    }

    [Fact]
    public void Validator_ShouldFailWithTheReason_WhenSettingsInvalid()
    {
        // Arrange
        var validator = new PiiDetectionSettingsValidator();

        // Act
        var failed = validator.Validate(null, new PiiDetectionSettings { Enabled = true, Endpoint = "https://language.example.com" });

        // Assert
        Assert.True(failed.Failed);
        Assert.Contains("ApiKey", failed.FailureMessage);
        Assert.True(validator.Validate(null, Valid()).Succeeded);
    }
}
