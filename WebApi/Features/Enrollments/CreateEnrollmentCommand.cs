using System.Data;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.Enrollments;

public sealed record CreateEnrollmentCommand(long UserId, long? ClassId, int? Seats, string IdempotencyKey)
    : IRequest<CreateEnrollmentResponse>;

public sealed class CreateEnrollmentHandler : IRequestHandler<CreateEnrollmentCommand, CreateEnrollmentResponse>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public CreateEnrollmentHandler(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<CreateEnrollmentResponse> Handle(CreateEnrollmentCommand request, CancellationToken ct)
    {
        if (request.ClassId is null || request.Seats is null || request.Seats < 1)
        {
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "Invalid request");
        }

        var db = _unitOfWork.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var existing = await _unitOfWork.Enrollment.Query()
            .SingleOrDefaultAsync(x => x.UserId == request.UserId && x.IdempotencyKey == request.IdempotencyKey, ct);

        if (existing is not null)
        {
            if (existing.ClassId != request.ClassId || existing.Seats != request.Seats)
            {
                // решение: повторное использование ключа с другим телом считается конфликтом, чтобы ключ однозначно обозначал операцию.
                throw new ApiProblemException(StatusCodes.Status409Conflict, "Idempotency key reused", "idempotency-key-reused");
            }

            await transaction.CommitAsync(ct);
            return ToResponse(existing);
        }

        var scheduledClass = await _unitOfWork.Class.GetWithEnrollmentsAsync(request.ClassId.Value, ct);
        if (scheduledClass is null)
        {
            throw new ApiProblemException(StatusCodes.Status404NotFound, "Class not found");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (scheduledClass.StartsAt <= now)
        {
            throw Conflict("class-started");
        }

        if (scheduledClass.IsCancelled)
        {
            throw Conflict("class-cancelled");
        }

        if (scheduledClass.Enrollments.Where(x => x.Status == "active").Sum(x => x.Seats) + request.Seats.Value > scheduledClass.Capacity)
        {
            throw Conflict("capacity-exceeded");
        }

        var pass = await _unitOfWork.Pass.GetByUserAsync(request.UserId, ct);
        if (pass is null || pass.RemainingVisits < request.Seats.Value)
        {
            throw Conflict("pass-exhausted");
        }

        if (pass.ValidUntil < DateOnly.FromDateTime(now))
        {
            throw Conflict("pass-expired");
        }

        pass.RemainingVisits -= request.Seats.Value;
        var enrollment = new Enrollment
        {
            UserId = request.UserId,
            ClassId = request.ClassId.Value,
            Seats = request.Seats.Value,
            Status = "active",
            CreatedAt = now,
            IdempotencyKey = request.IdempotencyKey
        };

        await _unitOfWork.Enrollment.CreateAsync(enrollment, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ToResponse(enrollment);
    }

    private static ApiProblemException Conflict(string reason) =>
        new(StatusCodes.Status409Conflict, "Enrollment conflict", reason);

    private static CreateEnrollmentResponse ToResponse(Enrollment enrollment) =>
        new(enrollment.Id, enrollment.ClassId, enrollment.Seats, enrollment.Status, enrollment.CreatedAt);
}
