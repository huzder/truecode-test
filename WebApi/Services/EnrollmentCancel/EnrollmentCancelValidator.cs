using WebApi.Services.Booking;

namespace WebApi.Services.EnrollmentCancel;

internal sealed class EnrollmentCancelValidator : IValidator<EnrollmentCancelRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(EnrollmentCancelRequest request) =>
        BookingRules.ValidateAuthenticatedUser(request);
}
