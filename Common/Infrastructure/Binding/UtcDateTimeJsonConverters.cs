using System.Text.Json;
using System.Text.Json.Serialization;

namespace Common.Infrastructure.Binding;

internal sealed class UtcDateTimeJsonConverter(TimeZoneInfo? outputTimeZone = null) : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        UtcDateTimeOffsetJsonConverter.ReadMoment(ref reader).UtcDateTime;

    public override DateTime ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        UtcDateTimeOffsetJsonConverter.ParseMoment(reader.GetString()!).UtcDateTime;

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utc = Normalize(value);

        if (outputTimeZone is null)
            writer.WriteStringValue(utc);
        else
            writer.WriteStringValue(TimeZoneInfo.ConvertTime(new DateTimeOffset(utc), outputTimeZone));
    }

    public override void WriteAsPropertyName(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utc = Normalize(value);
        writer.WritePropertyName(outputTimeZone is null
            ? utc.ToString("O")
            : TimeZoneInfo.ConvertTime(new DateTimeOffset(utc), outputTimeZone).ToString("O"));
    }

    private static DateTime Normalize(DateTime value) => value.Kind == DateTimeKind.Unspecified
        ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
        : value.ToUniversalTime();
}

internal sealed class UtcDateTimeOffsetJsonConverter(TimeZoneInfo? outputTimeZone = null) : JsonConverter<DateTimeOffset>
{
    private const string InvalidMoment = "Expected an ISO 8601 date and time.";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ReadMoment(ref reader);

    public override DateTimeOffset ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ParseMoment(reader.GetString()!);

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Localize(value));

    public override void WriteAsPropertyName(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WritePropertyName(Localize(value).ToString("O"));

    private DateTimeOffset Localize(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, outputTimeZone ?? TimeZoneInfo.Utc);

    internal static DateTimeOffset ReadMoment(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException(InvalidMoment);

        return ParseMoment(reader.GetString()!);
    }

    internal static DateTimeOffset ParseMoment(string text) =>
        UtcDate.TryParseMoment(text, out var moment) ? moment : throw new JsonException(InvalidMoment);
}
