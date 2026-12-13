using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Features.Analytics;

namespace WebApi.Controllers;

[BookingApi]
[Authorize(Roles = "admin")]
[ApiController]
[Route("analytics")]
public sealed class AnalyticsController(ISender sender) : BaseApiController
{
    [HttpGet("load")]
    [ProducesResponseType(typeof(RoomLoadResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<RoomLoadResponse>> GetLoad(
        [FromQuery(Name = "from")] DateOnly? from,
        [FromQuery(Name = "to")] DateOnly? to,
        [FromQuery] long? roomId,
        CancellationToken ct)
    {
        return Ok(await sender.Send(new GetRoomLoadQuery(from, to, roomId), ct));
    }
}
