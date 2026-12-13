using System.Globalization;

namespace WebApi.ClubEndpoints;

public static class ClubTime
{
    private static readonly string[] InstantFormats =
    [
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"
    ];

    public static bool TryReadInstant(string? value, out DateTime instant) =>
        DateTime.TryParseExact(value, InstantFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out instant);

    public static bool TryReadDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static bool HasStarted(DateTime startsAt, DateTimeOffset now) =>
        now.UtcDateTime >= startsAt;

    public static bool IsPassValid(DateOnly validUntil, DateTimeOffset now) =>
        DateOnly.FromDateTime(now.UtcDateTime) <= validUntil;
}
