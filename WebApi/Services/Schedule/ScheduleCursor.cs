using System.Text.Json;
using DataAccessLayer.Repositories;
using Microsoft.AspNetCore.WebUtilities;

namespace WebApi.Services.Schedule;

internal sealed record ScheduleCursor(
    int Version,
    long FromTicks,
    long ToTicks,
    long? RoomId,
    long StartsAtTicks,
    long ClassId)
{
    private const int CurrentVersion = 1;
    internal const int MaxTokenLength = 256;

    // решение: версия, параметры выборки и последняя позиция хранятся в токене, чтобы продолжать выдачу без серверного состояния.
    internal static string Write(ScheduleRequest request, ScheduleClassRow last)
    {
        var cursor = new ScheduleCursor(
            CurrentVersion, request.From.Ticks, request.To.Ticks, request.RoomId, last.StartsAt.Ticks, last.ClassId);
        return WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(cursor));
    }

    internal static SchedulePosition? Read(ScheduleRequest request)
    {
        if (request.ContinuationToken is not { Length: > 0 and <= MaxTokenLength } token)
        {
            return null;
        }

        try
        {
            var cursor = JsonSerializer.Deserialize<ScheduleCursor>(WebEncoders.Base64UrlDecode(token));
            if (cursor is null || cursor.Version != CurrentVersion ||
                cursor.FromTicks != request.From.Ticks || cursor.ToTicks != request.To.Ticks ||
                cursor.RoomId != request.RoomId || cursor.ClassId <= 0 ||
                cursor.StartsAtTicks < cursor.FromTicks || cursor.StartsAtTicks >= cursor.ToTicks)
            {
                return null;
            }

            return new SchedulePosition(new DateTime(cursor.StartsAtTicks, DateTimeKind.Utc), cursor.ClassId);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }
}
