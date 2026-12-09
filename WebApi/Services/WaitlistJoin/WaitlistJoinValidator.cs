using WebApi.Services.Booking;

namespace WebApi.Services.WaitlistJoin;

internal sealed class WaitlistJoinValidator : IValidator<WaitlistJoinRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(WaitlistJoinRequest request) =>
        BookingRules.ValidateAuthenticatedUser(request);
}
