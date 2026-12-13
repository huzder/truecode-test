using System.Data;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.Enrollments;

public sealed record CancelEnrollmentCommand(long UserId, long EnrollmentId) : IRequest<CancelEnrollmentResponse>;

public sealed record CancelEnrollmentResponse(long Id, string Status, int RefundedVisits);

public sealed class CancelEnrollmentHandler(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : IRequestHandler<CancelEnrollmentCommand, CancelEnrollmentResponse>
{
    public async Task<CancelEnrollmentResponse> Handle(CancelEnrollmentCommand request, CancellationToken ct)
    {
        var db = unitOfWork.DbContext;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var enrollment = await unitOfWork.Enrollment.Query()
            .SingleOrDefaultAsync(x => x.Id == request.EnrollmentId && x.UserId == request.UserId, ct);
        if (enrollment is null) throw new ApiProblemException(404, "Enrollment not found");
        if (enrollment.Status == "cancelled")
        {
            await tx.CommitAsync(ct);
            return new(enrollment.Id, enrollment.Status, enrollment.RefundedVisits);
        }

        var scheduledClass = await unitOfWork.Class.GetWithEnrollmentsAsync(enrollment.ClassId, ct)
            ?? throw new ApiProblemException(404, "Class not found");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (!scheduledClass.IsCancelled && scheduledClass.StartsAt <= now)
            throw new ApiProblemException(409, "Enrollment conflict", "class-started");

        var refund = scheduledClass.IsCancelled || scheduledClass.StartsAt - now >= TimeSpan.FromHours(2)
            ? enrollment.Seats
            : 0;
        if (refund > 0)
        {
            var pass = await unitOfWork.Pass.GetByUserAsync(request.UserId, ct);
            if (pass is not null) pass.RemainingVisits += refund;
        }

        enrollment.Status = "cancelled";
        enrollment.CancelledAt = now;
        enrollment.RefundedVisits = refund;
        var occupied = scheduledClass.Enrollments.Where(x => x.Status == "active").Sum(x => x.Seats);
        var available = scheduledClass.Capacity - occupied;
        var waiting = await db.Set<WaitlistEntry>()
            .Where(x => x.ClassId == scheduledClass.Id && x.Status == "waiting")
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct);
        // решение: продвижение идёт строго FIFO; если первая запись не помещается или её абонемент не покрывает места, очередь ждёт следующего освобождения.
        foreach (var entry in waiting)
        {
            if (entry.Seats > available) break;
            var waitingPass = await unitOfWork.Pass.GetByUserAsync(entry.UserId, ct);
            if (waitingPass is null || waitingPass.RemainingVisits < entry.Seats) break;
            waitingPass.RemainingVisits -= entry.Seats;
            entry.Status = "promoted";
            db.Set<Enrollment>().Add(new Enrollment
            {
                UserId = entry.UserId,
                ClassId = entry.ClassId,
                Seats = entry.Seats,
                Status = "active",
                CreatedAt = now
            });
            available -= entry.Seats;
        }
        await unitOfWork.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(enrollment.Id, enrollment.Status, refund);
    }
}
