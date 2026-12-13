using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class LeaveQueue(ClubDbContext db, BookingStore store)
    : IRequestHandler<LeaveWaitlist, IActionResult>
{
    public async Task<IActionResult> Handle(LeaveWaitlist request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await store.FindLocked(request.Id, request.UserId, ct);
        if (row == null) return ClubProblems.Create(404);
        var (entry, training) = row.Value;
        // решение: выход не отменяет уже выданную бронь.
        if (entry.Status == "queue-promoted") return ClubProblems.Create(409, "waitlist-already-promoted");
        if (entry.Status is not ("queued" or "queue-cancelled")) return ClubProblems.Create(404);

        if (entry.Status == "queued")
        {
            entry.Status = "queue-cancelled";
            entry.CancelledAt = store.Now;
            await db.SaveChangesAsync(ct);
            await store.Release(training, entry.UserId, 0, ct);
            await tx.CommitAsync(ct);
        }
        return new OkObjectResult(new { entry.Id, status = "cancelled" });
    }
}
