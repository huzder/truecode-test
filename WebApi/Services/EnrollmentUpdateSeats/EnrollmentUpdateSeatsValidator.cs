using WebApi.Services.Booking;

namespace WebApi.Services.EnrollmentUpdateSeats;

internal sealed class EnrollmentUpdateSeatsValidator : IValidator<EnrollmentUpdateSeatsRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(EnrollmentUpdateSeatsRequest request) =>
        BookingRules.ValidateAuthenticatedUser(request);
}
