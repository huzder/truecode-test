using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Features.Schedule;

namespace WebApi.Controllers;

[BookingApi]
[ApiController]
[Route("schedule")]
public sealed class ScheduleController(ISender sender) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType(typeof(ScheduleResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ScheduleResponse>> Get(
        [FromQuery(Name = "from")] DateTimeOffset? from,
        [FromQuery(Name = "to")] DateTimeOffset? to,
        [FromQuery] long? roomId,
        [FromQuery] int? limit,
        [FromQuery] string? continuationToken,
        CancellationToken ct)
    {
        var response = await sender.Send(new GetScheduleQuery(CurrentUserId, from, to, roomId, limit, continuationToken), ct);
        return Ok(response);
    }
}
