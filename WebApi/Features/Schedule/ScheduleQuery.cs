using DataAccessLayer;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.Schedule;

public sealed record SchedulePosition(DateTime StartsAt, long ClassId);
public sealed record ScheduleRoom(long Id, string Name);
public sealed record ScheduleItem(long ClassId, string Title, DateTime StartsAt, int DurationMinutes,
    ScheduleRoom Room, int Capacity, int FreeSeats, int MySeats);

public sealed record ScheduleQuery(long UserId, DateTime From, DateTime To, long? RoomId,
    int Limit, SchedulePosition? After) : IRequest<List<ScheduleItem>>;

public sealed class ScheduleHandler(ClubDbContext db) : IRequestHandler<ScheduleQuery, List<ScheduleItem>>
{
    public Task<List<ScheduleItem>> Handle(ScheduleQuery query, CancellationToken ct)
    {
        var classes = db.Classes.Where(c => c.StartsAt >= query.From && c.StartsAt < query.To);
        if (query.RoomId is long roomId)
            classes = classes.Where(c => c.RoomId == roomId);

        // решение: при одинаковом старте сортируем по ID, чтобы граница страницы была однозначной.
        if (query.After is { } after)
            classes = classes.Where(c => c.StartsAt > after.StartsAt ||
                (c.StartsAt == after.StartsAt && c.Id > after.ClassId));

        return classes.OrderBy(c => c.StartsAt).ThenBy(c => c.Id)
            .Take(query.Limit + 1)
            .Select(c => new ScheduleItem(c.Id, c.Title, c.StartsAt, c.DurationMinutes,
                new ScheduleRoom(c.RoomId, c.Room.Name), c.Capacity,
                Math.Max(0, c.Capacity - c.Enrollments.Where(e => e.Status == "active").Sum(e => e.Seats)),
                c.Enrollments.Where(e => e.Status == "active" && e.UserId == query.UserId).Sum(e => e.Seats)))
            .ToListAsync(ct);
    }
}
