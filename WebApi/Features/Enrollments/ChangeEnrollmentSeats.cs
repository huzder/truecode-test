using System.Data;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.Enrollments;

public sealed record ChangeEnrollmentSeatsRequest(int? Seats);

public sealed record ChangeEnrollmentSeatsCommand(long UserId, long EnrollmentId, int? Seats)
    : IRequest<EnrollmentCardResponse>;

public sealed record EnrollmentCardResponse(long Id, long ClassId, int Seats, string Status, DateTime CreatedAt,
    EnrollmentClassResponse Class, EnrollmentPassResponse Pass);
public sealed record EnrollmentClassResponse(long Id, string Title, DateTime StartsAt, int DurationMinutes,
    bool IsCancelled, EnrollmentRoomResponse Room);
public sealed record EnrollmentRoomResponse(long Id, string Name);
public sealed record EnrollmentPassResponse(long Id, int RemainingVisits, DateOnly ValidUntil);

public sealed class ChangeEnrollmentSeatsHandler(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : IRequestHandler<ChangeEnrollmentSeatsCommand, EnrollmentCardResponse>
{
    public async Task<EnrollmentCardResponse> Handle(ChangeEnrollmentSeatsCommand request, CancellationToken ct)
    {
        if (request.Seats is null || request.Seats < 1)
            throw new ApiProblemException(400, "Invalid request");

        var db = unitOfWork.DbContext;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var enrollment = await unitOfWork.Enrollment.Query().Include(x => x.Class).ThenInclude(x => x.Room)
            .SingleOrDefaultAsync(x => x.Id == request.EnrollmentId && x.UserId == request.UserId, ct);
        if (enrollment is null) throw new ApiProblemException(404, "Enrollment not found");
        var scheduledClass = await unitOfWork.Class.GetWithEnrollmentsAsync(enrollment.ClassId, ct)
            ?? throw new ApiProblemException(404, "Class not found");
        var pass = await unitOfWork.Pass.GetByUserAsync(request.UserId, ct)
            ?? throw Conflict("pass-exhausted");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (scheduledClass.StartsAt <= now) throw Conflict("class-started");
        if (scheduledClass.IsCancelled) throw Conflict("class-cancelled");
        if (enrollment.Status != "active") throw Conflict("enrollment-cancelled");

        var diff = request.Seats.Value - enrollment.Seats;
        if (diff > 0)
        {
            if (scheduledClass.Enrollments.Where(x => x.Status == "active").Sum(x => x.Seats) + diff > scheduledClass.Capacity)
                throw Conflict("capacity-exceeded");
            if (pass.ValidUntil < DateOnly.FromDateTime(now)) throw Conflict("pass-expired");
            if (pass.RemainingVisits < diff) throw Conflict("pass-exhausted");
            pass.RemainingVisits -= diff;
        }
        else if (diff < 0) pass.RemainingVisits -= diff;

        enrollment.Seats = request.Seats.Value;
        await unitOfWork.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(enrollment.Id, enrollment.ClassId, enrollment.Seats, enrollment.Status, enrollment.CreatedAt,
            new(scheduledClass.Id, scheduledClass.Title, scheduledClass.StartsAt, scheduledClass.DurationMinutes,
                scheduledClass.IsCancelled, new(scheduledClass.Room.Id, scheduledClass.Room.Name)),
            new(pass.Id, pass.RemainingVisits, pass.ValidUntil));
    }

    private static ApiProblemException Conflict(string reason) => new(409, "Enrollment conflict", reason);
}
