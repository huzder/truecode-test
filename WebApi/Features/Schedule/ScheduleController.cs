using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;

namespace WebApi.Features.Schedule;

public sealed class ScheduleController(ISender sender, IDataProtectionProvider protection) : ClubController
{
    private static readonly string[] Formats =
        ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mmK"];

    [HttpGet("/schedule")]
    public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] long? roomId, [FromQuery] string? continuationToken, CancellationToken ct,
        [FromQuery] int limit = 20)
    {
        if (!TryInstant(from, out var start) || !TryInstant(to, out var end) || end <= start ||
            limit is < 1 or > 100 || (roomId is null && Request.Query.ContainsKey("roomId")))
            return Problem(statusCode: 400, title: "Invalid schedule filters");

        // решение: токен связан с клиентом и фильтрами, размер следующей страницы можно менять.
        var scope = FormattableString.Invariant($"{CurrentUserId}:{start.Ticks}:{end.Ticks}:{roomId}");
        var protector = protection.CreateProtector("Schedule.v1", scope);
        SchedulePosition? after = null;
        if (Request.Query.ContainsKey("continuationToken"))
        {
            if (string.IsNullOrEmpty(continuationToken))
                return InvalidToken();

            try
            {
                after = JsonSerializer.Deserialize<SchedulePosition>(protector.Unprotect(continuationToken));
                if (after is null) return InvalidToken();
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
            {
                return InvalidToken();
            }
        }

        var items = await sender.Send(new ScheduleQuery(CurrentUserId, start, end, roomId, limit, after), ct);
        string? token = null;
        if (items.Count > limit)
        {
            items.RemoveAt(limit);
            var last = items[^1];
            token = protector.Protect(JsonSerializer.Serialize(new SchedulePosition(last.StartsAt, last.ClassId)));
        }
        return Ok(new { items, continuationToken = token });
    }

    private ObjectResult InvalidToken() => Problem(statusCode: 400, title: "Invalid continuation token");

    private static bool TryInstant(string? input, out DateTime instant)
    {
        var valid = DateTimeOffset.TryParseExact(input, Formats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed);
        instant = parsed.UtcDateTime;
        return valid;
    }
}
