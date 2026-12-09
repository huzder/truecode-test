using System.ComponentModel.DataAnnotations;
using Common.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using WebApi.Services.EnrollmentCancel;
using WebApi.Services.EnrollmentCreate;
using WebApi.Services.EnrollmentUpdateSeats;

namespace WebApi.Controllers;

[ApiController]
[RpsLimitation]
[Route("enrollments")]
public sealed class EnrollmentCommandsController(
    EnrollmentCreateHandler createHandler,
    EnrollmentUpdateSeatsHandler updateSeatsHandler,
    EnrollmentCancelHandler cancelHandler) : BaseApiController
{
    [HttpPost]
    [ProducesResponseType<EnrollmentCreateResponse>(StatusCodes.Status201Created)]
    public Task<EnrollmentCreateResponse> Create(EnrollmentCreateRequest request, CancellationToken ct) =>
        createHandler.HandleAsync(request, ct);

    [HttpPost("{id}/seats")]
    public Task<EnrollmentUpdateSeatsResponse> UpdateSeats(
        [FromRoute] long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required] EnrollmentUpdateSeatsRequest request,
        CancellationToken ct)
    {
        request.Id = id;
        return updateSeatsHandler.HandleAsync(request, ct);
    }

    [HttpPost("{id}/cancel")]
    public Task<EnrollmentCancelResponse> Cancel([FromRoute] EnrollmentCancelRequest request, CancellationToken ct) =>
        cancelHandler.HandleAsync(request, ct);
}
