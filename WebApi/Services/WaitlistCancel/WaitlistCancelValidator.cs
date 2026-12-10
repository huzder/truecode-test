using WebApi.Services.Booking;

namespace WebApi.Services.WaitlistCancel;

internal sealed class WaitlistCancelValidator : IValidator<WaitlistCancelRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(WaitlistCancelRequest request) =>
        BookingRules.ValidateAuthenticatedUser(request);
}
