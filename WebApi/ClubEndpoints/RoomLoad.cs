using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class RoomLoad(ClubDbContext db) : IRequestHandler<ReadRoomLoad, IActionResult>
{
    public async Task<IActionResult> Handle(ReadRoomLoad request, CancellationToken ct)
    {
        var from = request.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var query = db.Classes.Where(c => !c.IsCancelled && c.StartsAt >= from);
        if (request.To < DateOnly.MaxValue)
        {
            var end = request.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(c => c.StartsAt < end);
        }
        if (request.RoomId.HasValue) query = query.Where(c => c.RoomId == request.RoomId);
        var items = await query
            .GroupBy(c => new { Date = DateOnly.FromDateTime(c.StartsAt), c.RoomId, c.Room.Name })
            .OrderBy(g => g.Key.Date).ThenBy(g => g.Key.RoomId)
            .Select(g => new
            {
                g.Key.Date, room = new { id = g.Key.RoomId, g.Key.Name },
                classesCount = g.Count(),
                totalCapacity = g.Sum(c => c.Capacity),
                bookedSeats = g.Sum(c => c.Enrollments.Where(e => e.Status == "active").Sum(e => e.Seats))
            }).ToListAsync(ct);
        return new OkObjectResult(new { items });
    }
}
