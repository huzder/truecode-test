using System.Data;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.Enrollments;

public sealed record JoinWaitlistRequest(long? ClassId, int? Seats);

public sealed record JoinWaitlistCommand(long UserId, long? ClassId, int? Seats, string IdempotencyKey)
    : IRequest<JoinWaitlistResponse>;

public sealed record JoinWaitlistResponse(long Id, long ClassId, int Seats, int Position, DateTime CreatedAt);

public sealed class JoinWaitlistHandler : IRequestHandler<JoinWaitlistCommand, JoinWaitlistResponse>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public JoinWaitlistHandler(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<JoinWaitlistResponse> Handle(JoinWaitlistCommand request, CancellationToken ct)
    {
        if (request.ClassId is null || request.Seats is null || request.Seats < 1 || string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "Invalid request");
        }

        var db = _unitOfWork.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var waitlist = db.Set<WaitlistEntry>();
        var existing = await waitlist.SingleOrDefaultAsync(
            x => x.UserId == request.UserId && x.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing is not null)
        {
            if (existing.ClassId != request.ClassId || existing.Seats != request.Seats)
            {
                throw new ApiProblemException(StatusCodes.Status409Conflict, "Idempotency key reused", "idempotency-key-reused");
            }

            var existingPosition = await waitlist.CountAsync(
                x => x.ClassId == existing.ClassId && x.Status == "waiting" &&
                    (x.CreatedAt < existing.CreatedAt || (x.CreatedAt == existing.CreatedAt && x.Id <= existing.Id)), ct);
            await transaction.CommitAsync(ct);
            return ToResponse(existing, existingPosition);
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

        var bookedSeats = scheduledClass.Enrollments.Where(x => x.Status == "active").Sum(x => x.Seats);
        if (scheduledClass.Capacity - bookedSeats >= request.Seats.Value)
        {
            throw Conflict("seats-available");
        }

        if (await waitlist.AnyAsync(x => x.UserId == request.UserId && x.ClassId == request.ClassId && x.Status == "waiting", ct))
        {
            throw Conflict("already-waiting");
        }

        var position = await waitlist.CountAsync(
            x => x.ClassId == request.ClassId && x.Status == "waiting", ct) + 1;
        var entry = new WaitlistEntry
        {
            UserId = request.UserId,
            ClassId = request.ClassId.Value,
            Seats = request.Seats.Value,
            CreatedAt = now,
            Status = "waiting",
            IdempotencyKey = request.IdempotencyKey
        };
        waitlist.Add(entry);
        await _unitOfWork.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToResponse(entry, position);
    }

    private static ApiProblemException Conflict(string reason) =>
        new(StatusCodes.Status409Conflict, "Waitlist conflict", reason);

    private static JoinWaitlistResponse ToResponse(WaitlistEntry entry, int position) =>
        new(entry.Id, entry.ClassId, entry.Seats, position, entry.CreatedAt);
}
