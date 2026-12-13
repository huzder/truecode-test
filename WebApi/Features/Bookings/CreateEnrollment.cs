using System.ComponentModel.DataAnnotations;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Repositories;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using WebApi.Controllers;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

public sealed class CreateEnrollmentController(ISender sender) : ClubController
{
    [RequireBody]
    [HttpPost("/enrollments")]
    public async Task<IActionResult> Post(SeatRequest body,
        [FromHeader(Name = "Idempotency-Key"), Required] string key, CancellationToken ct)
    {
        var result = await sender.Send(new CreateEnrollment(CurrentUserId, key, body), ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}

internal sealed record CreateEnrollment(long UserId, string Key, SeatRequest Body) : IRequest<EnrollmentCreated>;
internal sealed record EnrollmentCreated(long Id, long ClassId, int Seats, string Status, DateTime CreatedAt);

internal sealed class CreateEnrollmentHandler(ClubDbContext db, BookingRepository bookings,
    BookingSubmission submission, TimeProvider clock) : IRequestHandler<CreateEnrollment, EnrollmentCreated>
{
    public Task<EnrollmentCreated> Handle(CreateEnrollment command, CancellationToken ct)
    {
        var now = BookingRules.UtcNow(clock);
        return submission.Submit("enrollment-create", command.UserId, command.Key, command.Body, async training =>
        {
            BookingRules.RequireOpen(training, now);
            int seats = command.Body.Seats;
            if (seats > await bookings.Available(training, ct)) throw ClubRejection.Conflict("capacity-exceeded");
            var pass = await bookings.LockPass(command.UserId, ct);
            BookingRules.Debit(pass, seats, now);

            var entry = new Enrollment
            {
                ClassId = training.Id, UserId = command.UserId, Seats = seats, Status = "active", CreatedAt = now
            };
            db.Enrollments.Add(entry);
            await db.SaveChangesAsync(ct);
            return new EnrollmentCreated(entry.Id, entry.ClassId, seats, entry.Status, now);
        }, ct);
    }
}
