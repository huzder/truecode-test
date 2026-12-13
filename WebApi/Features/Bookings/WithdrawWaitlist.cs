using DataAccessLayer;
using DataAccessLayer.Repositories;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

public sealed class WithdrawWaitlistController(ISender sender) : ClubController
{
    [HttpPost("/enrollments/waitlist/{id}/cancel")]
    public async Task<IActionResult> Post(long id, CancellationToken ct) =>
        Ok(await sender.Send(new WithdrawWaitlist(CurrentUserId, id), ct));
}

internal sealed record WithdrawWaitlist(long UserId, long Id) : IRequest<Withdrawal>;
internal sealed record Withdrawal(long Id, string Status);

internal sealed class WithdrawWaitlistHandler(ClubDbContext db, BookingRepository bookings,
    TimeProvider clock) : IRequestHandler<WithdrawWaitlist, Withdrawal>
{
    public async Task<Withdrawal> Handle(WithdrawWaitlist command, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (training, entry) = await bookings.LockEntry(command.UserId, command.Id, ct)
            ?? throw ClubRejection.Missing();
        // решение: уже выданную бронь можно отменить только через маршрут отмены брони.
        if (entry.Status == "queue-promoted") throw ClubRejection.Conflict("waitlist-already-promoted");
        if (entry.Status == "queue-cancelled") return new Withdrawal(entry.Id, "cancelled");
        if (entry.Status != "queued") throw ClubRejection.Missing();

        var now = BookingRules.UtcNow(clock);
        entry.Status = "queue-cancelled";
        entry.CancelledAt = now;
        await db.SaveChangesAsync(ct);
        await bookings.Redistribute(training, entry.UserId, 0, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new Withdrawal(entry.Id, "cancelled");
    }
}
