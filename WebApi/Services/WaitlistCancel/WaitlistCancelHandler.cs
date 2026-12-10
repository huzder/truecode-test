using DataAccessLayer.Repositories;
using WebApi.Services.Booking;

namespace WebApi.Services.WaitlistCancel;

public sealed class WaitlistCancelHandler(
    IValidator<WaitlistCancelRequest> validator,
    BookingRepository booking) : RequestHandlerBase<WaitlistCancelRequest, WaitlistCancelResponse>(validator)
{
    protected override async Task<WaitlistCancelResponse> ExecuteAsync(WaitlistCancelRequest request, CancellationToken ct)
    {
        var result = await booking.CancelWaitlistAsync(request.WaitlistEntryId, request.UserId,
            BookingRules.ToPostgresTimestamp(request.RequestDateTime), ct);
        return result.Failure switch
        {
            null => new WaitlistCancelResponse(result.Id),
            "not-found" => WaitlistCancelResponse.Failure(StatusCodes.Status404NotFound),
            var reason => WaitlistCancelResponse.Failure(StatusCodes.Status409Conflict, reason)
        };
    }

    protected override WaitlistCancelResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        WaitlistCancelResponse.Invalid(errors);
}
