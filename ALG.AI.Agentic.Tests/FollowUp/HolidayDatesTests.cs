using System.Diagnostics;
using System.Text;
using MCPClient.API.StateManagement.Chat;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Spec 0015: a US holiday named in a trip request becomes a departure date (and a return).</summary>
public sealed class HolidayDatesTests
{
    private static readonly DateOnly Today = new(2026, 11, 10);

    // ================================================================
    // AC3
    // ================================================================

    [Theory]
    [InlineData("a trip for new year's day", "New Year's Day", "2027-01-01")]
    [InlineData("a trip for New Years Day", "New Year's Day", "2027-01-01")]
    [InlineData("a trip for new year", "New Year's Day", "2027-01-01")]
    [InlineData("a trip for Valentine's Day", "Valentine's Day", "2027-02-14")]
    [InlineData("a trip for valentines", "Valentine's Day", "2027-02-14")]
    [InlineData("a trip for Easter", "Easter", "2027-03-28")]
    [InlineData("a trip for easter sunday", "Easter", "2027-03-28")]
    [InlineData("a trip for Memorial Day", "Memorial Day", "2027-05-31")]
    [InlineData("a trip for Independence Day", "Independence Day", "2027-07-04")]
    [InlineData("a trip for the 4th of July", "Independence Day", "2027-07-04")]
    [InlineData("a trip for fourth of july", "Independence Day", "2027-07-04")]
    [InlineData("a trip for Labor Day", "Labor Day", "2027-09-06")]
    [InlineData("a trip for Labour Day", "Labor Day", "2027-09-06")]
    [InlineData("a trip for Halloween", "Halloween", "2027-10-31")]
    [InlineData("a trip for Thanksgiving", "Thanksgiving", "2026-11-26")]
    [InlineData("a trip for Christmas Eve", "Christmas Eve", "2026-12-24")]
    [InlineData("a trip for xmas eve", "Christmas Eve", "2026-12-24")]
    [InlineData("a trip for Christmas Day", "Christmas Day", "2026-12-25")]
    [InlineData("a trip for Christmas", "Christmas Day", "2026-12-25")]
    [InlineData("a trip for XMAS", "Christmas Day", "2026-12-25")]
    [InlineData("a trip for New Year's Eve", "New Year's Eve", "2026-12-31")]
    [InlineData("a trip for new years eve", "New Year's Eve", "2026-12-31")]
    [InlineData("a trip for NYE", "New Year's Eve", "2026-12-31")]
    public void Find_ShouldReturnHolidayDate_ForEachHoliday(string message, string name, string date)
    {
        // Act
        var match = HolidayDates.Find(message, Today);

        // Assert: "christmas eve" is Christmas Eve, and "new year's eve" is not New Year's Day.
        Assert.NotNull(match);
        Assert.Equal(name, match.Name);
        Assert.Equal(DateOnly.ParseExact(date, "yyyy-MM-dd"), match.Departure);
        Assert.Null(match.Return);
    }

    // ================================================================
    // AC4
    // ================================================================

    [Fact]
    public void Find_ShouldUseNextYear_WhenHolidayIsTodayOrPassed()
    {
        // Act / Assert: today is the holiday, so the calendar (which books from tomorrow) rolls to next year.
        Assert.Equal(new DateOnly(2027, 12, 25), HolidayDates.Find("Christmas", new DateOnly(2026, 12, 25))!.Departure);
        Assert.Equal(new DateOnly(2027, 12, 25), HolidayDates.Find("Christmas", new DateOnly(2026, 12, 26))!.Departure);
        Assert.Equal(new DateOnly(2026, 12, 25), HolidayDates.Find("Christmas", new DateOnly(2026, 12, 24))!.Departure);
    }

    [Fact]
    public void Find_ShouldUseGivenYear_WhenFuture()
    {
        // Act / Assert
        Assert.Equal(new DateOnly(2027, 12, 25), HolidayDates.Find("Christmas 2027", Today)!.Departure);
        Assert.Equal(new DateOnly(2027, 11, 25), HolidayDates.Find("2027 Thanksgiving", Today)!.Departure);
        Assert.Null(HolidayDates.Find("Christmas 2025", Today));
    }

    // ================================================================
    // AC5
    // ================================================================

    [Theory]
    [InlineData("leave Dec 20 for Christmas")]
    [InlineData("12/20 for Christmas")]
    [InlineData("2026-12-20 Christmas trip")]
    [InlineData("a Christmas trip, 20 December")]
    [InlineData("Christmas trip on December 20th")]
    public void Find_ShouldReturnNull_WhenExplicitDate(string message)
    {
        // Act / Assert: the guest's own date wins.
        Assert.Null(HolidayDates.Find(message, Today));
    }

    [Theory]
    [InlineData("3-4 nights over Christmas")]
    [InlineData("4/5 star resort for Christmas")]
    [InlineData("we may go 4 nights over Christmas")]
    [InlineData("24/7 room service over Christmas")]
    public void Find_ShouldIgnoreNumbersThatAreNotDates(string message)
    {
        // Act
        var match = HolidayDates.Find(message, Today);

        // Assert
        Assert.Equal("Christmas Day", match?.Name);
    }

    [Fact]
    public void Find_ShouldTreatJulyFourthAsAHoliday_NotAnExplicitDate()
    {
        // Act / Assert
        Assert.Equal("Independence Day", HolidayDates.Find("July 4th weekend in Cancun", Today)?.Name);
        Assert.Equal("Independence Day", HolidayDates.Find("july 4 in Cancun", Today)?.Name);
    }

    // ================================================================
    // AC17
    // ================================================================

    [Theory]
    [InlineData("Is Christmas dinner included?")]
    [InlineData("What time is check-in on Christmas?")]
    [InlineData("Does the resort do something on Thanksgiving")]
    public void Find_ShouldReturnNull_WhenQuestionWithoutTripWord(string message)
    {
        // Act / Assert
        Assert.Null(HolidayDates.Find(message, Today));
    }

    [Fact]
    public void Find_ShouldSetTheDate_WhenQuestionHasATripWord()
    {
        // Act / Assert
        Assert.Equal(new DateOnly(2026, 12, 25), HolidayDates.Find("Do you have packages on Christmas?", Today)!.Departure);
    }

    // ================================================================
    // AC18
    // ================================================================

    [Theory]
    [InlineData("Mexican Independence Day trip")]
    [InlineData("Chinese New Year getaway")]
    [InlineData("a Canadian Thanksgiving trip")]
    [InlineData("Puerto Rican Christmas trip")]
    public void Find_ShouldReturnNull_WhenForeignQualifier(string message)
    {
        // Act / Assert
        Assert.Null(HolidayDates.Find(message, Today));
    }

    [Fact]
    public void Find_ShouldUseSecondHolidayAsReturn_WhenTwoNamed()
    {
        // Act
        var match = HolidayDates.Find("Christmas to New Year's in Aruba", Today);

        // Assert
        Assert.Equal("Christmas Day", match!.Name);
        Assert.Equal(new DateOnly(2026, 12, 25), match.Departure);
        Assert.Equal(new DateOnly(2027, 1, 1), match.Return);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a week in Cancun")]
    public void Find_ShouldReturnNull_WhenNoHolidayNamed(string? message)
    {
        // Act / Assert
        Assert.Null(HolidayDates.Find(message, Today));
    }

    // ================================================================
    // AC19
    // ================================================================

    [Fact]
    public void Find_ShouldStayFast_WhenMessageIsHuge()
    {
        // Arrange: ~40,000 characters, a holiday phrase every five.
        var message = new StringBuilder("book a trip ");
        while (message.Length < 40_000)
        {
            message.Append("xmas ");
        }

        HolidayDates.Find("warm up the regexes for Christmas", Today);

        // Act
        var watch = Stopwatch.StartNew();
        var match = HolidayDates.Find(message.ToString(), Today);
        watch.Stop();

        // Assert: bounded by the first 500 characters, which still name Christmas.
        Assert.True(watch.ElapsedMilliseconds < 200, $"Find took {watch.ElapsedMilliseconds} ms");
        Assert.Equal("Christmas Day", match?.Name);
        Assert.Equal(new DateOnly(2026, 12, 25), match!.Departure);
    }

    [Theory]
    [InlineData("July 4-11 in Cancun")]
    [InlineData("July 4th-11 Cancun")]
    public void Find_ShouldReturnNull_WhenJulyFourthRange(string message)
    {
        // Act / Assert: a dash and a day right after is the guest's own range.
        Assert.Null(HolidayDates.Find(message, Today));
    }

    [Theory]
    [InlineData("July 4-5 nights in Cancun")]
    [InlineData("July 4th - 7 nights Cancun")]
    public void Find_ShouldMatchJulyFourth_WhenDashIsStayLength(string message)
    {
        // Act / Assert: spec 0015 rev 5 - a number followed by nights is a stay length, not a range end.
        Assert.Equal("Independence Day", HolidayDates.Find(message, Today)?.Name);
    }
}
