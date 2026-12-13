using DataAccessLayer;
using DataAccessLayer.Entities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace WebApi.ClubEndpoints;

internal sealed class CreateBooking(ClubDbContext db, BookingStore store)
    : IRequestHandler<CreateEnrollment, IActionResult>
{
    public async Task<IActionResult> Handle(CreateEnrollment request, CancellationToken ct)
    {
        var training = await store.Lock(request.ClassId, ct);
        if (training is null) return ClubProblems.Create(404);
        var failure = store.Unavailable(training) ?? await store.Reserve(training, request.UserId, request.Seats, ct);
        if (failure != null) return ClubProblems.Create(409, failure);

        var booking = new Enrollment
        {
            ClassId = training.Id, UserId = request.UserId, Seats = request.Seats,
            Status = "active", CreatedAt = store.Now
        };
        db.Enrollments.Add(booking);
        await db.SaveChangesAsync(ct);
        return new ObjectResult(new { booking.Id, booking.ClassId, booking.Seats, booking.Status, booking.CreatedAt })
        {
            StatusCode = StatusCodes.Status201Created
        };
    }
}
