using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// Spec 0009 sections 4.2 and 4.6: what a tapped chip around the advice means, the style themes, and
/// how a style's theme is owned beside the party's.
/// </summary>
public sealed class DestinationChoicesTests
{
    private static List<FollowupOptions> Offered(params string[] options) =>
        options.Select(option => new FollowupOptions { Question = option }).ToList();

    private static readonly List<FollowupOptions> AdviceOptions =
        Offered("Aruba", "Dominican Republic - Punta Cana", DestinationChoices.HelpMeChoose, DestinationChoices.SeeAll);

    private static readonly List<FollowupOptions> StyleOptions = Offered(DestinationChoices.Styles.ToArray());

    [Fact]
    public void Constants_ShouldMatchTheSpec()
    {
        // Assert
        Assert.Equal("See all 14 destinations", DestinationChoices.SeeAll);
        Assert.Equal("Help me choose", DestinationChoices.HelpMeChoose);
        Assert.Equal("What kind of trip are you dreaming of?", DestinationChoices.StyleQuestion);
        Assert.Equal(
            new[] { "Beach & relax", "Adventure", "Culture & food", "Nightlife", "Romantic getaway", "Not sure yet" },
            DestinationChoices.Styles);
    }

    [Theory]
    [InlineData("Beach & relax", "On the Beach")]
    [InlineData("Culture & food", "Culture")]
    [InlineData("Nightlife", "Nightlife")]
    [InlineData("Romantic getaway", "Romance")]
    [InlineData("Adventure", null)]
    [InlineData("Not sure yet", null)]
    public void ThemeFor_ShouldMapEachStyle(string style, string? theme)
    {
        // Assert
        Assert.Equal(theme, DestinationChoices.ThemeFor(style));
    }

    [Theory]
    [InlineData("Help me choose", DestinationChoices.Kind.HelpMeChoose, null)]
    [InlineData("  help me CHOOSE ", DestinationChoices.Kind.HelpMeChoose, null)]
    [InlineData("See all 14 destinations", DestinationChoices.Kind.SeeAll, null)]
    [InlineData("aruba", DestinationChoices.Kind.Pick, "Aruba")]
    [InlineData("Dominican Republic - Punta Cana", DestinationChoices.Kind.Pick, "Dominican Republic - Punta Cana")]
    [InlineData("Cancun", DestinationChoices.Kind.None, null)]
    [InlineData("Aruba please", DestinationChoices.Kind.None, null)]
    public void Recognise_ShouldReadTheAdviceTurnsChips(string reply, DestinationChoices.Kind kind, string? name)
    {
        // Act
        var choice = DestinationChoices.Recognise(reply, AdviceOptions);

        // Assert
        Assert.Equal(kind, choice.Kind);
        Assert.Equal(name, choice.Name);
    }

    [Theory]
    [InlineData("romantic getaway", "Romantic getaway")]
    [InlineData("Nightlife", "Nightlife")]
    [InlineData("Not sure yet", "Not sure yet")]
    public void Recognise_ShouldReadAStyle_OnlyFromTheStyleList(string reply, string style)
    {
        // Act
        var choice = DestinationChoices.Recognise(reply, StyleOptions);

        // Assert
        Assert.Equal(DestinationChoices.Kind.Style, choice.Kind);
        Assert.Equal(style, choice.Name);
    }

    [Fact]
    public void Recognise_ShouldNotReadNightlifeFromTheThemesList_AsAStyle()
    {
        // Act (AC22's unit half)
        var choice = DestinationChoices.Recognise("Nightlife", Offered(PackageVocabulary.HotelThemes.ToArray()));

        // Assert
        Assert.Equal(DestinationChoices.Kind.None, choice.Kind);
    }

    [Fact]
    public void Recognise_ShouldReadAPick_FromAdviceThatOffersOnlySeeAll()
    {
        // Act (spec 0009 rev 12: advice after the style question has no "Help me choose")
        var choice = DestinationChoices.Recognise("cancun", Offered("Aruba", "Cancun", DestinationChoices.SeeAll));

        // Assert
        Assert.Equal(DestinationChoices.Kind.Pick, choice.Kind);
        Assert.Equal("Cancun", choice.Name);
    }

    [Fact]
    public void Recognise_ShouldReadNothing_WhenTheChipWasNotOffered()
    {
        // Assert
        Assert.Equal(DestinationChoices.Kind.None, DestinationChoices.Recognise("Help me choose", Offered("Cancun", "Aruba")).Kind);
        Assert.Equal(DestinationChoices.Kind.None, DestinationChoices.Recognise("See all 14 destinations", null).Kind);
        Assert.Equal(DestinationChoices.Kind.None, DestinationChoices.Recognise("Aruba", Offered(PackageVocabulary.Destinations.ToArray())).Kind);
        Assert.Equal(DestinationChoices.Kind.None, DestinationChoices.Recognise("", AdviceOptions).Kind);
    }

    // ---- ThemeOwner: a style's theme beside the party's ----

    [Fact]
    public void ApplyTheme_ShouldOwnAStyleTheme_AndReplaceTheOldOne()
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = "Adults Only" };

        // Act
        PackageParty.ApplyTheme(state, "Romance", ThemeOwner.Style);
        PackageParty.ApplyTheme(state, "Nightlife", ThemeOwner.Style);

        // Assert
        Assert.Equal("Adults Only, Nightlife", state.HotelThemes);
        Assert.Equal("Adults Only, Nightlife", state.PackageParameters.HotelThemes);
        Assert.Equal("Nightlife", state.StyleTheme);
        Assert.Null(state.PartyTheme);
    }

    [Fact]
    public void ApplyTheme_ShouldRemoveTheStyleToken_WhenTheStyleHasNoTheme()
    {
        // Arrange
        var state = new PackageConversationState();
        PackageParty.ApplyTheme(state, "Romance", ThemeOwner.Style);

        // Act
        PackageParty.ApplyTheme(state, null, ThemeOwner.Style);

        // Assert
        Assert.Null(state.HotelThemes);
        Assert.Null(state.StyleTheme);
    }

    [Fact]
    public void ApplyTheme_ShouldNeverTakeOverTheOtherOwnersToken()
    {
        // Arrange: the style owns Romance; a couple maps to Romance too.
        var state = new PackageConversationState();
        PackageParty.ApplyTheme(state, "Romance", ThemeOwner.Style);

        // Act
        PackageParty.ApplyTheme(state, "Romance");

        // Assert
        Assert.Equal("Romance", state.HotelThemes);
        Assert.Equal("Romance", state.StyleTheme);
        Assert.Null(state.PartyTheme);

        // And the other way: the party owns Family; a style never takes it.
        var other = new PackageConversationState();
        PackageParty.ApplyTheme(other, "Nightlife");
        PackageParty.ApplyTheme(other, "Nightlife", ThemeOwner.Style);
        Assert.Equal("Nightlife", other.PartyTheme);
        Assert.Null(other.StyleTheme);
        Assert.Equal("Nightlife", other.HotelThemes);
    }

    [Fact]
    public void ApplyTheme_ShouldLeaveTheStyleToken_WhenThePartyReplacesItsOwn()
    {
        // Arrange
        var state = new PackageConversationState();
        PackageParty.ApplyTheme(state, "Nightlife", ThemeOwner.Style);
        PackageParty.ApplyTheme(state, "Family");

        // Act
        PackageParty.ApplyTheme(state, "Romance");

        // Assert
        Assert.Equal("Nightlife, Romance", state.HotelThemes);
        Assert.Equal("Nightlife", state.StyleTheme);
        Assert.Equal("Romance", state.PartyTheme);
    }

    [Fact]
    public void ReleaseGoneTheme_ShouldReleaseTheStyleTheme_OnlyWhenItsTokenIsGone()
    {
        // Arrange
        var state = new PackageConversationState();
        PackageParty.ApplyTheme(state, "Romance", ThemeOwner.Style);

        // Act / Assert: still there.
        PackageParty.ReleaseGoneTheme(state, ThemeOwner.Style);
        Assert.Equal("Romance", state.StyleTheme);

        // Overwritten by a typed theme.
        state.HotelThemes = "Adults Only";
        PackageParty.ReleaseGoneTheme(state);
        Assert.Equal("Romance", state.StyleTheme); // the party release leaves the style alone
        PackageParty.ReleaseGoneTheme(state, ThemeOwner.Style);
        Assert.Null(state.StyleTheme);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("Romance", "Romance", false)]
    [InlineData("Romance", " romance ", false)]
    [InlineData("Romance, Family", "Romance", true)]
    [InlineData("Adults Only", "Romance", true)]
    [InlineData("Adults Only", null, true)]
    public void HasGuestTheme_ShouldIgnoreOnlyTheStyleToken(string? themes, string? styleTheme, bool expected)
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = themes, StyleTheme = styleTheme };

        // Assert
        Assert.Equal(expected, PackageParty.HasGuestTheme(state));
    }
}
