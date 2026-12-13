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

    public async Task<int> Available(Class training, CancellationToken ct)
    {
        var booked = await db.Enrollments
            .Where(e => e.ClassId == training.Id && e.Status == "active")
            .SumAsync(e => (long)e.Seats, ct);
        return (int)Math.Max(0, training.Capacity - booked);
    }
}
