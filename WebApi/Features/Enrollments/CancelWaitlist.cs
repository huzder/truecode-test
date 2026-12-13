using System.Data;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Features.Enrollments;

public sealed record CancelWaitlistCommand(long UserId, long WaitlistEntryId) : IRequest<CancelWaitlistResponse>;

public sealed record CancelWaitlistResponse(long Id, string Status);

public sealed class CancelWaitlistHandler(IUnitOfWork unitOfWork)
    : IRequestHandler<CancelWaitlistCommand, CancelWaitlistResponse>
{
    public async Task<CancelWaitlistResponse> Handle(CancelWaitlistCommand request, CancellationToken ct)
    {
        var db = unitOfWork.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var entry = await db.Set<WaitlistEntry>()
            .SingleOrDefaultAsync(x => x.Id == request.WaitlistEntryId && x.UserId == request.UserId, ct);

        if (entry is null || entry.Status == "promoted")
        {
            throw new ApiProblemException(StatusCodes.Status404NotFound, "Waitlist entry not found");
        }

        if (entry.Status == "waiting")
        {
            entry.Status = "cancelled";
            await unitOfWork.SaveChangesAsync(ct);
        }

        // решение: завершённые записи очереди сохраняются для идемпотентного повтора; продвинутую запись нельзя отменять через очередь.
        await transaction.CommitAsync(ct);
        return new CancelWaitlistResponse(entry.Id, "cancelled");
    }
}
