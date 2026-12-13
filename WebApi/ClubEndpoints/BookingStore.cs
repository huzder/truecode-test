using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class BookingStore(ClubDbContext db, TimeProvider clock)
{
    public DateTime Now { get; } = Timestamp(clock);

    private static DateTime Timestamp(TimeProvider clock)
    {
        var value = clock.GetUtcNow().UtcDateTime;
        return value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    public Task<Class?> Lock(long id, CancellationToken ct) =>
        db.Classes.FromSql($"SELECT * FROM classes WHERE id = {id} FOR UPDATE")
            .IgnoreQueryFilters().SingleOrDefaultAsync(ct);

    public Task<Pass> LockBalance(long user, CancellationToken ct) =>
        db.Passes.FromSql($"SELECT * FROM passes WHERE user_id = {user} FOR UPDATE").SingleAsync(ct);

    public string? Unavailable(Class training)
    {
        if (training.IsCancelled) return "class-cancelled";
        return training.StartsAt <= Now ? "class-started" : null;
    }

    public async Task<long> Free(Class training, CancellationToken ct)
    {
        long occupied = await db.Enrollments.Where(e => e.ClassId == training.Id && e.Status == "active")
            .SumAsync(e => (long)e.Seats, ct);
        return training.Capacity - occupied;
    }

    public async Task<string?> Reserve(Class training, long user, int seats, CancellationToken ct)
    {
        if (await Free(training, ct) < seats) return "capacity-exceeded";
        var pass = await LockBalance(user, ct);
        if (pass.ValidUntil < DateOnly.FromDateTime(Now)) return "pass-expired";
        if (pass.RemainingVisits < seats) return "pass-exhausted";
        pass.RemainingVisits -= seats;
        return null;
    }
}
