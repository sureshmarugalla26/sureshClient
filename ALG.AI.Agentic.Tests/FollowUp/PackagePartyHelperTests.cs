using MCPClient.API.Services.FollowUp;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Spec 0007 sections 4.1, 4.2 and 4.5: the pure party rules.</summary>
public sealed class PackagePartyHelperTests
{
    [Theory]
    [InlineData("Just the two of us", Party.Couple, null, false)]
    [InlineData("family with kids", Party.Family, null, false)]
    [InlineData("  Group of friends ", Party.Friends, null, false)]
    [InlineData("Honeymoon or anniversary", Party.Couple, Occasion.Anniversary, false)]
    [InlineData("Travelling solo", Party.Solo, null, false)]
    [InlineData("Skip, show me everything", null, null, true)]
    public void ChipAnswer_ShouldMapEachOfTheSixChips(string reply, Party? party, Occasion? occasion, bool skipped)
    {
        // Act
        var answer = PackageParty.ChipAnswer(reply);

        // Assert
        Assert.Equal((party, occasion, skipped), answer!.Value);
    }

    [Theory]
    [InlineData("December 2026")]
    [InlineData("")]
    [InlineData(null)]
    public void ChipAnswer_ShouldBeNull_WhenTheReplyIsNotAChip(string? reply)
    {
        Assert.Null(PackageParty.ChipAnswer(reply));
    }

    [Fact]
    public void WasAsked_ShouldBeTrue_OnlyForTheSixOptionsInOrder()
    {
        // Arrange
        List<FollowupOptions> Options(IEnumerable<string> texts) => texts.Select(t => new FollowupOptions { Question = t }).ToList();

        // Assert
        Assert.True(PackageParty.WasAsked(Options(PackageParty.Options)));
        Assert.True(PackageParty.WasAsked(Options(PackageParty.Options.Select(o => o.ToUpperInvariant()))));
        Assert.False(PackageParty.WasAsked(Options(PackageParty.Options.Reverse())));
        Assert.False(PackageParty.WasAsked(Options(PackageParty.Options.Take(5))));
        Assert.False(PackageParty.WasAsked([]));
        Assert.False(PackageParty.WasAsked(null));
    }

    [Theory]
    [InlineData(Party.Couple, null, "Romance")]
    [InlineData(Party.Family, null, "Family")]
    [InlineData(Party.Friends, null, "Nightlife")]
    [InlineData(Party.Solo, null, null)]
    [InlineData(Party.Family, Occasion.Honeymoon, "Romance")]
    [InlineData(null, Occasion.Anniversary, "Romance")]
    [InlineData(Party.Friends, Occasion.Wedding, "Wedding")]
    [InlineData(Party.Family, Occasion.Birthday, "Family")]
    [InlineData(null, Occasion.Birthday, null)]
    [InlineData(null, null, null)]
    public void ThemeFor_ShouldPutTheOccasionFirst(Party? party, Occasion? occasion, string? theme)
    {
        Assert.Equal(theme, PackageParty.ThemeFor(party, occasion));
    }

    [Fact]
    public void Describe_ShouldNameThePartyInWords()
    {
        Assert.Equal("a family with kids", PackageParty.Describe(Party.Family, null));
        Assert.Equal("a couple on their honeymoon", PackageParty.Describe(null, Occasion.Honeymoon));
        Assert.Equal("a couple celebrating a special occasion", PackageParty.Describe(Party.Couple, Occasion.Anniversary));
        Assert.Equal("a group of friends celebrating a birthday", PackageParty.Describe(Party.Friends, Occasion.Birthday));
        Assert.Equal("a traveller planning a wedding", PackageParty.Describe(null, Occasion.Wedding));
        Assert.Null(PackageParty.Describe(null, null));
    }

    [Theory]
    [InlineData("Family", "Family", Party.Friends, "Nightlife", "Nightlife")]
    [InlineData("Adults Only", null, Party.Couple, "Adults Only, Romance", "Romance")]
    [InlineData("Family, Spa", "Family", Party.Solo, "Spa", null)]
    [InlineData("Romance", null, Party.Couple, "Romance", null)]
    [InlineData(null, null, Party.Family, "Family", "Family")]
    [InlineData("  family ,Spa ", "Family", Party.Family, "Spa, Family", "Family")]
    public void ApplyTheme_ShouldReplaceOnlyThePartysOwnTheme(string? themes, string? owned, Party party, string? expected, string? expectedOwned)
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = themes, PartyTheme = owned };
        state.PackageParameters.HotelThemes = themes;

        // Act
        PackageParty.ApplyTheme(state, PackageParty.ThemeFor(party, null));

        // Assert
        Assert.Equal(expected, state.HotelThemes);
        Assert.Equal(expected, state.PackageParameters.HotelThemes);
        Assert.Equal(expectedOwned, state.PartyTheme);
    }

    [Fact]
    public void ApplyTheme_ShouldLeaveNullThemes_WhenThePartysThemeWasTheOnlyOne()
    {
        // Arrange
        var state = new PackageConversationState { HotelThemes = "Family", PartyTheme = "Family" };

        // Act
        PackageParty.ApplyTheme(state, null);

        // Assert
        Assert.Null(state.HotelThemes);
        Assert.Null(state.PartyTheme);
    }

    [Fact]
    public void ReleaseGoneTheme_ShouldClearOwnership_OnlyWhenTheTokenIsGone()
    {
        // Arrange
        var kept = new PackageConversationState { HotelThemes = "Spa, Family", PartyTheme = "Family" };
        var gone = new PackageConversationState { HotelThemes = "Spa", PartyTheme = "Family" };

        // Act
        PackageParty.ReleaseGoneTheme(kept);
        PackageParty.ReleaseGoneTheme(gone);

        // Assert
        Assert.Equal("Family", kept.PartyTheme);
        Assert.Null(gone.PartyTheme);
    }

    [Theory]
    [InlineData("honeymoon", "Golf", "Golf")]
    [InlineData("honeymoon, spa", "Golf", "Spa")]
    [InlineData("beachfront", null, null)]
    public void KnownThemesOrPrevious_ShouldKeepKnownThemes_OrRestoreThePrevious(string extracted, string? previous, string? expected)
    {
        Assert.Equal(expected, PackageParty.KnownThemesOrPrevious(extracted, previous));
    }

    [Theory]
    [InlineData(Party.Couple, null, "Couple;none")]
    [InlineData(Party.Family, Occasion.Birthday, "Family;Birthday")]
    [InlineData(null, Occasion.Wedding, "none;Wedding")]
    [InlineData(null, null, "none;none")]
    public void DiagnosticLabel_ShouldNameThePartyAndOccasion(Party? party, Occasion? occasion, string expected)
    {
        Assert.Equal(expected, PackageParty.DiagnosticLabel(party, occasion));
    }

    [Theory]
    [InlineData("Who is coming?", "Who is coming?")]
    [InlineData("  Who is coming?  ", "Who is coming?")]
    [InlineData("Who is coming", null)]
    [InlineData("Who is <i>coming</i>?", null)]
    [InlineData("Who is coming? www.x?", null)]
    [InlineData("Who is coming? http://x?", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void CleanQuestion_ShouldAcceptOnlyAQuestion(string? question, string? expected)
    {
        Assert.Equal(expected, PackageParty.CleanQuestion(question));
    }
}
