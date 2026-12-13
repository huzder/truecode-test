using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class ChangeSize(ClubDbContext db, BookingStore store)
    : IRequestHandler<ChangeEnrollmentSeats, IActionResult>
{
    public async Task<IActionResult> Handle(ChangeEnrollmentSeats request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await store.FindLocked(request.Id, request.UserId, ct);
        if (row == null) return ClubProblems.Create(404);
        var (entry, training) = row.Value;
        if (entry.Status == "cancelled") return ClubProblems.Create(409, "enrollment-cancelled");
        if (entry.Status != "active") return ClubProblems.Create(404);
        if (store.Unavailable(training) is string reason) return ClubProblems.Create(409, reason);

        var delta = request.Seats - entry.Seats;
        if (delta > 0 && await store.Reserve(training, entry.UserId, delta, ct) is string conflict)
            return ClubProblems.Create(409, conflict);
        if (delta < 0)
        {
            var balance = await store.LockBalance(entry.UserId, ct);
            balance.RemainingVisits -= delta;
        }
        entry.Seats = request.Seats;
        await db.SaveChangesAsync(ct);
        var card = await store.Card(entry.Id, entry.UserId, ct);
        await tx.CommitAsync(ct);
        return card;
    }
}
