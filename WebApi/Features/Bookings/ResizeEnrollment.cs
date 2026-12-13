using System.ComponentModel.DataAnnotations;
using DataAccessLayer;
using DataAccessLayer.Repositories;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

public sealed class ResizeEnrollmentController(ISender sender) : ClubController
{
    public sealed record ResizeRequest([Range(1, int.MaxValue)] int Seats);

    [RequireBody]
    [HttpPost("/enrollments/{id}/seats")]
    public async Task<IActionResult> Post(long id, ResizeRequest body, CancellationToken ct) =>
        Ok(await sender.Send(new ResizeEnrollment(CurrentUserId, id, body.Seats), ct));
}

internal sealed record ResizeEnrollment(long UserId, long Id, int Seats) : IRequest<BookingCard>;

internal sealed class ResizeEnrollmentHandler(ClubDbContext db, BookingRepository bookings,
    TimeProvider clock) : IRequestHandler<ResizeEnrollment, BookingCard>
{
    public async Task<BookingCard> Handle(ResizeEnrollment command, CancellationToken ct)
    {
        var now = BookingRules.UtcNow(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (training, entry) = await bookings.LockEntry(command.UserId, command.Id, ct)
            ?? throw ClubRejection.Missing();
        if (entry.Status == "cancelled") throw ClubRejection.Conflict("enrollment-cancelled");
        if (entry.Status != "active") throw ClubRejection.Missing();
        BookingRules.RequireOpen(training, now);

        int difference = command.Seats - entry.Seats;
        if (difference > 0)
        {
            if (difference > await bookings.Available(training, ct)) throw ClubRejection.Conflict("capacity-exceeded");
            BookingRules.Debit(await bookings.LockPass(command.UserId, ct), difference, now);
        }
        entry.Seats = command.Seats;
        await db.SaveChangesAsync(ct);
        if (difference < 0)
        {
            await bookings.Redistribute(training, entry.UserId, -difference, now, ct);
            await db.SaveChangesAsync(ct);
        }
        var card = await BookingCard.Read(db, command.UserId, command.Id, ct);
        await transaction.CommitAsync(ct);
        return card;
    }
}
