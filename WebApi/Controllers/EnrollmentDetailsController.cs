using Common.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using WebApi.Services.EnrollmentDetails;

namespace WebApi.Controllers;

[ApiController]
[RpsLimitation]
[Route("enrollments")]
public sealed class EnrollmentDetailsController(EnrollmentDetailsHandler handler) : BaseApiController
{
    [HttpGet("{id}")]
    [ProducesResponseType<EnrollmentDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Get([FromRoute] EnrollmentDetailsRequest request, CancellationToken ct) =>
        Ok(await handler.HandleAsync(request, ct));
}
