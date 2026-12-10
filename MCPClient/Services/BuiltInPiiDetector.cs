using System.Text.RegularExpressions;

namespace MCPClient.API.Services;

/// <summary>
/// Spec 0013 section 4.6: the offline PII check that runs before Azure AI Language. It finds an email
/// address, a phone number, a card number that passes Luhn, a US SSN, a passport number, a street
/// address, a date of birth, a bank account number or IBAN, an insurance number and a driver's or vehicle
/// licence number; the last four only after their keyword. Names alone are not PII, and travel dates, hotel ids, prices and party descriptions must never
/// match (the AC27 negatives). Pure; it never logs, so no text can leak from here.
/// </summary>
public static class BuiltInPiiDetector
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex Email = Rule(@"\b[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}\b");

    /// <summary>3-2-4 digits; its edges stop only at digits, so "ssn123-45-6789" still counts.</summary>
    private static readonly Regex Ssn = Rule(@"(?<!\d)\d{3}-\d{2}-\d{4}(?!\d)");

    /// <summary>"passport" followed within 20 characters by a 6-9 character token that holds a digit.</summary>
    private static readonly Regex Passport = Rule(@"\bpassport\b.{0,20}?\b(?=[a-z]*\d)[a-z0-9]{6,9}\b");

    /// <summary>A full calendar date: 1985-03-14, 14/03/1985, March 14, 1985 or 14th March 1985.</summary>
    private const string FullDate =
        @"(?:\d{1,4}[-./]\d{1,2}[-./]\d{2,4}"
        + @"|(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s+\d{1,2}(?:st|nd|rd|th)?,?\s+\d{4}"
        + @"|\d{1,2}(?:st|nd|rd|th)?\s+(?:of\s+)?(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?,?\s+\d{4})";

    /// <summary>Not at a calendar date (2026-12-01, 12/01/2026): a travel date is never an account or id number.</summary>
    private const string NotDate = @"(?!\d{1,4}[-./]\d{1,2}[-./]\d{2,4}(?![\w-]))";

    /// <summary>A single 5-20 character id token (letters, digits, dashes) that holds at least 4 digits and is not a date.</summary>
    private const string IdToken = @"(?<![\w-])" + NotDate + @"(?=(?:[a-z-]*\d){4})[a-z0-9][a-z0-9-]{4,19}(?![\w-])";

    /// <summary>Ends a keyword: "vin" is not "vineyard", and "no" is not "now".</summary>
    private const string KeywordEnd = @"(?![a-z])";

    /// <summary>
    /// A birth keyword followed within 20 characters by a full date. A date alone is a travel date, and
    /// "birthday" alone is a trip occasion, so neither matches.
    /// </summary>
    private static readonly Regex DateOfBirth = Rule(
        @"\b(?:dob|d\.o\.b|date\s+of\s+birth|birth\s*date|born\s+on)\b.{0,20}?" + FullDate);

    /// <summary>
    /// A bank keyword followed within 20 characters by 6-17 digits (single spaces or dashes allowed) or an
    /// IBAN. "Pay from my bank account" has no number, so it does not match.
    /// </summary>
    private static readonly Regex BankAccount = Rule(
        @"\b(?:bank\s+account|account\s+(?:number|num|no\.?|#)|acct|routing\s+(?:number|num|no\.?|#)|iban|sort\s+code)" + KeywordEnd
        + @".{0,20}?(?<![\w-])" + NotDate + @"(?:\d(?:[\s-]?\d){5,16}|[a-z]{2}\d{2}(?:\s?[a-z0-9]){10,30})(?![\w-])");

    /// <summary>
    /// An insurance-number keyword followed within 20 characters by an id token, or a UK National Insurance
    /// number on its own. "Travel insurance" alone is a service topic, not PII.
    /// </summary>
    private static readonly Regex InsuranceNumber = Rule(
        @"\b(?:insurance\s+(?:policy\s+)?(?:number|num|no\.?|#|id)|policy\s+(?:number|num|no\.?|#)|national\s+insurance|ni\s+number|medicare|member\s+id)" + KeywordEnd
        + @".{0,20}?(?:" + IdToken + @"|\b[a-ceghj-pr-tw-z]{2}(?:\s\d{2}){3}\s[a-d]\b)"
        + @"|\b[a-ceghj-pr-tw-z]{2}\d{6}[a-d]\b");

    /// <summary>
    /// A driver's or vehicle licence keyword followed within 20 characters by an id token. "Do I need a
    /// driver's license" has no id, so it does not match.
    /// </summary>
    private static readonly Regex DriversLicense = Rule(
        @"\b(?:driver'?s?\s+licen[cs]e|driving\s+licen[cs]e|licen[cs]e\s+(?:number|num|no\.?|#|plate)|dl\s*(?:number|num|no\.?|#)|vehicle\s+(?:licen[cs]e|registration|plate)|plate\s+(?:number|no\.?|#)|number\s+plate|vin)" + KeywordEnd
        + @".{0,20}?" + IdToken);

    /// <summary>
    /// 1-6 digits, 1-3 words, then a street suffix. The words exclude connectives and trip words, so
    /// "5 nights by the way" or "7 nights St Lucia" is not an address.
    /// </summary>
    private static readonly Regex StreetAddress = Rule(
        @"\b\d{1,6}\s+(?:(?!(?:the|a|an|by|on|in|at|of|for|and|to|my|our|your|per|or|with|from|this|that|nights?|days?|weeks?|adults?|kids?|children|guests?|people|rooms?|stars?)\b)[a-z][a-z'.]*\s+){1,3}"
        + @"(?:street|st|avenue|ave|road|rd|boulevard|blvd|lane|ln|drive|dr|court|ct|way|place|pl)\b"
        + @"(?!\.?\s*(?:lucia|kitts|thomas|maarten|martin|croix|john|barts?|barth|vincent)\b)");

    /// <summary>
    /// A run of digits joined by phone separators, with an optional leading +; its digits are counted after.
    /// Its edges stop only at digits, so a number glued to a word ("phone number3055550142") still counts.
    /// </summary>
    private static readonly Regex PhoneCandidate = Rule(@"(?<![\d+])\+?[\d(][\d\s.()-]*\d(?!\d)");

    /// <summary>A run of digits joined by spaces or dashes; a card number when 13-19 digits pass Luhn.</summary>
    private static readonly Regex CardCandidate = Rule(@"(?<!\d)\d[\d -]*\d(?!\d)");

    /// <summary>A calendar date inside a candidate: 2026-12-01 or 12-01-2026 (any of - . /).</summary>
    private static readonly Regex Date = Rule(@"\b\d{4}[-./]\d{1,2}[-./]\d{1,2}\b|\b\d{1,2}[-./]\d{1,2}[-./]\d{2,4}\b");

    private const string Month =
        @"(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\b\.?";

    private const string Day = @"(?:0?[1-9]|[12]\d|3[01])(?:st|nd|rd|th)?";

    /// <summary>
    /// A date the guest may give, which is never PII on its own: 2026-12-01, 12/15/2026, 15.12.26, Dec 5,
    /// December 5th 2026, Dec 5-9, 5 Dec, 5th of December 2026, March 2026, or a year 1900-2099.
    /// </summary>
    private static readonly Regex AllowedDate = Rule(
        @"\b(?:19|20)\d{2}[-./](?:0?[1-9]|1[0-2])[-./](?:0?[1-9]|[12]\d|3[01])\b"
        + @"|\b(?:0?[1-9]|[12]\d|3[01])[-./](?:0?[1-9]|[12]\d|3[01])[-./](?:(?:19|20)\d{2}|\d{2})\b"
        + @"|\b" + Month + @"\s*" + Day + @"(?:\s*(?:-|–|to)\s*" + Day + @")?(?:,?\s*(?:19|20)\d{2})?\b"
        + @"|\b" + Day + @"\s+(?:of\s+)?" + Month + @"(?:,?\s*(?:19|20)\d{2}\b)?"
        + @"|\b" + Month + @",?\s*(?:19|20)\d{2}\b"
        + @"|\b(?:19|20)\d{2}\b");

    /// <summary>
    /// A price, which is never PII: $1,100, $2k, €950.50, 1100 USD, 1,500 dollars, or a budget word before
    /// the amount ("under 2000", "budget of 3k").
    /// </summary>
    private static readonly Regex AllowedPrice = Rule(
        @"(?:[$€£]|\b(?:usd|eur|gbp)\b)\s?\d[\d,]*(?:\.\d{1,2})?(?:\s?k\b)?"
        + @"|\b\d[\d,]*(?:\.\d{1,2})?\s?k?\s?(?:usd|dollars?|bucks|eur|euros?|gbp|pounds?)\b"
        + @"|\b(?:budget(?:\s+(?:of|is))?|price|under|below|less\s+than|up\s+to|max(?:imum)?|around|about)\s+\d[\d,]*(?:\.\d{1,2})?(?:\s?k\b)?");

    /// <summary>A number of nights ("7 nights", "10-night"), which is never PII.</summary>
    private static readonly Regex AllowedNights = Rule(@"\b\d+\s*-?\s*nights?\b");

    /// <summary>
    /// A group or party size ("group 12", "group of 1500", "25 friends", "1200 guests"), which is never PII.
    /// The word comes right after the number, or "group"/"party" right before it.
    /// </summary>
    private static readonly Regex AllowedGroup = Rule(
        @"\b\d+\s*(?:people|persons?|friends|guests?|travel+ers?|adults?|kids?|children|pax|couples?|families)\b"
        + @"|\b(?:group|party)\s+(?:of\s+)?\d+\b");

    /// <summary>A number: digits, optionally joined by single spaces, dots, commas or dashes ("555 0142").</summary>
    private static readonly Regex AnyNumber = Rule(@"\d(?:[\s.,-]?\d)*");

    /// <summary>A number with more than this many digits is PII, unless it is a date, a price, nights or a group size.</summary>
    private const int MaxAllowedDigits = 3;

    public static bool Contains(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            return Email.IsMatch(text)
                || Ssn.IsMatch(text)
                || Passport.IsMatch(text)
                || DateOfBirth.IsMatch(text)
                || BankAccount.IsMatch(text)
                || InsuranceNumber.IsMatch(text)
                || DriversLicense.IsMatch(text)
                || StreetAddress.IsMatch(text)
                || HasCardNumber(text)
                || HasPhoneNumber(text)
                || HasLongNumber(text);
        }
        catch (RegexMatchTimeoutException)
        {
            // Fail open, like the Azure check: a pathological message is not evidence of PII.
            return false;
        }
    }

    /// <summary>10-15 digits, not a date. A 4-8 digit code has too few digits to count.</summary>
    private static bool HasPhoneNumber(string text) =>
        PhoneCandidate.Matches(text).Any(match => DigitCount(match.Value) is >= 10 and <= 15 && !Date.IsMatch(match.Value));

    /// <summary>
    /// Any number with more than <see cref="MaxAllowedDigits"/> digits, once dates, prices, nights and group sizes are
    /// taken out: an account, member, licence or other id number the rules above have no keyword for.
    /// </summary>
    private static bool HasLongNumber(string text)
    {
        var rest = AllowedNights.Replace(text, " ");
        rest = AllowedGroup.Replace(rest, " ");
        rest = AllowedPrice.Replace(rest, " ");
        rest = AllowedDate.Replace(rest, " ");

        return AnyNumber.Matches(rest).Any(match => DigitCount(match.Value) > MaxAllowedDigits);
    }

    private static bool HasCardNumber(string text) =>
        CardCandidate.Matches(text).Any(match =>
        {
            var digits = Digits(match.Value);
            return digits.Length is >= 13 and <= 19 && !Date.IsMatch(match.Value) && PassesLuhn(digits);
        });

    private static bool PassesLuhn(string digits)
    {
        var sum = 0;
        var doubled = false;

        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i] - '0';
            if (doubled)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubled = !doubled;
        }

        return sum % 10 == 0;
    }

    private static int DigitCount(string value) => value.Count(char.IsAsciiDigit);

    private static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());

    private static Regex Rule(string pattern) => new(pattern, Options, MatchTimeout);
}
