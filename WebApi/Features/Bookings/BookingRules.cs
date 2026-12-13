using DataAccessLayer.Entities;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

internal static class BookingRules
{
    public static DateTime UtcNow(TimeProvider clock)
    {
        // решение: точность PostgreSQL составляет одну микросекунду.
        var utc = clock.GetUtcNow().UtcDateTime;
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    public static void RequireOpen(Class training, DateTime now)
    {
        if (training.IsCancelled) throw ClubRejection.Conflict("class-cancelled");
        if (training.StartsAt <= now) throw ClubRejection.Conflict("class-started");
    }

    public static void Debit(Pass pass, int seats, DateTime now)
    {
        if (pass.ValidUntil < DateOnly.FromDateTime(now)) throw ClubRejection.Conflict("pass-expired");
        if (pass.RemainingVisits < seats) throw ClubRejection.Conflict("pass-exhausted");
        pass.RemainingVisits -= seats;
    }
}
