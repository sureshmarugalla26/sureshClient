using ALG.AI.Agentic.Core;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services.FollowUp;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0013 AC3 and AC4: each topic reply is exactly the section 4.1 literal (copied here verbatim, not
/// built from the code under test), and a configured URL replaces the default.
/// </summary>
public sealed class ServiceRedirectsTests
{
    public const string CustomerSupport = "Thank you for reaching out. Our <a href='https://www.cheapcaribbean.com/general/contact/' aria-label='customer service department, opens in a new tab' rel='noopener' target='_blank'>customer service department</a> is the best place to help with this, and they’ll be happy to support you";
    public const string Cruises = "Thanks for your question! For cruise details, please contact our <a href='https://cruises.cheapcaribbean.com/' aria-label='Cruises | CheapCaribbean, opens in a new tab' rel='noopener' target='_blank'>Cruises | CheapCaribbean</a>";
    public const string CanadaPackages = "Our vacation packages aren’t available for Canada at this time, but I’d be glad to help you with supported destinations like Cancun, Punta Cana, or Montego Bay.";
    public const string GroupBooking = "Please go through the group policy details at <a href='https://www.cheapcaribbean.com/group-travel' aria-label='Group Travel Inquiry | CheapCaribbean, opens in a new tab' rel='noopener' target='_blank'>Group Travel Inquiry | CheapCaribbean</a> or reach out to (800) 915-2322";
    public const string TravelInsurance = "Please go through the travel insurance details at <a href='https://www.cheapcaribbean.com/general/travel-protection-plus/' aria-label='Travel Protection | CheapCaribbean, opens in a new tab' rel='noopener' target='_blank'>Travel Protection | CheapCaribbean</a>";
    public const string GroundTransportation = "We offer many options for ground transportation, which you can add during the checkout process.";
    public const string Dominica = "Thanks for your interest! Currently, we don’t offer vacation packages to Dominica. However, you can explore other available vacation options through <a href='https://beachfinder.cheapcaribbean.com/destination-less/results?st=destination-less&amp;o=JFK&amp;d=DOM&amp;n=4&amp;m=2026-11,2026-12,2027-01,2027-02' aria-label='CheapCaribbean’s Budget Beach Finder, opens in a new tab' rel='noopener' target='_blank'>CheapCaribbean’s Budget Beach Finder</a>.";

    /// <summary>The section 4.1 literal for a topic.</summary>
    public static string Expected(ServiceTopic topic) => topic switch
    {
        ServiceTopic.CustomerSupport => CustomerSupport,
        ServiceTopic.Cruises => Cruises,
        ServiceTopic.CanadaPackages => CanadaPackages,
        ServiceTopic.GroupBooking => GroupBooking,
        ServiceTopic.TravelInsurance => TravelInsurance,
        ServiceTopic.GroundTransportation => GroundTransportation,
        ServiceTopic.Dominica => Dominica,
        _ => throw new ArgumentOutOfRangeException(nameof(topic))
    };

    public static TheoryData<ServiceTopic> AllTopics => new()
    {
        ServiceTopic.CustomerSupport,
        ServiceTopic.Cruises,
        ServiceTopic.CanadaPackages,
        ServiceTopic.GroupBooking,
        ServiceTopic.TravelInsurance,
        ServiceTopic.GroundTransportation,
        ServiceTopic.Dominica
    };

    [Theory]
    [MemberData(nameof(AllTopics))]
    public void Reply_ShouldEqualCatalogueLiteral_WhenDefaultSettings(ServiceTopic topic)
    {
        // Act
        var reply = ServiceRedirects.Reply(topic, new ServiceRedirectSettings());

        // Assert
        Assert.Equal(Expected(topic), reply);

        var anchors = CountOf(reply, "<a ");
        if (topic is ServiceTopic.CanadaPackages or ServiceTopic.GroundTransportation)
        {
            // AI-UI auto-links "CheapCaribbean" in plain text, so plain rows never name it.
            Assert.DoesNotContain("<a", reply);
            Assert.DoesNotContain("CheapCaribbean", reply);
        }
        else
        {
            Assert.Equal(1, anchors);
        }
    }

    [Fact]
    public void Reply_ShouldContainNoUnderscoreBesideBlank_WhenAnyTopic()
    {
        // Spec 0013 section 4.6: UnsafeRequest is blocked by the gate and has no reply.
        foreach (var topic in Enum.GetValues<ServiceTopic>().Where(t => t is not (ServiceTopic.None or ServiceTopic.UnsafeRequest)))
        {
            // Act
            var reply = ServiceRedirects.Reply(topic, new ServiceRedirectSettings());

            // Assert: AI-UI turns _…_ into <em>, even in HTML replies.
            Assert.DoesNotContain("_", reply.Replace("_blank", string.Empty, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Reply_ShouldUseConfiguredUrl_WhenOverridden()
    {
        // Arrange
        var settings = new ServiceRedirectSettings
        {
            CustomerSupportUrl = "https://support.example.com/help",
            CruisesUrl = "https://cruises.example.com/",
            GroupTravelUrl = "https://groups.example.com/a?x=1&y=2",
            TravelProtectionUrl = "https://protect.example.com/",
            DominicaBeachFinderUrl = "https://finder.example.com/?d=DOM&n=7",
            GroupTravelPhone = "(800) 555-0100"
        };
        var defaults = new ServiceRedirectSettings();

        // Act / Assert
        AssertSwapped(ServiceTopic.CustomerSupport, "https://support.example.com/help", defaults.CustomerSupportUrl);
        AssertSwapped(ServiceTopic.Cruises, "https://cruises.example.com/", defaults.CruisesUrl);
        AssertSwapped(ServiceTopic.GroupBooking, "https://groups.example.com/a?x=1&amp;y=2", defaults.GroupTravelUrl);
        AssertSwapped(ServiceTopic.TravelInsurance, "https://protect.example.com/", defaults.TravelProtectionUrl);
        AssertSwapped(ServiceTopic.Dominica, "https://finder.example.com/?d=DOM&amp;n=7", "https://beachfinder.cheapcaribbean.com/");
        Assert.Contains("(800) 555-0100", ServiceRedirects.Reply(ServiceTopic.GroupBooking, settings));
        Assert.DoesNotContain("915-2322", ServiceRedirects.Reply(ServiceTopic.GroupBooking, settings));

        void AssertSwapped(ServiceTopic topic, string configured, string defaultUrl)
        {
            var reply = ServiceRedirects.Reply(topic, settings);
            Assert.Contains($"href='{configured}'", reply);
            Assert.DoesNotContain(defaultUrl, reply);
        }
    }

    [Theory]
    [InlineData(ServiceTopic.None)]
    [InlineData(ServiceTopic.UnsafeRequest)]
    public void Reply_ShouldThrow_WhenTopicHasNoReply(ServiceTopic topic)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ServiceRedirects.Reply(topic, new ServiceRedirectSettings()));
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
