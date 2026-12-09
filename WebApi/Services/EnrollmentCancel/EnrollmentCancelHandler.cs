using DataAccessLayer.Repositories;
using WebApi.Services.Booking;

namespace WebApi.Services.EnrollmentCancel;

public sealed class EnrollmentCancelHandler(
    IValidator<EnrollmentCancelRequest> validator,
    BookingRepository booking)
    : RequestHandlerBase<EnrollmentCancelRequest, EnrollmentCancelResponse>(validator)
{
    protected override EnrollmentCancelResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        EnrollmentCancelResponse.Invalid(errors);

    protected override async Task<EnrollmentCancelResponse> ExecuteAsync(EnrollmentCancelRequest request, CancellationToken ct)
    {
        var result = await booking.CancelEnrollmentAsync(request.Id, request.UserId,
            BookingRules.ToPostgresTimestamp(request.RequestDateTime), ct);
        return result.Failure switch
        {
            null => EnrollmentCancelResponse.Cancelled(result.Id, result.RefundedVisits),
            "not-found" => EnrollmentCancelResponse.NotFound(),
            "class-started" => EnrollmentCancelResponse.Started(),
            _ => throw new InvalidOperationException("The enrollment owner has no pass to refund.")
        };
    }
}
