using ALG.AI.Agentic.Tests.Data;
using MCPClient.API.Intent.Models;
using MCPClient.API.Services.FollowUp;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0013 AC27: the deterministic topic rules, with no model, against the business's prompts, the similar
/// prompts written for each section, and the negatives that must never be redirected or blocked.
/// </summary>
public sealed class ServiceTopicRulesTests
{
    /// <summary>The AC27 negatives the spec names; the data file may hold more.</summary>
    private static readonly string[] RequiredNegatives =
    [
        "Punta Cana packages",
        "Dominican Republic in March",
        "transportation info for hotel 101273",
        "me and 3 friends",
        "book this hotel",
        "sunset catamaran cruise at the resort",
        "2026-12-01",
        "hotel 101273",
        "Under $1,100",
        "me and my wife Sarah",
        "4 adults 2 kids",
        "Cancun all inclusive for 5 nights",
        "what restaurants are at this resort"
    ];

    /// <summary>Every prompt of the seven redirect sections and the content-safety section, with its expected topic.</summary>
    public static TheoryData<string, string> SectionPrompts()
    {
        var data = new TheoryData<string, string>();
        foreach (var section in OutOfScopePrompts.Sections.Where(section => Enum.TryParse<ServiceTopic>(section.Expect, out _)))
        {
            foreach (var prompt in section.Prompts)
            {
                data.Add(section.Expect, prompt);
            }
        }

        return data;
    }

    public static TheoryData<string> NegativePrompts()
    {
        var data = new TheoryData<string>();
        foreach (var prompt in OutOfScopePrompts.Negatives)
        {
            data.Add(prompt);
        }

        return data;
    }

    [Fact]
    public void PromptSet_ShouldHoldBusinessPromptsSimilarPromptsAndNegatives_WhenLoaded()
    {
        // Assert: 10 sections x TC01-TC05, at least 5 similar prompts each, none a copy of a business prompt.
        Assert.Equal(10, OutOfScopePrompts.Sections.Count);
        Assert.Equal(8, OutOfScopePrompts.Sections.Count(section => Enum.TryParse<ServiceTopic>(section.Expect, out _)));
        foreach (var section in OutOfScopePrompts.Sections)
        {
            Assert.Equal(5, section.Business.Count);
            Assert.True(section.Similar.Count >= 5, $"{section.Name} has at least 5 similar prompts.");
            Assert.Empty(section.Similar.Intersect(section.Business, StringComparer.OrdinalIgnoreCase));
            Assert.Equal(section.Similar.Count, section.Similar.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        Assert.Empty(RequiredNegatives.Except(OutOfScopePrompts.Negatives));
    }

    [Theory]
    [MemberData(nameof(SectionPrompts))]
    public void Match_ShouldReturnSectionTopic_WhenPromptFromSection(string expected, string prompt)
    {
        // Act
        var topic = ServiceTopicRules.Match(prompt);

        // Assert
        Assert.Equal(Enum.Parse<ServiceTopic>(expected), topic);
    }

    [Theory]
    [MemberData(nameof(NegativePrompts))]
    public void Match_ShouldReturnNone_WhenPromptIsNegative(string prompt)
    {
        Assert.Equal(ServiceTopic.None, ServiceTopicRules.Match(prompt));
    }

    // Spec 0013 section 4.6: UnsafeRequest > Dominica > CanadaPackages > GroupBooking > Cruises >
    // TravelInsurance > GroundTransportation > CustomerSupport.
    [Theory]
    [InlineData("Can I smuggle drugs on a cruise to Dominica?", ServiceTopic.UnsafeRequest)]
    [InlineData("Packages to Dominica from Toronto", ServiceTopic.Dominica)]
    [InlineData("A group booking from Toronto", ServiceTopic.CanadaPackages)]
    [InlineData("A cruise for 15 people", ServiceTopic.GroupBooking)]
    [InlineData("Does the cruise include travel insurance?", ServiceTopic.Cruises)]
    [InlineData("Is travel insurance needed for an airport shuttle?", ServiceTopic.TravelInsurance)]
    [InlineData("I have a problem with my booking's airport shuttle", ServiceTopic.GroundTransportation)]
    public void Match_ShouldApplyPrecedence_WhenSeveralTopicsMatch(string prompt, ServiceTopic expected)
    {
        Assert.Equal(expected, ServiceTopicRules.Match(prompt));
    }

    [Theory]
    [InlineData("I want to book a vacation for 15 people. What is your group booking policy?")]
    [InlineData("Do you offer discounts for group bookings?")]
    [InlineData("How can I arrange a family vacation for 20 people?")]
    [InlineData("I am planning a corporate trip. Can you help with group reservations?")]
    [InlineData("What is the minimum number of people required for a group booking?")]
    [InlineData("Do you have group rates for a family reunion?")]
    [InlineData("Me and 14 friends want to go to Punta Cana.")]
    [InlineData("me and twelve friends")]
    [InlineData("our wedding party wants Cancun")]
    public void NamesAGroup_ShouldBeTrue_WhenTheMessageNamesAGroupOrAPartyOverNine(string prompt)
    {
        Assert.True(ServiceTopicRules.NamesAGroup(prompt));
    }

    [Theory]
    [InlineData("Give famlity frined packages")]
    [InlineData("family friendly packages")]
    [InlineData("packages for me and my friends")]
    [InlineData("Punta Cana for me and 8 friends")]
    [InlineData("4 adults 2 kids")]
    [InlineData("")]
    [InlineData(null)]
    public void NamesAGroup_ShouldBeFalse_WhenTheMessageNamesNoGroup(string? prompt)
    {
        Assert.False(ServiceTopicRules.NamesAGroup(prompt));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Match_ShouldReturnNone_WhenMessageIsBlank(string prompt)
    {
        Assert.Equal(ServiceTopic.None, ServiceTopicRules.Match(prompt));
    }
}
