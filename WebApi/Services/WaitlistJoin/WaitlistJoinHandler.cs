using DataAccessLayer.Repositories;
using WebApi.Services.Booking;

namespace WebApi.Services.WaitlistJoin;

public sealed class WaitlistJoinHandler(
    IValidator<WaitlistJoinRequest> validator,
    BookingRepository booking,
    RedisIdempotency idempotency) : RequestHandlerBase<WaitlistJoinRequest, WaitlistJoinResponse>(validator)
{
    private const string Operation = "waitlist-join";

    protected override Task<WaitlistJoinResponse> ExecuteAsync(WaitlistJoinRequest request, CancellationToken ct)
    {
        var key = new IdempotencyRequest(Operation, request.UserId, request.IdempotencyKey,
            request.Body.ClassId, request.Body.Seats);
        return idempotency.ExecuteAsync(key, token => JoinAsync(request, token),
            reason => WaitlistJoinResponse.Failure(StatusCodes.Status409Conflict, reason), ct);
    }

    private async Task<WaitlistJoinResponse> JoinAsync(WaitlistJoinRequest request, CancellationToken ct)
    {
        var result = await booking.JoinWaitlistAsync(request.UserId, request.Body.ClassId, request.Body.Seats,
            BookingRules.ToPostgresTimestamp(request.RequestDateTime), ct);
        return result.Failure switch
        {
            null => new WaitlistJoinResponse(result.Id!.Value, result.ClassId, result.Seats,
                result.Position!.Value, result.CreatedAt!.Value),
            "class-not-found" => WaitlistJoinResponse.Failure(StatusCodes.Status404NotFound),
            var reason => WaitlistJoinResponse.Failure(StatusCodes.Status409Conflict, reason)
        };
    }

    protected override WaitlistJoinResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        WaitlistJoinResponse.Invalid(errors);
}
