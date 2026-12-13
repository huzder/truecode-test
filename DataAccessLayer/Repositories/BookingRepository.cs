using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public sealed class BookingRepository(ClubDbContext db)
{
    public Task<Class?> LockClass(long classId, CancellationToken ct) =>
        db.Classes.FromSql($"SELECT * FROM classes WHERE id = {classId} FOR UPDATE")
            .IgnoreQueryFilters().SingleOrDefaultAsync(ct);

    public async Task<(Class Training, Enrollment Entry)?> LockEntry(long userId, long id, CancellationToken ct)
    {
        var entries = db.Enrollments.Where(e => e.Id == id && e.UserId == userId);
        var classId = await entries.Select(e => (long?)e.ClassId).SingleOrDefaultAsync(ct);
        if (classId is null) return null;
        var training = await LockClass(classId.Value, ct);
        if (training is null) return null;
        return (training, await entries.SingleAsync(ct));
    }

    public Task<Pass> LockPass(long userId, CancellationToken ct) =>
        db.Passes.FromSql($"SELECT * FROM passes WHERE user_id = {userId} FOR UPDATE")
            .SingleAsync(ct);

    public async Task Redistribute(Class training, long owner, int refund, DateTime now, CancellationToken ct)
    {
        if (training.IsCancelled || training.StartsAt <= now)
        {
            if (refund > 0) (await LockPass(owner, ct)).RemainingVisits += refund;
            return;
        }

        int free = await Available(training, ct);
        var queue = await db.Enrollments.Where(e => e.ClassId == training.Id && e.Status == "queued")
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(ct);
        // решение: единый порядок блокировок абонементов исключает взаимное ожидание между занятиями.
        var participants = queue.Select(e => e.UserId).Append(owner).Distinct().ToArray();
        var passes = await db.Passes.FromSql($"""
            SELECT * FROM passes WHERE user_id = ANY({participants}) ORDER BY user_id FOR UPDATE
            """).ToDictionaryAsync(p => p.UserId, ct);
        passes[owner].RemainingVisits += refund;
        var today = DateOnly.FromDateTime(now);
        foreach (var waiting in queue)
        {
            if (free == 0) break;
            var pass = passes[waiting.UserId];
            // решение: пропускаем недопустимые заявки. Первая допустимая группа сохраняет приоритет.
            if (waiting.Seats > training.Capacity || pass.ValidUntil < today ||
                pass.RemainingVisits < waiting.Seats) continue;
            if (waiting.Seats > free) break;

            free -= waiting.Seats;
            pass.RemainingVisits -= waiting.Seats;
            waiting.Status = "queue-promoted";
            db.Enrollments.Add(new Enrollment
            {
                UserId = waiting.UserId, ClassId = training.Id, Seats = waiting.Seats,
                CreatedAt = now, Status = "active"
            });
        }
    }

    public async Task<int> Available(Class training, CancellationToken ct)
    {
        var booked = await db.Enrollments
            .Where(e => e.ClassId == training.Id && e.Status == "active")
            .SumAsync(e => (long)e.Seats, ct);
        return (int)Math.Max(0, training.Capacity - booked);
    }
}
