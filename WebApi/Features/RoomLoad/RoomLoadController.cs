using System.Globalization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;

namespace WebApi.Features.RoomLoad;

[Authorize(Roles = AdminRole)]
public sealed class RoomLoadController(ISender sender) : ClubController
{
    [HttpGet("/analytics/load")]
    public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] long? roomId, CancellationToken ct)
    {
        if (!TryDate(from, out var start) || !TryDate(to, out var end) || end < start ||
            (roomId is null && Request.Query.ContainsKey("roomId")))
            return Problem(statusCode: 400, title: "Invalid room load filters");

        var items = await sender.Send(new RoomLoadQuery(start, end, roomId), ct);
        return Ok(new { items });
    }

    private static bool TryDate(string? input, out DateOnly date) =>
        DateOnly.TryParseExact(input, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
