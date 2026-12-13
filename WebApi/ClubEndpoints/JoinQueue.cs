using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class JoinQueue(ClubDbContext db, BookingStore store)
    : IRequestHandler<JoinWaitlist, IActionResult>
{
    public async Task<IActionResult> Handle(JoinWaitlist request, CancellationToken ct)
    {
        var training = await store.Lock(request.ClassId, ct);
        if (training is null) return ClubProblems.Create(404);
        if (store.Unavailable(training) is { } reason) return ClubProblems.Create(409, reason);

        var queue = db.Enrollments.Where(e => e.ClassId == request.ClassId && e.Status == "queued");
        if (await queue.AnyAsync(e => e.UserId == request.UserId, ct))
            return ClubProblems.Create(409, "already-waiting");
        if (await store.Free(training, ct) >= request.Seats)
            return ClubProblems.Create(409, "seats-available");

        // решение: состояние абонемента проверяется при выдаче мест.
        var entry = new Enrollment
        {
            ClassId = training.Id, Seats = request.Seats, UserId = request.UserId,
            CreatedAt = store.Now, Status = "queued"
        };
        db.Enrollments.Add(entry);
        await db.SaveChangesAsync(ct);
        var position = await queue.CountAsync(e => e.CreatedAt < entry.CreatedAt ||
            (e.CreatedAt == entry.CreatedAt && e.Id <= entry.Id), ct);
        return new ObjectResult(new { entry.Id, entry.ClassId, entry.Seats, position, entry.CreatedAt })
            { StatusCode = StatusCodes.Status201Created };
    }
}
