using MCPClient.API.Models.Chat;
using MCPClient.API.Services.Advisor;
using MCPClient.API.StateManagement.Models;

namespace ALG.AI.Agentic.Tests.Advisor;

/// <summary>Spec 0007 AC22 (and the input AC21 describes): what an advisor reply may say.</summary>
public sealed class PackageAdvisorChecksTests
{
    private static Package Pkg(string only, string price, string? hotelName = null) => new()
    {
        OnlyHotelName = only,
        HotelName = hotelName ?? $"{only} All Inclusive",
        DestinationName = "Cancun",
        PackagePrice = price,
        Nights = "7",
        DepartureDate = "2026-12-05",
        HotelRating = "4.5",
        HotelThemes = "Family, All-Inclusive",
        HotelAmenities = "Pool, Spa, Kids Club, Beachfront, Gym, Bar, Golf"
    };

    // Six shown ("1004.60" shows as $1,005), a cheaper seventh beyond them, and an eighth with two names.
    private static List<Package> Results() =>
    [
        Pkg("Riu Cancun", "1005"),
        Pkg("Grand Oasis", "1004.60"),
        Pkg("Sandos", "1200"),
        Pkg("Secrets", "1300"),
        Pkg("Hyatt Zilara", "1400"),
        Pkg("Iberostar", "1500"),
        Pkg("Bargain Beach", "582"),
        Pkg("Beyond Cove", "1600", "Beyond Cove Cancun"),
        Pkg("Riu Cancun", "1700")
    ];

    private static AdvisorInput Input(List<Package>? results = null) =>
        AdvisorInput.From(results ?? Results(), new PackageConversationState { Destination = "Cancun", Month = "December", Party = Party.Family }, false, "Found 9 packages in Cancun in December, from $582 per person.");

    [Theory]
    [InlineData("Riu Cancun at $1,005 has a kids club.", true)]
    [InlineData("Riu Cancun at $1,005.00 has a kids club.", true)]
    [InlineData("Prices start from $582 per person.", true)]
    [InlineData("Grand Oasis is $1,005 per person.", true)]
    [InlineData("Grand Oasis is $ 1,005 per person.", true)]
    [InlineData("Riu Cancun is a fine family pick.", true)]
    [InlineData("Riu Cancun at $499 is the best value.", false)]
    [InlineData("Riu Cancun, with anything under $1,100, is a fine family pick.", false)]
    [InlineData("Riu Cancun at $1,006 is a fine family pick.", false)]
    [InlineData("Riu Cancun is the **best** family pick.", false)]
    [InlineData("# Riu Cancun is a fine family pick.", false)]
    [InlineData("Riu Cancun | Sandos are fine family picks.", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void Passes_ShouldCheckPlainTextAndPrices(string? reply, bool expected)
    {
        Assert.Equal(expected, PackageAdvisorChecks.Passes(reply, Input()));
    }

    // ---- rev 12: which rule failed ----

    [Theory]
    [InlineData("Riu Cancun at $499 is a steal.", "price")]
    [InlineData("Bargain Beach is lovely for families.", "hotel")]
    [InlineData("", "length")]
    [InlineData(null, "length")]
    [InlineData("Riu Cancun is the **best** pick.", "markup")]
    [InlineData("Riu Cancun, see www.x", "markup")]
    [InlineData("Riu Cancun is a fine family pick.", null)]
    public void FailedRule_ShouldNameTheRuleThatFailed(string? reply, string? rule)
    {
        Assert.Equal(rule, PackageAdvisorChecks.FailedRule(reply, Input()));
    }

    [Fact]
    public void FailedRule_ShouldNameLengthAndWords()
    {
        Assert.Equal("length", PackageAdvisorChecks.FailedRule("Riu " + new string('a', PackageAdvisorChecks.MaxLength), Input()));
        Assert.Equal("words", PackageAdvisorChecks.FailedRule("Riu " + string.Join(' ', Enumerable.Repeat("fun", 70)), Input()));
    }

    // ---- AC34: the guest's own budget is a price the advice may quote ----

    [Fact]
    public void FailedRule_ShouldAllowTheGuestsBudget_AndOnlyThat()
    {
        // Arrange: $1,450 is no package's price, so only the budget can allow it ($1,500 is Iberostar's).
        var input = AdvisorInput.From(Results(), new PackageConversationState { Destination = "Cancun", MaxPrice = "1450" }, false, "Found 9 packages.");

        // Assert
        Assert.Equal("up to $1,450 per person", input.Budget);
        Assert.Null(PackageAdvisorChecks.FailedRule("Riu Cancun is all within your $1,450 budget.", input));
        Assert.Equal("price", PackageAdvisorChecks.FailedRule("Riu Cancun is all within your $1,449 budget.", input));
        Assert.Equal("price", PackageAdvisorChecks.FailedRule("Riu Cancun is all within your $1,450 budget.", Input()));
    }

    [Fact]
    public void From_ShouldCarryBothEndsOfABudgetRange()
    {
        // Act
        var input = AdvisorInput.From(Results(), new PackageConversationState { MinPrice = "1000", MaxPrice = "2000.40" }, false, "Found 9 packages.");

        // Assert
        Assert.Equal(new[] { "$1,000", "$2,000" }, input.BudgetPrices);
        Assert.Null(PackageAdvisorChecks.FailedRule("Riu Cancun fits within $1,000 to $2,000.", input));
    }

    // ---- AC40: the guest's budget only as a budget ----

    private static AdvisorInput BudgetInput() =>
        AdvisorInput.From(Results(), new PackageConversationState { Destination = "Cancun", MaxPrice = "1450" }, false, "Found 9 packages.");

    [Theory]
    [InlineData("Riu Cancun is within your $1,450 budget.", null)]
    [InlineData("Riu Cancun keeps everything under $1,450.", null)]
    [InlineData("Riu Cancun stays up to $1,450 per person.", null)]
    [InlineData("Riu Cancun stays below $1,450.", null)]
    [InlineData("Riu Cancun costs less than $1,450.", null)]
    [InlineData("Riu Cancun fits your budget of $1,450.", null)]
    [InlineData("Riu Cancun fits your max $1,450.", null)]
    [InlineData("Hotel X at $1,450 is lovely.", "price")]
    [InlineData("Riu Cancun is $1,450 and within budget.", "price")] // the budget word after the amount does not count
    [InlineData("Under the palms, Riu Cancun is lovely for families at $1,450.", "price")] // more than three words before
    public void FailedRule_ShouldAllowTheBudgetAmount_OnlyInBudgetPhrasing(string reply, string? rule)
    {
        Assert.Equal(rule, PackageAdvisorChecks.FailedRule(reply, BudgetInput()));
    }

    [Fact]
    public void FailedRule_ShouldAllowAListedPrice_WithoutBudgetPhrasing_EvenWhenItEqualsTheBudget()
    {
        // Arrange: $1,500 is Iberostar's listed price and also the budget.
        var input = AdvisorInput.From(Results(), new PackageConversationState { MaxPrice = "1500" }, false, "Found 9 packages.");

        // Assert
        Assert.Null(PackageAdvisorChecks.FailedRule("Iberostar at $1,500 suits families.", input));
    }

    // ---- AC41: a regex timeout is a failed hotel check, never an exception ----

    [Fact]
    public void FailedRule_ShouldBeHotel_WhenMatchingTimesOut()
    {
        // Arrange: a name matcher that times out, as a pathological reply could make the real one do.
        static bool TimesOut(string reply, string name) =>
            throw new System.Text.RegularExpressions.RegexMatchTimeoutException(reply, name, TimeSpan.FromMilliseconds(100));

        // Act
        var rule = PackageAdvisorChecks.FailedRule("Riu Cancun is a fine family pick.", Input(), TimesOut);

        // Assert
        Assert.Equal("hotel", rule);
    }

    // ---- AC35: hotel names as whole words, and not when part of a shown name ----

    private static AdvisorInput NamesInput()
    {
        var shown = new[] { "Riu Palace Peninsula", "Grand Oasis", "Sandos", "Secrets", "Iberostar", "Dreams" };
        var beyond = new[] { "Riu Palace", "Hyatt Zilara", "Zilara" };
        var packages = shown.Concat(beyond).Select(name => Pkg(name, "1200", name)).ToList();

        return AdvisorInput.From(packages, new PackageConversationState(), false, "Found 9 packages.");
    }

    [Theory]
    [InlineData("Riu Palace Peninsula is lovely for families.", null)] // "Riu Palace" (unshown) is inside a shown name
    [InlineData("Hyatt Zilara is lovely for families.", "hotel")]
    [InlineData("hyatt zilara is lovely for families.", "hotel")]
    [InlineData("Zilara is lovely for families.", "hotel")]
    [InlineData("Grand Oasis has a Zilarafun pool.", null)] // "Zilara" inside another word
    [InlineData("Grand Oasis beats the Riu Palace.", null)] // "Riu Palace" is part of a shown name, never flagged
    public void FailedRule_ShouldMatchUnshownHotelsAsWholeWords(string reply, string? rule)
    {
        Assert.Equal(rule, PackageAdvisorChecks.FailedRule(reply, NamesInput()));
    }

    // ---- AC33 ----

    [Theory]
    [InlineData("Riu Cancun is a fine pick, <a href=\"https://x\">book</a>.")]
    [InlineData("Riu Cancun is a fine pick > the rest.")]
    [InlineData("Riu Cancun is a fine pick: https://x")]
    [InlineData("Riu Cancun is a fine pick: HTTP://x")]
    [InlineData("Riu Cancun is a fine pick, see www.x")]
    [InlineData("Riu Cancun is a fine pick, see WWW.X")]
    public void Passes_ShouldRejectMarkupAndLinks(string reply)
    {
        Assert.False(PackageAdvisorChecks.Passes(reply, Input()));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(70, true)]
    [InlineData(71, false)]
    public void Passes_ShouldAllowAtMostSeventyWords(int words, bool expected)
    {
        // Arrange
        var reply = "Riu " + string.Join(' ', Enumerable.Repeat("fun", words - 1));

        // Assert
        Assert.Equal(expected, PackageAdvisorChecks.Passes(reply, Input()));
    }

    [Fact]
    public void FailedRule_ShouldAllowSixHundredCharacters_AndRejectSixHundredAndOne_InFewWords()
    {
        // Arrange: two words, so only the character limit (the literal 600 of AC22) decides.
        var atLimit = "Riu " + new string('a', 596);
        var over = atLimit + "a";

        // Assert
        Assert.Equal(600, atLimit.Length);
        Assert.Null(PackageAdvisorChecks.FailedRule(atLimit, Input()));
        Assert.Equal("length", PackageAdvisorChecks.FailedRule(over, Input()));
    }

    [Fact]
    public void Passes_ShouldRejectMoreThanSixHundredCharacters()
    {
        // Arrange
        var atLimit = "Riu Cancun is a fine family pick. " + new string('a', PackageAdvisorChecks.MaxLength - 34);
        var over = atLimit + "a";

        // Assert
        Assert.Equal(PackageAdvisorChecks.MaxLength, atLimit.Length);
        Assert.True(PackageAdvisorChecks.Passes(atLimit, Input()));
        Assert.False(PackageAdvisorChecks.Passes(over, Input()));
    }

    [Fact]
    public void Passes_ShouldAllowAHotelShownAmongTheSixAndAgainBeyondThem()
    {
        // Riu Cancun is the first result and the ninth.
        Assert.True(PackageAdvisorChecks.Passes("Riu Cancun is lovely for families.", Input()));
    }

    [Theory]
    [InlineData("Bargain Beach is lovely for families.")] // beyond the six, by OnlyHotelName
    [InlineData("bargain beach is lovely for families.")] // case-insensitive
    [InlineData("Beyond Cove is lovely for families.")] // by OnlyHotelName
    [InlineData("Beyond Cove Cancun is lovely for families.")] // by HotelName
    public void Passes_ShouldRejectAHotelOnlyBeyondTheSix(string reply)
    {
        Assert.False(PackageAdvisorChecks.Passes(reply, Input()));
    }

    [Fact]
    public void From_ShouldShowAWholeDollarPrice_AndQuoteItBack()
    {
        // Arrange
        var input = Input();

        // Assert: "1004.60" is shown as "$1,005", and advice quoting that passes.
        Assert.Equal("$1,005", input.Packages[1].PricePerPerson);
        Assert.True(PackageAdvisorChecks.Passes("Grand Oasis at $1,005 suits families.", input));
        Assert.Equal("$582", input.CheapestPrice);
    }

    [Fact]
    public void From_ShouldGiveSixFacts_WithTheTripAndTheParty()
    {
        // Act
        var input = Input();

        // Assert
        Assert.Equal(6, input.Packages.Count);
        Assert.Equal("Cancun", input.Destination);
        Assert.Equal("December", input.When);
        Assert.Equal("a family with kids", input.Party);
        Assert.False(input.FellBack);
        Assert.StartsWith("Found 9 packages", input.Summary);
        Assert.Equal("Riu Cancun", input.Packages[0].Hotel);
        Assert.Equal(5, input.Packages[0].Amenities.Count);
        Assert.DoesNotContain(input.Packages, p => p.Hotel == "Bargain Beach");
        Assert.Contains("Bargain Beach", input.UnshownHotelNames);
        Assert.Contains("Beyond Cove Cancun", input.UnshownHotelNames);
        Assert.DoesNotContain("Riu Cancun", input.UnshownHotelNames);
    }

    [Fact]
    public void From_ShouldGiveOneFactPerPackage_WhenThereAreFewerThanSix()
    {
        // Act
        var input = Input(Results().Take(2).ToList());

        // Assert
        Assert.Equal(2, input.Packages.Count);
        Assert.Empty(input.UnshownHotelNames);
    }

    [Fact]
    public void From_ShouldCarryFellBackAndLeavePartyOut_WhenNoneIsKnown()
    {
        // Act
        var input = AdvisorInput.From(Results(), new PackageConversationState { HotelThemes = "Romance" }, true, "Found 9 packages.");

        // Assert
        Assert.True(input.FellBack);
        Assert.Null(input.Party);
        Assert.Equal("Romance", input.Themes);
    }

    [Fact]
    public void Facts_ShouldHoldTheSixResortsAndNotTheOthers()
    {
        // Act
        var facts = PackageAdvisorPrompt.Facts(Input());

        // Assert
        Assert.Contains("a family with kids", facts);
        Assert.Contains("Riu Cancun", facts);
        Assert.Contains("$1,005", facts);
        Assert.DoesNotContain("Bargain Beach", facts);
        Assert.DoesNotContain("Beyond Cove", facts);
    }
}
