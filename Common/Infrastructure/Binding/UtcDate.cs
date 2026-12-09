using System.Globalization;

namespace Common.Infrastructure.Binding;

internal static class UtcDate
{
    private const int FractionStart = 20;
    private const int TickPrecision = 7;
    private const int MaxFractionPrecision = 16;

    private static readonly string[] DateTimeFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd'T'HH:mmzz",
        "yyyy-MM-dd'T'HH:mm:sszz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzz"
    ];

    public static bool TryParseMoment(string value, out DateTimeOffset result)
    {
        if (value.Length >= FractionStart && value[FractionStart - 1] == '.')
        {
            var fraction = value.AsSpan(FractionStart);
            var firstNonDigit = fraction.IndexOfAnyExceptInRange('0', '9');
            var precision = firstNonDigit < 0 ? fraction.Length : firstNonDigit;
            if (precision is 0 or > MaxFractionPrecision)
            {
                result = default;
                return false;
            }

            if (precision > TickPrecision)
            {
                value = string.Concat(value.AsSpan(0, FractionStart + TickPrecision), fraction[precision..]);
            }
        }

        return DateTimeOffset.TryParseExact(value, DateTimeFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out result);
    }

    public static bool TryParseDate(string value, out DateOnly result) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
}
