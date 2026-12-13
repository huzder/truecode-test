using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class Schedule(ClubDbContext db, IDataProtectionProvider protection)
    : IRequestHandler<ReadSchedule, IActionResult>
{
    private sealed record Cursor(DateTime Start, long Id);

    public async Task<IActionResult> Handle(ReadSchedule request, CancellationToken ct)
    {
        var protector = protection.CreateProtector("Schedule.v1",
            $"{request.UserId}:{request.From.Ticks}:{request.To.Ticks}:{request.RoomId}");
        var query = db.Classes.Where(c => !c.IsCancelled &&
            c.StartsAt >= request.From && c.StartsAt < request.To);
        if (request.RoomId.HasValue) query = query.Where(c => c.RoomId == request.RoomId);
        if (request.ContinuationToken is { } token)
        {
            try
            {
                var cursor = JsonSerializer.Deserialize<Cursor>(protector.Unprotect(token));
                if (cursor is null) return ClubProblems.Create(400);
                query = query.Where(c => c.StartsAt > cursor.Start ||
                    (c.StartsAt == cursor.Start && c.Id > cursor.Id));
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
            {
                return ClubProblems.Create(400);
            }
        }
        var items = await query.OrderBy(c => c.StartsAt).ThenBy(c => c.Id)
            .Take(request.Limit + 1)
            .Select(c => new
            {
                classId = c.Id, c.Title, c.StartsAt, c.DurationMinutes,
                room = new { c.Room.Id, c.Room.Name }, c.Capacity,
                freeSeats = Math.Max(0, c.Capacity - c.Enrollments.Where(e => e.Status == "active").Sum(e => e.Seats)),
                mySeats = c.Enrollments.Where(e => e.Status == "active" && e.UserId == request.UserId).Sum(e => e.Seats)
            }).ToListAsync(ct);
        string? continuationToken = null;
        if (items.Count > request.Limit)
        {
            items.RemoveAt(request.Limit);
            var last = items[^1];
            continuationToken = protector.Protect(JsonSerializer.Serialize(new Cursor(last.StartsAt, last.classId)));
        }
        return new OkObjectResult(new { items, continuationToken });
    }
}
