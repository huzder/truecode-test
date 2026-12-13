using DataAccessLayer;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.RoomLoad;

public sealed record LoadRoom(long Id, string Name);
public sealed record RoomLoadItem(DateOnly Date, LoadRoom Room, int ClassesCount, int TotalCapacity, int BookedSeats);
public sealed record RoomLoadQuery(DateOnly From, DateOnly To, long? RoomId) : IRequest<List<RoomLoadItem>>;

public sealed class RoomLoadHandler(ClubDbContext db) : IRequestHandler<RoomLoadQuery, List<RoomLoadItem>>
{
    public Task<List<RoomLoadItem>> Handle(RoomLoadQuery query, CancellationToken ct)
    {
        var start = query.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var classes = db.Classes.Where(c => c.StartsAt >= start);
        if (query.To != DateOnly.MaxValue)
        {
            var end = query.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            classes = classes.Where(c => c.StartsAt < end);
        }
        if (query.RoomId is long roomId)
            classes = classes.Where(c => c.RoomId == roomId);

        return classes
            .GroupBy(c => new { Date = DateOnly.FromDateTime(c.StartsAt), c.RoomId, c.Room.Name })
            .OrderBy(group => group.Key.Date).ThenBy(group => group.Key.RoomId)
            .Select(group => new RoomLoadItem(group.Key.Date,
                new LoadRoom(group.Key.RoomId, group.Key.Name),
                group.Count(), group.Sum(c => c.Capacity),
                group.Sum(c => c.Enrollments.Where(e => e.Status == "active").Sum(e => e.Seats))))
            .ToListAsync(ct);
    }
}
