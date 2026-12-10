using System.Globalization;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Services;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>
/// The deterministic reading of typed travel dates: explicit formats only, day first for hyphens,
/// a question for slashes that read both ways, and nothing read from prices, ratings, nights,
/// phone numbers or dates given as past experience. Today is 2026-11-19 throughout.
/// </summary>
public sealed class PackagePromptDatesTests
{
    private static readonly DateOnly Today = new(2026, 11, 19);

    private static DateOnly D(string iso) => DateOnly.Parse(iso, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("Show me Cancun packages for 12-12-25", "2025-12-12")]        // DD-MM-YY
    [InlineData("Cancun 10-03-25", "2025-03-10")]
    [InlineData("Cancun 25-12-26", "2026-12-25")]
    [InlineData("Cancun 12-12-2025", "2025-12-12")]                            // DD-MM-YYYY
    [InlineData("Cancun 10-03-2025", "2025-03-10")]
    [InlineData("Cancun 12-25-26", "2026-12-25")]                              // day first is no date: month first
    [InlineData("Cancun 12/12/2025", "2025-12-12")]                            // reads the same both ways
    [InlineData("Cancun 25/12/26", "2026-12-25")]                              // only one way is a date
    [InlineData("Cancun 12/25/2026", "2026-12-25")]
    [InlineData("Cancun 2026-10-01", "2026-10-01")]                            // ISO
    [InlineData("Cancun October 1, 2026", "2026-10-01")]
    [InlineData("Cancun Oct 1 2026", "2026-10-01")]
    [InlineData("Cancun 1 October 2026", "2026-10-01")]
    [InlineData("Cancun 1st December 2025", "2025-12-01")]
    [InlineData("Cancun on the 1st of December, 2025", "2025-12-01")]
    public void Read_ShouldReadEachSupportedFormat(string prompt, string expected)
    {
        var reading = PackagePromptDates.Read(prompt, Today);

        Assert.Equal([D(expected)], reading.Dates);
        Assert.Empty(reading.Ambiguous);
        Assert.False(reading.Unreadable);
    }

    [Theory]
    [InlineData("Cancun from 2026-10-01 to 2026-10-05", "2026-10-01", "2026-10-05")]
    [InlineData("Cancun 01-12-26 to 05-12-26", "2026-12-01", "2026-12-05")]
    [InlineData("packages from October 1, 2026 to October 5, 2026", "2026-10-01", "2026-10-05")]
    [InlineData("Change dates (Oct 22 to Oct 29, 2026)", "2026-10-22", "2026-10-29")]   // one year for both ends
    [InlineData("Try Dec 5 to Dec 9, 2026 (4 nights)", "2026-12-05", "2026-12-09")]
    [InlineData("Cancun October 1–5, 2026", "2026-10-01", "2026-10-05")]
    [InlineData("Cancun Dec 30 - Jan 2, 2027", "2026-12-30", "2027-01-02")]
    [InlineData("Cancun 1 to 5 October 2026", "2026-10-01", "2026-10-05")]
    [InlineData("Cancun 30 Dec - 2 Jan 2027", "2026-12-30", "2027-01-02")]
    public void Read_ShouldReadARange_AsDepartureAndReturn(string prompt, string departure, string returnDate)
    {
        var reading = PackagePromptDates.Read(prompt, Today);

        Assert.Equal(D(departure), reading.Departure);
        Assert.Equal(D(returnDate), reading.Return);
    }

    [Theory]
    [InlineData("Cancun December 2025", "2025-12-01")]
    [InlineData("Cancun November 2026", "2026-11-01")]
    [InlineData("Cancun December 2026", "2026-12-01")]
    [InlineData("Cancun next December", "2026-12-01")]   // the first one after this month
    [InlineData("Cancun last December", "2025-12-01")]   // the latest one before this month
    [InlineData("Cancun October last year", "2025-10-01")]
    [InlineData("Cancun this November", "2026-11-01")]
    [InlineData("Cancun December next year", "2027-12-01")]
    [InlineData("Cancun next October", "2027-10-01")]
    public void Read_ShouldReadMonths_WrittenWithAYearOrRelatively(string prompt, string expected)
    {
        var reading = PackagePromptDates.Read(prompt, Today);

        Assert.Equal([D(expected)], reading.Months);
        Assert.Empty(reading.Dates);
    }

    [Theory]
    [InlineData("Cancun 03/04/2026", "2026-03-04", "2026-04-03")]
    [InlineData("Cancun 10/03/25", "2025-10-03", "2025-03-10")]
    public void Read_ShouldNotGuess_WhenASlashDateReadsBothWays(string prompt, string first, string second)
    {
        var reading = PackagePromptDates.Read(prompt, Today);

        Assert.Equal([D(first), D(second)], reading.Ambiguous);
        Assert.Empty(reading.Dates);
    }

    [Theory]
    [InlineData("Cancun 31-02-2026")]
    [InlineData("Cancun 2026-13-01")]
    [InlineData("Cancun 31/31/2026")]
    public void Read_ShouldFlagADateThatIsNoDate(string prompt)
    {
        Assert.True(PackagePromptDates.Read(prompt, Today).Unreadable);
    }

    [Theory]
    [InlineData("Cancun for 2 adults, 5 nights, under $2,500, 4.5 star, call 555-123-4567")]
    [InlineData("Cancun budget $1200-1500 for 3-4 nights, 2 rooms")]
    [InlineData("Cancun ref 2026-1234-5678 or 123-45-6789")]
    [InlineData("Cancun under $2025 in December")]
    [InlineData("Cancun 4.12-12-25")]
    public void Read_ShouldNotReadUnrelatedNumbersAsDates(string prompt)
    {
        var reading = PackagePromptDates.Read(prompt, Today);

        Assert.Empty(reading.Dates);
        Assert.Empty(reading.Months);
        Assert.Empty(reading.Ambiguous);
        Assert.False(reading.Unreadable);
    }

    [Theory]
    [InlineData("We went to Cancun on 12-12-2025 and loved it, show me packages for 25-12-26", "2025-12-12", "2026-12-25")]
    [InlineData("We visited in December 2025, now find Cancun for 25-12-26", "2025-12-01", "2026-12-25")]
    [InlineData("Our trip on 12-12-2025 was great. Cancun 25-12-26 please", "2025-12-12", "2026-12-25")]
    [InlineData("Use a date format like e.g. 01-01-2025; I want Cancun on 25-12-26", "2025-01-01", "2026-12-25")]
    public void Read_ShouldSetAsideDatesGivenAsPastExperienceOrExamples(string prompt, string historical, string trip)
    {
        var reading = PackagePromptDates.Read(prompt, Today);

        Assert.Contains(D(historical), reading.Historical);
        Assert.Equal([D(trip)], reading.Dates);
    }

    [Fact]
    public void Read_ShouldKeepTheTrip_WhenTheGuestSaysTheyWereHopingForIt()
    {
        Assert.Equal([D("2026-12-25")], PackagePromptDates.Read("I was hoping for Cancun on 25-12-26", Today).Dates);
    }

    // ---------------------------------------------------------------- Apply: typed over extracted

    [Theory]
    // model read | typed | expected departure, return
    [InlineData(null, null, "Cancun 12-12-25", "2025-12-12", null)]                                // missed
    [InlineData("2026-12-12", null, "Cancun 12-12-25", "2025-12-12", null)]                        // misread year
    [InlineData("2025-10-03", null, "Cancun 10-03-25", "2025-03-10", null)]                        // misread order
    [InlineData("2026-12-25", "2026-12-30", "Cancun 25-12-26 for 5 nights", "2026-12-25", "2026-12-30")] // consistent: kept whole
    [InlineData("2026-12-01", "2026-12-05", "Cancun for 2 adults under $2500", "2026-12-01", "2026-12-05")] // nothing typed: kept
    public void Apply_ShouldLetTheTypedDateDecide_WhenTheModelMissedOrMisreadIt(
        string? departure, string? returnDate, string prompt, string expectedDeparture, string? expectedReturn)
    {
        var current = new PackageExtractionResult { DepartureDate = departure, ReturnDate = returnDate };

        var ask = PackagePromptDates.Apply(PackagePromptDates.Read(prompt, Today), current, Today, out var clarification);

        Assert.False(ask);
        Assert.Null(clarification);
        Assert.Equal(expectedDeparture, current.DepartureDate);
        Assert.Equal(expectedReturn, current.ReturnDate);
    }

    [Fact]
    public void Apply_ShouldAsk_WhenASlashDateReadsBothWays()
    {
        var current = new PackageExtractionResult { DepartureDate = "2026-03-04" };

        var ask = PackagePromptDates.Apply(PackagePromptDates.Read("Cancun 03/04/2027", Today), current, Today, out var clarification);

        Assert.True(ask);
        Assert.Equal("Which date did you mean: March 4, 2027 or April 3, 2027?", clarification);
        Assert.Null(current.DepartureDate);
    }

    [Fact]
    public void Apply_ShouldDropADateTheModelTookFromPastExperience()
    {
        var current = new PackageExtractionResult { DepartureDate = "2025-12-12" };

        var ask = PackagePromptDates.Apply(PackagePromptDates.Read("We went on 12-12-2025 and loved Cancun", Today), current, Today, out _);

        Assert.False(ask);
        Assert.Null(current.DepartureDate);
    }

    [Theory]
    [InlineData("Cancun December 2026", "December")]   // missed: its next occurrence, so kept
    [InlineData("Cancun next December", "December")]
    [InlineData("Cancun December 2027", null)]          // a month search would find December 2026: not set
    public void Apply_ShouldFillAMissedMonth_OnlyWhenAMonthSearchFindsIt(string prompt, string? expected)
    {
        var current = new PackageExtractionResult();

        PackagePromptDates.Apply(PackagePromptDates.Read(prompt, Today), current, Today, out _);

        Assert.Equal(expected, current.Month);
    }
}
