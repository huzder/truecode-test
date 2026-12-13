using System.ComponentModel.DataAnnotations;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Repositories;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebApi.Controllers;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

public sealed class JoinWaitlistController(ISender sender) : ClubController
{
    [RequireBody]
    [HttpPost("/enrollments/waitlist")]
    public async Task<IActionResult> Post(SeatRequest body,
        [FromHeader(Name = "Idempotency-Key"), Required] string key, CancellationToken ct)
    {
        var result = await sender.Send(new JoinWaitlist(CurrentUserId, key, body), ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}

internal sealed record JoinWaitlist(long UserId, string Key, SeatRequest Body) : IRequest<WaitlistTicket>;
internal sealed record WaitlistTicket(long Id, long ClassId, int Seats, int Position, DateTime CreatedAt);

internal sealed class JoinWaitlistHandler(ClubDbContext db, BookingRepository bookings,
    BookingSubmission submission, TimeProvider clock) : IRequestHandler<JoinWaitlist, WaitlistTicket>
{
    public Task<WaitlistTicket> Handle(JoinWaitlist command, CancellationToken ct)
    {
        return submission.Submit("waitlist-join", command.UserId, command.Key, command.Body, async training =>
        {
            var now = BookingRules.UtcNow(clock);
            BookingRules.RequireOpen(training, now);
            var waiting = db.Enrollments.Where(e => e.ClassId == training.Id && e.Status == "queued");
            if (await waiting.AnyAsync(e => e.UserId == command.UserId, ct))
                throw ClubRejection.Conflict("already-waiting");

            int seats = command.Body.Seats;
            if (seats <= await bookings.Available(training, ct))
                throw ClubRejection.Conflict("seats-available");

            // решение: абонемент проверяется при переводе, сама очередь посещений не резервирует.
            var entry = new Enrollment
            {
                ClassId = training.Id, UserId = command.UserId, Seats = seats, Status = "queued", CreatedAt = now
            };
            db.Enrollments.Add(entry);
            await db.SaveChangesAsync(ct);
            int position = await waiting.CountAsync(e =>
                e.CreatedAt < now || (e.CreatedAt == now && e.Id <= entry.Id), ct);
            return new WaitlistTicket(entry.Id, entry.ClassId, seats, position, now);
        }, ct);
    }
}
