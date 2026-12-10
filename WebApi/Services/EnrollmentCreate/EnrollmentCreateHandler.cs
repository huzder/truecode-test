using DataAccessLayer.Repositories;
using WebApi.Services.Booking;

namespace WebApi.Services.EnrollmentCreate;

public sealed class EnrollmentCreateHandler(
    IValidator<EnrollmentCreateRequest> validator,
    BookingRepository booking,
    RedisIdempotency idempotency)
    : RequestHandlerBase<EnrollmentCreateRequest, EnrollmentCreateResponse>(validator)
{
    protected override EnrollmentCreateResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        EnrollmentCreateResponse.Invalid(errors);

    protected override Task<EnrollmentCreateResponse> ExecuteAsync(EnrollmentCreateRequest request, CancellationToken ct)
    {
        var key = new IdempotencyRequest("enrollment-create", request.UserId, request.IdempotencyKey,
            request.Body.ClassId, request.Body.Seats);
        return idempotency.ExecuteAsync(key, token => CreateAsync(request, token),
            EnrollmentCreateResponse.Conflict, ct);
    }

    private async Task<EnrollmentCreateResponse> CreateAsync(EnrollmentCreateRequest request, CancellationToken ct)
    {
        var result = await booking.CreateEnrollmentAsync(request.UserId, request.Body.ClassId, request.Body.Seats,
            BookingRules.ToPostgresTimestamp(request.RequestDateTime), ct);

        return result.Failure switch
        {
            null => EnrollmentCreateResponse.Created(result.Id!.Value, result.ClassId, result.Seats, result.CreatedAt!.Value),
            "class-not-found" => EnrollmentCreateResponse.NotFound(),
            var reason => EnrollmentCreateResponse.Conflict(reason)
        };
    }
}
