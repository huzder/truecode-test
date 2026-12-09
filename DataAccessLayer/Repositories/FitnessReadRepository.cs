using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public sealed class FitnessReadRepository(ClubDbContext dbContext)
{
    public Task<EnrollmentCardRow?> GetEnrollmentCardAsync(long id, long userId, CancellationToken ct) =>
        (from enrollment in dbContext.Enrollments.IgnoreQueryFilters().AsNoTracking()
         join pass in dbContext.Passes on enrollment.UserId equals pass.UserId
         where enrollment.Id == id && enrollment.UserId == userId &&
               (enrollment.Status == "active" || enrollment.Status == "cancelled")
         select new EnrollmentCardRow(enrollment, enrollment.Class, enrollment.Class.Room, pass))
        .SingleOrDefaultAsync(ct);

    public Task<List<ScheduleClassRow>> GetScheduleAsync(
        DateTime from,
        DateTime to,
        long? roomId,
        long userId,
        int limit,
        SchedulePosition? after,
        CancellationToken ct)
    {
        var inclusiveFrom = CeilingToMicrosecond(from);
        var exclusiveTo = CeilingToMicrosecond(to);
        var classes = ClassesInRoom(roomId).Where(x => x.StartsAt >= inclusiveFrom && x.StartsAt < exclusiveTo);
        if (after is { } position)
        {
            classes = classes.Where(x => x.StartsAt > position.StartsAt ||
                (x.StartsAt == position.StartsAt && x.Id > position.ClassId));
        }

        return classes.OrderBy(x => x.StartsAt).ThenBy(x => x.Id)
            .Take(limit)
            .Select(x => new ScheduleClassRow(
                x.Id, x.Title, x.StartsAt, x.DurationMinutes, x.RoomId, x.Room.Name, x.Capacity,
                x.Enrollments.Where(e => e.Status == "active").Sum(e => e.Seats),
                x.Enrollments.Where(e => e.Status == "active" && e.UserId == userId).Sum(e => e.Seats)))
            .ToListAsync(ct);
    }

    public Task<List<RoomLoadRow>> GetRoomLoadAsync(DateOnly from, DateOnly to, long? roomId, CancellationToken ct)
    {
        var inclusiveFrom = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var classes = ClassesInRoom(roomId).Where(x => x.StartsAt >= inclusiveFrom);
        if (to < DateOnly.MaxValue)
        {
            var exclusiveTo = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            classes = classes.Where(x => x.StartsAt < exclusiveTo);
        }

        return classes
            .Select(x => new
            {
                Date = DateOnly.FromDateTime(x.StartsAt),
                x.RoomId,
                RoomName = x.Room.Name,
                x.Capacity,
                BookedSeats = x.Enrollments.Where(e => e.Status == "active").Sum(e => e.Seats)
            })
            .GroupBy(x => new { x.Date, x.RoomId, x.RoomName })
            .OrderBy(x => x.Key.Date).ThenBy(x => x.Key.RoomId)
            .Select(x => new RoomLoadRow(
                x.Key.Date, x.Key.RoomId, x.Key.RoomName, x.Count(), x.Sum(c => c.Capacity), x.Sum(c => c.BookedSeats)))
            .ToListAsync(ct);
    }

    private IQueryable<Class> ClassesInRoom(long? roomId) =>
        roomId is long id
            ? dbContext.Classes.AsNoTracking().Where(x => x.RoomId == id)
            : dbContext.Classes.AsNoTracking();

    // решение: округляем обе границы вверх, чтобы сравнение сохранило смысл при микросекундной точности PostgreSQL.
    private static DateTime CeilingToMicrosecond(DateTime value)
    {
        var ticksPerMicrosecond = TimeSpan.TicksPerMicrosecond;
        var rounded = (value.Ticks + ticksPerMicrosecond - 1) / ticksPerMicrosecond * ticksPerMicrosecond;
        return new DateTime(Math.Min(rounded, DateTime.MaxValue.Ticks), value.Kind);
    }
}

public sealed record EnrollmentCardRow(Enrollment Enrollment, Class Class, Room Room, Pass Pass);

public sealed record SchedulePosition(DateTime StartsAt, long ClassId);

public sealed record ScheduleClassRow(
    long ClassId,
    string Title,
    DateTime StartsAt,
    int DurationMinutes,
    long RoomId,
    string RoomName,
    int Capacity,
    int BookedSeats,
    int MySeats);

public sealed record RoomLoadRow(
    DateOnly Date,
    long RoomId,
    string RoomName,
    int ClassesCount,
    int TotalCapacity,
    int BookedSeats);
