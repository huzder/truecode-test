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

    public async Task<(Enrollment Entry, Class Training)?> FindLocked(long id, long user, CancellationToken ct)
    {
        var query = db.Enrollments.Where(e => e.Id == id && e.UserId == user);
        var classId = await query.Select(e => (long?)e.ClassId).SingleOrDefaultAsync(ct);
        if (classId == null) return null;
        var training = await Lock(classId.Value, ct);
        if (training == null) return null;
        return (await query.SingleAsync(ct), training);
    }

    public async Task<IActionResult> Card(long id, long user, CancellationToken ct)
    {
        var card = await (from entry in db.Enrollments.IgnoreQueryFilters()
                          join pass in db.Passes on entry.UserId equals pass.UserId
                          where entry.Id == id && entry.UserId == user
                              && (entry.Status == "active" || entry.Status == "cancelled")
                          select new
                          {
                              entry.Id, entry.Seats, entry.Status, entry.CreatedAt,
                              @class = new
                              {
                                  entry.Class.Id, entry.Class.Title, entry.Class.StartsAt,
                                  entry.Class.DurationMinutes, entry.Class.IsCancelled,
                                  room = new { entry.Class.Room.Id, entry.Class.Room.Name }
                              },
                              pass = new { pass.RemainingVisits, pass.ValidUntil }
                          }).SingleOrDefaultAsync(ct);
        if (card == null) return ClubProblems.Create(404);
        return new OkObjectResult(card);
    }

    public async Task Release(Class training, long owner, int returned, CancellationToken ct)
    {
        if (Unavailable(training) != null)
        {
            if (returned > 0) (await LockBalance(owner, ct)).RemainingVisits += returned;
            await db.SaveChangesAsync(ct);
            return;
        }
        var free = await Free(training, ct);
        var waiting = await db.Enrollments.Where(e => e.ClassId == training.Id && e.Status == "queued")
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(ct);
        // решение: блокируем счета в одном порядке для разных занятий.
        var users = waiting.Select(e => e.UserId).Append(owner).Distinct().ToArray();
        var balances = await db.Passes.FromSql($"""
            SELECT * FROM passes WHERE user_id = ANY({users}) ORDER BY user_id FOR UPDATE
            """).ToDictionaryAsync(p => p.UserId, ct);
        balances[owner].RemainingVisits += returned;
        foreach (var ticket in waiting)
        {
            var pass = balances[ticket.UserId];
            // решение: пропускаем неподходящие заявки, сохраняем приоритет первой допустимой группы.
            if (ticket.Seats > training.Capacity || pass.RemainingVisits < ticket.Seats ||
                pass.ValidUntil < DateOnly.FromDateTime(Now)) continue;
            if (ticket.Seats > free) break;
            pass.RemainingVisits -= ticket.Seats;
            free -= ticket.Seats;
            ticket.Status = "queue-promoted";
            db.Enrollments.Add(new Enrollment
            {
                UserId = ticket.UserId, ClassId = training.Id, Status = "active", Seats = ticket.Seats, CreatedAt = Now
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
