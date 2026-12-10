using Common.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Services.RoomLoad;

namespace WebApi.Controllers;

[ApiController]
[RpsLimitation]
[Authorize(Roles = AdminRole)]
[Route("analytics")]
public sealed class AnalyticsController(RoomLoadHandler handler) : BaseApiController
{
    [HttpGet("load")]
    [ProducesResponseType<RoomLoadResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Load([FromQuery] RoomLoadRequest request, CancellationToken ct) =>
        Ok(await handler.HandleAsync(request, ct));
}
