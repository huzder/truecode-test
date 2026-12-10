using Common.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using WebApi.Services.WaitlistCancel;
using WebApi.Services.WaitlistJoin;

namespace WebApi.Controllers;

[ApiController]
[RpsLimitation]
[Route("enrollments/waitlist")]
public sealed class WaitlistController(WaitlistJoinHandler joinHandler, WaitlistCancelHandler cancelHandler)
    : BaseApiController
{
    [HttpPost]
    [ProducesResponseType<WaitlistJoinResponse>(StatusCodes.Status201Created)]
    public Task<WaitlistJoinResponse> Join(WaitlistJoinRequest request, CancellationToken ct) =>
        joinHandler.HandleAsync(request, ct);

    [HttpPost("{id}/cancel")]
    public Task<WaitlistCancelResponse> Cancel(
        [FromRoute] WaitlistCancelRequest request,
        CancellationToken ct) =>
        cancelHandler.HandleAsync(request, ct);
}
