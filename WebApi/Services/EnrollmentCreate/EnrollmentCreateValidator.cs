using WebApi.Services.Booking;

namespace WebApi.Services.EnrollmentCreate;

internal sealed class EnrollmentCreateValidator : IValidator<EnrollmentCreateRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(EnrollmentCreateRequest request) =>
        BookingRules.ValidateAuthenticatedUser(request);
}
