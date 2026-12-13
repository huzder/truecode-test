using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Features.Enrollments;

namespace WebApi.Controllers;

[BookingApi]
[ApiController]
[Route("enrollments")]
public sealed class EnrollmentsController : BaseApiController
{
    private readonly ISender _sender;

    public EnrollmentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpPost]
    [ProducesResponseType(typeof(CreateEnrollmentResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreateEnrollmentResponse>> Create(
        [FromBody] CreateEnrollmentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "Invalid request");
        }

        var response = await _sender.Send(
            new CreateEnrollmentCommand(CurrentUserId, request.ClassId, request.Seats, idempotencyKey), ct);

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPost("{id:long}/seats")]
    public async Task<ActionResult<EnrollmentCardResponse>> ChangeSeats(
        long id, [FromBody] ChangeEnrollmentSeatsRequest request, CancellationToken ct)
    {
        var response = await _sender.Send(new ChangeEnrollmentSeatsCommand(CurrentUserId, id, request.Seats), ct);
        return Ok(response);
    }
}
