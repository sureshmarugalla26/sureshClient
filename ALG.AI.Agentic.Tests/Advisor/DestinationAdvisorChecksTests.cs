using MCPClient.API.Services.Advisor;

namespace ALG.AI.Agentic.Tests.Advisor;

/// <summary>Spec 0009 AC3, AC4 and AC25: only sold destinations, careful reasons, and an intro a guest may see.</summary>
public sealed class DestinationAdvisorChecksTests
{
    private const string Intro = "A solo escape, great idea! Where are you thinking?";
    private const string Reason = "Easy-going and sunny";

    private static DestinationAdviceReply Reply(string? intro, params (string? Destination, string? Reason)[] picks) => new()
    {
        Intro = intro,
        Picks = picks.Select(p => new DestinationAdviceReplyPick { Destination = p.Destination, Reason = p.Reason }).ToList()
    };

    private static IReadOnlyList<string> Kept(DestinationAdviceReply reply)
    {
        var result = DestinationAdvisorChecks.Check(reply);
        Assert.Null(result.FailedRule);
        return result.Advice!.Picks.Select(p => p.Destination).ToList();
    }

    // ---- AC3 ----

    [Theory]
    [InlineData("punta cana", "Dominican Republic - Punta Cana")]
    [InlineData("Nassau", "Nassau & Paradise Island")]
    [InlineData("St. Maarten", "St. Martin / St. Maarten")]
    [InlineData("aruba", "Aruba")]
    [InlineData(" Jamaica ", "Jamaica - Montego Bay")]
    public void Normalise_ShouldMapANameToItsSoldDestination(string name, string expected)
    {
        // Act
        var destination = DestinationAdvisorChecks.Normalise(name);

        // Assert
        Assert.Equal(expected, destination);
    }

    [Theory]
    [InlineData("Atlantis")]
    [InlineData("Dominican Republic")]
    [InlineData("Costa Rica")]
    [InlineData("St.")]
    [InlineData("")]
    [InlineData(null)]
    public void Normalise_ShouldDropUnsoldOrAmbiguousNames(string? name)
    {
        // Act
        var destination = DestinationAdvisorChecks.Normalise(name);

        // Assert
        Assert.Null(destination);
    }

    [Fact]
    public void Check_ShouldDropUnsoldAndAmbiguousPicks_AndKeepTheNormalisedRest()
    {
        // Arrange
        var reply = Reply(
            Intro,
            ("Atlantis", Reason),
            ("punta cana", Reason),
            ("Dominican Republic", Reason),
            ("Nassau", Reason),
            ("St. Maarten", Reason));

        // Act
        var kept = Kept(reply);

        // Assert
        Assert.Equal(new[] { "Dominican Republic - Punta Cana", "Nassau & Paradise Island", "St. Martin / St. Maarten" }, kept);
    }

    [Theory]
    [InlineData("Usually around 28°C")]
    [InlineData("Packages from $499")]
    [InlineData("Only 3 hours away")]
    [InlineData("Lovely <b>beaches</b>")]
    [InlineData("See www.x for more")]
    [InlineData("Great value, big % savings")]
    [InlineData("Warm days, hot ° nights")]
    [InlineData("Cheap $ deals")]
    [InlineData("A short, easy flight with plenty of sunshine and calm sea views")]
    [InlineData("")]
    public void Check_ShouldDropAPick_WhoseReasonIsNotCareful(string reason)
    {
        // Arrange
        var reply = Reply(Intro, ("Aruba", reason), ("Cancun", Reason), ("Antigua", Reason));

        // Act
        var kept = Kept(reply);

        // Assert
        Assert.Equal(new[] { "Cancun", "Antigua" }, kept);
    }

    [Fact]
    public void Check_ShouldDropADuplicate_EvenWhenWrittenDifferently()
    {
        // Arrange
        var reply = Reply(Intro, ("Punta Cana", Reason), ("Aruba", Reason), ("Dominican Republic - Punta Cana", Reason));

        // Act
        var kept = Kept(reply);

        // Assert
        Assert.Equal(new[] { "Dominican Republic - Punta Cana", "Aruba" }, kept);
    }

    [Fact]
    public void Check_ShouldKeepTheFirstFour_WhenFiveAreValid()
    {
        // Arrange
        var reply = Reply(Intro, ("Aruba", Reason), ("Cancun", Reason), ("Antigua", Reason), ("Curacao", Reason), ("Cozumel", Reason));

        // Act
        var result = DestinationAdvisorChecks.Check(reply);

        // Assert
        Assert.Equal(new[] { "Aruba", "Cancun", "Antigua", "Curacao" }, result.Advice!.Picks.Select(p => p.Destination));
        Assert.Equal(Intro, result.Advice.Intro);
        Assert.All(result.Advice.Picks, p => Assert.Equal(Reason, p.Reason));
    }

    // ---- AC4 ----

    [Fact]
    public void Check_ShouldFailPicks_WhenFewerThanTwoAreLeft()
    {
        // Arrange
        var reply = Reply(Intro, ("Aruba", Reason), ("Atlantis", Reason), ("Cancun", "From $499"));

        // Act
        var result = DestinationAdvisorChecks.Check(reply);

        // Assert
        Assert.Null(result.Advice);
        Assert.Equal("picks", result.FailedRule);
    }

    [Fact]
    public void Check_ShouldPassTwoPicks()
    {
        // Arrange
        var reply = Reply(Intro, ("Aruba", Reason), ("Cancun", Reason));

        // Act
        var kept = Kept(reply);

        // Assert
        Assert.Equal(2, kept.Count);
    }

    [Theory]
    [InlineData("Top 3 picks for you?", "intro-digit")]
    [InlineData("See https://example.com for ideas?", "intro-markup")]
    [InlineData("Some <i>ideas</i>?", "intro-markup")]
    [InlineData("", "intro-json")]
    [InlineData("   ", "intro-json")]
    [InlineData(null, "intro-json")]
    [InlineData("!!!", "intro-question")]
    public void Check_ShouldNameTheIntroRule_WhenTheIntroIsNotOneAGuestMaySee(string? intro, string rule)
    {
        // Arrange
        var reply = Reply(intro, ("Aruba", Reason), ("Cancun", Reason), ("Antigua", Reason));

        // Act
        var result = DestinationAdvisorChecks.Check(reply);

        // Assert
        Assert.Null(result.Advice);
        Assert.Equal(rule, result.FailedRule);
    }

    [Fact]
    public void Check_ShouldFailIntroLength_WhenItIsLongerThanTwoHundredCharacters()
    {
        // Arrange
        var reply = Reply(new string('a', 200) + "?", ("Aruba", Reason), ("Cancun", Reason));

        // Act
        var result = DestinationAdvisorChecks.Check(reply);

        // Assert
        Assert.Equal("intro-length", result.FailedRule);
        Assert.Null(DestinationAdvisorChecks.Check(Reply(new string('a', 199) + "?", ("Aruba", Reason), ("Cancun", Reason))).FailedRule);
    }

    [Fact]
    public void Check_ShouldFailIntroJson_WhenThereIsNoReply()
    {
        // Act
        var result = DestinationAdvisorChecks.Check(null);

        // Assert
        Assert.Equal("intro-json", result.FailedRule);
    }

    // ---- AC25: an intro whose only fault is the missing question is repaired ----

    [Theory]
    [InlineData("Great choice for a romantic trip!", "Great choice for a romantic trip. Where would you like to go?")]
    [InlineData("Lovely.", "Lovely. Where would you like to go?")]
    [InlineData("Lovely", "Lovely. Where would you like to go?")]
    [InlineData("  Here are some ideas.  ", "Here are some ideas. Where would you like to go?")]
    [InlineData("Lovely,", "Lovely. Where would you like to go?")]
    [InlineData("Lovely; ", "Lovely. Where would you like to go?")]
    [InlineData("Lovely:", "Lovely. Where would you like to go?")]
    [InlineData("Lovely -", "Lovely. Where would you like to go?")]
    [InlineData("Lovely!,", "Lovely. Where would you like to go?")]
    public void Check_ShouldRepairAnIntroWithoutAQuestion(string intro, string repaired)
    {
        // Arrange
        var reply = Reply(intro, ("Aruba", Reason), ("Cancun", Reason));

        // Act
        var result = DestinationAdvisorChecks.Check(reply);

        // Assert
        Assert.Null(result.FailedRule);
        Assert.Equal(repaired, result.Advice!.Intro);
        Assert.Equal(new[] { "Aruba", "Cancun" }, result.Advice.Picks.Select(p => p.Destination));
    }

    [Fact]
    public void Check_ShouldLeaveAnIntroThatEndsWithAQuestion()
    {
        // Act
        var result = DestinationAdvisorChecks.Check(Reply(Intro, ("Aruba", Reason), ("Cancun", Reason)));

        // Assert
        Assert.Equal(Intro, result.Advice!.Intro);
    }

    [Fact]
    public void Check_ShouldFailIntroLength_WhenTheRepairedIntroIsLongerThanTwoHundredCharacters()
    {
        // Arrange: 195 characters with no question; repaired it would be 224.
        var reply = Reply(new string('a', 195), ("Aruba", Reason), ("Cancun", Reason));

        // Act
        var result = DestinationAdvisorChecks.Check(reply);

        // Assert
        Assert.Null(result.Advice);
        Assert.Equal("intro-length", result.FailedRule);
    }

    [Fact]
    public void Check_ShouldRepairUpToExactlyTwoHundredCharacters()
    {
        // Arrange: 171 + "." + " Where would you like to go?" (28) = 200.
        var fits = Reply(new string('a', 171), ("Aruba", Reason), ("Cancun", Reason));
        var over = Reply(new string('a', 172), ("Aruba", Reason), ("Cancun", Reason));

        // Act
        var fitted = DestinationAdvisorChecks.Check(fits);
        var overflowed = DestinationAdvisorChecks.Check(over);

        // Assert
        Assert.Equal(200, fitted.Advice!.Intro.Length);
        Assert.Equal("intro-length", overflowed.FailedRule);
    }

    [Theory]
    [InlineData("Try 3 places!", "intro-digit")]
    [InlineData("See www.x for ideas!", "intro-markup")]
    public void Check_ShouldNotRepair_WhenTheQuestionIsNotTheOnlyFault(string intro, string rule)
    {
        // Act
        var result = DestinationAdvisorChecks.Check(Reply(intro, ("Aruba", Reason), ("Cancun", Reason)));

        // Assert
        Assert.Null(result.Advice);
        Assert.Equal(rule, result.FailedRule);
    }
}
