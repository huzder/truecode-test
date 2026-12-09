using DataAccessLayer.Repositories;
using WebApi.Services.Booking;
using WebApi.Services.EnrollmentDetails;

namespace WebApi.Services.EnrollmentUpdateSeats;

public sealed class EnrollmentUpdateSeatsHandler(
    IValidator<EnrollmentUpdateSeatsRequest> validator,
    BookingRepository booking)
    : RequestHandlerBase<EnrollmentUpdateSeatsRequest, EnrollmentUpdateSeatsResponse>(validator)
{
    protected override EnrollmentUpdateSeatsResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        new(EnrollmentDetailsResponse.Failure(StatusCodes.Status400BadRequest, errors: errors));

    protected override async Task<EnrollmentUpdateSeatsResponse> ExecuteAsync(
        EnrollmentUpdateSeatsRequest request, CancellationToken ct)
    {
        var result = await booking.UpdateEnrollmentSeatsAsync(request.Id, request.UserId, request.Seats,
            BookingRules.ToPostgresTimestamp(request.RequestDateTime), ct);
        if (result.Failure is { } reason)
            return reason == "not-found" ? Failure(StatusCodes.Status404NotFound) : Failure(StatusCodes.Status409Conflict, reason);

        var room = new EnrollmentRoom(result.RoomId!.Value, result.RoomName!);
        var trainingClass = new EnrollmentClass(result.ClassId!.Value, result.ClassTitle!,
            result.StartsAt!.Value, result.DurationMinutes!.Value, result.ClassCancelled!.Value, room);
        var pass = new EnrollmentPass(result.RemainingVisits!.Value, result.ValidUntil!.Value);
        return new EnrollmentUpdateSeatsResponse(new EnrollmentDetailsResponse(
            result.Id!.Value, result.Status!, result.Seats, result.CreatedAt!.Value, trainingClass, pass));
    }

    private static EnrollmentUpdateSeatsResponse Failure(int code, string? reason = null) =>
        new(EnrollmentDetailsResponse.Failure(code, reason));
}
