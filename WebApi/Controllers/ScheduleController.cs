using Common.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using WebApi.Services.Schedule;

namespace WebApi.Controllers;

[ApiController]
[RpsLimitation]
[Route("schedule")]
public sealed class ScheduleController(ScheduleHandler handler) : BaseApiController
{
    [HttpGet]
    [ProducesResponseType<ScheduleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Get([FromQuery] ScheduleRequest request, CancellationToken ct) =>
        Ok(await handler.HandleAsync(request, ct));
}
