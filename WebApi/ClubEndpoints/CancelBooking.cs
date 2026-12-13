using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class CancelBooking(ClubDbContext db, BookingStore store)
    : IRequestHandler<CancelEnrollment, IActionResult>
{
    public async Task<IActionResult> Handle(CancelEnrollment request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await store.FindLocked(request.Id, request.UserId, ct);
        if (row == null) return ClubProblems.Create(404);
        var (entry, training) = row.Value;
        if (entry.Status == "cancelled") return Reply(entry);
        if (entry.Status != "active") return ClubProblems.Create(404);
        if (!training.IsCancelled && training.StartsAt <= store.Now)
            return ClubProblems.Create(409, "class-started");

        entry.Status = "cancelled";
        entry.CancelledAt = store.Now;
        entry.RefundedVisits = training.IsCancelled || training.StartsAt - store.Now >= TimeSpan.FromHours(2)
            ? entry.Seats : 0;
        await db.SaveChangesAsync(ct);
        await store.Release(training, entry.UserId, entry.RefundedVisits, ct);
        await tx.CommitAsync(ct);
        return Reply(entry);
    }

    private static OkObjectResult Reply(Enrollment e) => new(new { e.Id, e.Status, e.RefundedVisits });
}
