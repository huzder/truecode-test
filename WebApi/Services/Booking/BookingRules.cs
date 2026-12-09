using Common;

namespace WebApi.Services.Booking;

internal static class BookingRules
{
    public static DateTime ToPostgresTimestamp(DateTime value)
    {
        // решение: выравниваем точность времени в ответе и PostgreSQL, чтобы повтор возвращал исходное значение.
        return value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    public static IReadOnlyList<RequestValidationError> ValidateAuthenticatedUser(IDomainRequest request) =>
        request.UserId > 0 ? [] : [new(nameof(IDomainRequest.UserId), "An authenticated user is required.")];
}
