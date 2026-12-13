using DataAccessLayer;
using DataAccessLayer.Repositories;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

public sealed class CancelEnrollmentController(ISender sender) : ClubController
{
    [HttpPost("/enrollments/{id}/cancel")]
    public async Task<IActionResult> Post(long id, CancellationToken ct) =>
        Ok(await sender.Send(new CancelEnrollment(CurrentUserId, id), ct));
}

internal sealed record CancelEnrollment(long UserId, long Id) : IRequest<Cancellation>;
internal sealed record Cancellation(long Id, string Status, int RefundedVisits);

internal sealed class CancelEnrollmentHandler(ClubDbContext db, BookingRepository bookings,
    TimeProvider clock) : IRequestHandler<CancelEnrollment, Cancellation>
{
    public async Task<Cancellation> Handle(CancelEnrollment command, CancellationToken ct)
    {
        var now = BookingRules.UtcNow(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (training, entry) = await bookings.LockEntry(command.UserId, command.Id, ct)
            ?? throw ClubRejection.Missing();
        if (entry.Status == "cancelled") return new Cancellation(entry.Id, entry.Status, entry.RefundedVisits);
        if (entry.Status != "active") throw ClubRejection.Missing();
        if (!training.IsCancelled && training.StartsAt <= now) throw ClubRejection.Conflict("class-started");

        entry.Status = "cancelled";
        entry.CancelledAt = now;
        entry.RefundedVisits = training.IsCancelled || training.StartsAt - now >= TimeSpan.FromHours(2)
            ? entry.Seats : 0;
        await db.SaveChangesAsync(ct);
        await bookings.Redistribute(training, entry.UserId, entry.RefundedVisits, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new Cancellation(entry.Id, entry.Status, entry.RefundedVisits);
    }
}
