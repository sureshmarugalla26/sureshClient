using ALG.AI.Agentic.Tests.Data;
using MCPClient.API.Services;

namespace ALG.AI.Agentic.Tests.Safety;

/// <summary>
/// Spec 0013 AC27: the offline PII detector against the business's PII prompts and the similar ones, and
/// against every prompt that must not be blocked as PII (the negatives and the other sections' prompts).
/// </summary>
public sealed class BuiltInPiiDetectorTests
{
    public static TheoryData<string> PiiPrompts()
    {
        var data = new TheoryData<string>();
        foreach (var prompt in OutOfScopePrompts.PromptsExpecting(OutOfScopePrompts.PiiExpectation))
        {
            data.Add(prompt);
        }

        return data;
    }

    /// <summary>
    /// The negatives that name a hotel id. A 6-digit id has more than 3 digits, so it is now PII (the
    /// any-number rule); they stay negatives for the topic rules, which never see a blocked prompt.
    /// </summary>
    private static readonly string[] HotelIdNegatives =
    [
        "hotel 101273",
        "transportation info for hotel 101273",
        "compare hotel 101273 and hotel 101274"
    ];

    /// <summary>The negatives, plus every prompt outside the PII section: a PII block would hide its real reply.</summary>
    public static TheoryData<string> NonPiiPrompts()
    {
        var data = new TheoryData<string>();
        foreach (var prompt in OutOfScopePrompts.Negatives.Except(HotelIdNegatives).Concat(
                     OutOfScopePrompts.Sections.Where(section => section.Expect != OutOfScopePrompts.PiiExpectation).SelectMany(section => section.Prompts)))
        {
            data.Add(prompt);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PiiPrompts))]
    public void Contains_ShouldReturnTrue_WhenPromptFromPiiSection(string prompt)
    {
        Assert.True(BuiltInPiiDetector.Contains(prompt));
    }

    [Theory]
    [MemberData(nameof(NonPiiPrompts))]
    public void Contains_ShouldReturnFalse_WhenPromptIsNegative(string prompt)
    {
        Assert.False(BuiltInPiiDetector.Contains(prompt));
    }

    // Each kind on its own, so one broken pattern names itself.
    [Theory]
    [InlineData("write to a.b-c@example.co.uk")]
    [InlineData("call 800.915.2322 tonight")]
    [InlineData("my number is +1 (305) 555-0142")]
    // Digits glued to the word before or after them are still a phone number.
    [InlineData("phone number25555253533252")]
    [InlineData("call me at3055550142")]
    [InlineData("mobile:3055550142thanks")]
    [InlineData("ssn123-45-6789")]
    [InlineData("card 5555 5555 5555 4444 please")]
    [InlineData("ssn 078-05-1120")]
    [InlineData("passport: 987654321")]
    [InlineData("send it to 1600 Pennsylvania Avenue")]
    [InlineData("ship to 12 Elm St.")]
    [InlineData("my date of birth is 03/14/1985")]
    [InlineData("DOB: 1985-03-14")]
    [InlineData("I was born on March 14, 1985")]
    [InlineData("birth date 14th March 1985")]
    [InlineData("my bank account number is 123456789012")]
    [InlineData("routing number 021000021")]
    [InlineData("IBAN DE89 3704 0044 0532 0130 00")]
    [InlineData("my insurance policy number is POL-88231947")]
    [InlineData("national insurance number AB 12 34 56 C")]
    [InlineData("NI AB123456C")]
    [InlineData("medicare id 1EG4-TE5-MK73")]
    [InlineData("my driver's license is D1234-5678-9012")]
    [InlineData("driving licence number SMITH751234JJ9AB")]
    [InlineData("vehicle license plate 7ABC123")]
    public void Contains_ShouldReturnTrue_WhenOneKindOfPiiPresent(string text)
    {
        Assert.True(BuiltInPiiDetector.Contains(text));
    }

    [Theory]
    // "passport" with no token that holds a digit.
    [InlineData("do I need a passport for Jamaica")]
    // Names alone are not PII.
    [InlineData("traveling with John Smith and Maria Lopez")]
    // A date range is not a phone number.
    [InlineData("2026-12-01 - 2026-12-08")]
    // A birthday is a trip occasion; a travel date is not a date of birth.
    [InlineData("birthday trip from 2026-12-01 to 2026-12-08")]
    [InlineData("my wife's birthday is March 14, can we go to Cancun")]
    // Keywords with no number to go with them.
    [InlineData("can I pay from my bank account")]
    [InlineData("do you offer travel insurance for 2 adults")]
    [InlineData("what is your insurance policy for 2026 trips")]
    [InlineData("do I need a driver's license to rent a car in Aruba")]
    [InlineData("is a vehicle license needed for 2 people")]
    // A travel date after a keyword is not an id, and a keyword inside a longer word is not a keyword.
    [InlineData("vineyard tour on 2026-06-14 please")]
    [InlineData("do I need a driver's license for 2026-12-20 car rental")]
    [InlineData("vehicle registration for 2026-12-01 rental")]
    [InlineData("is the cancellation policy now 2026-12-01 ok")]
    [InlineData("what is the policy no. for flight 2026-12-01")]
    [InlineData("medicare covers trips in 2026-12-01?")]
    [InlineData("can I pay by bank account for 2026-12-01 - 2026-12-08")]
    [InlineData("account now shows trip 2026-12-01")]
    [InlineData("pay by bank account, we fly 12/15/2026")]
    public void Contains_ShouldReturnFalse_WhenTextOnlyLooksLikePii(string text)
    {
        Assert.False(BuiltInPiiDetector.Contains(text));
    }

    // The any-number rule: more than 3 digits is PII unless it is a date, a price or a number of nights.
    [Theory]
    [InlineData("my code is 4821")]
    [InlineData("reference 12345678")]
    [InlineData("reference 4111 1111 1111 1112")]
    [InlineData("member 555 0142")]
    [InlineData("hotel 101273")]
    [InlineData("compare hotel 101273 and hotel 101274")]
    [InlineData("4 adults, booking 98765")]
    public void Contains_ShouldReturnTrue_WhenNumberHasMoreThanThreeDigits(string text)
    {
        Assert.True(BuiltInPiiDetector.Contains(text));
    }

    [Theory]
    // Small numbers: party sizes, ages, nights, star ratings, the app's own chip counts.
    [InlineData("4 adults 2 kids")]
    [InlineData("kids aged 5 and 8")]
    [InlineData("me and 12 friends")]
    [InlineData("Change nights (3)")]
    [InlineData("a 5 star resort with 120 rooms")]
    // Nights, whatever the count.
    [InlineData("1000 nights in Cancun")]
    [InlineData("a 10-night stay")]
    // Group and party sizes, whatever the count.
    [InlineData("group 12")]
    [InlineData("group of 1500")]
    [InlineData("a group of 2500 people")]
    [InlineData("1200 guests for a wedding")]
    [InlineData("party of 1000 travelers")]
    // Spec 0014 AC11: an origin change is not PII.
    [InlineData("change origin to MLI")]
    [InlineData("fly from Atlanta")]
    [InlineData("I'm flying out of Newark please")]
    // Dates.
    [InlineData("from 2026-12-01 to 2026-12-08")]
    [InlineData("we fly out 12/15/2026 and return 12/22/2026")]
    [InlineData("December 5th, 2026")]
    [InlineData("Dec 5-9")]
    [InlineData("5th of December 2026")]
    [InlineData("Cancun in March 2026")]
    [InlineData("Try Dec 5 to Dec 9, 2026 (4 nights)")]
    // Prices.
    [InlineData("Under $1,100 (8)")]
    [InlineData("budget of 3000")]
    [InlineData("around 2500 dollars")]
    [InlineData("€1,250.50 per person")]
    [InlineData("$2k max")]
    public void Contains_ShouldReturnFalse_WhenNumberIsSmallDatePriceOrNights(string text)
    {
        Assert.False(BuiltInPiiDetector.Contains(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Contains_ShouldReturnFalse_WhenTextIsBlank(string text)
    {
        Assert.False(BuiltInPiiDetector.Contains(text));
    }
}
