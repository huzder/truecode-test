using DataAccessLayer.UnitOfWork;
using MediatR;

namespace WebApi.Features.Analytics;

public sealed record GetRoomLoadQuery(DateOnly? From, DateOnly? To, long? RoomId) : IRequest<RoomLoadResponse>;
public sealed record RoomLoadResponse(IReadOnlyList<RoomLoadItemResponse> Items);
public sealed record RoomLoadItemResponse(DateOnly Date, RoomLoadRoomResponse Room, int ClassesCount, int TotalCapacity, int BookedSeats);
public sealed record RoomLoadRoomResponse(long Id, string Name);

public sealed class GetRoomLoadHandler(IUnitOfWork unitOfWork) : IRequestHandler<GetRoomLoadQuery, RoomLoadResponse>
{
    public async Task<RoomLoadResponse> Handle(GetRoomLoadQuery request, CancellationToken ct)
    {
        if (request.From is null || request.To is null || request.To < request.From || request.To == DateOnly.MaxValue || request.RoomId is < 1)
            throw new ApiProblemException(400, "Invalid request");

        var from = DateTime.SpecifyKind(request.From.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var toExclusive = DateTime.SpecifyKind(request.To.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var classes = await unitOfWork.Class.GetLoadClassesAsync(from, toExclusive, request.RoomId, ct);
        var items = classes
            .GroupBy(item => new { Date = DateOnly.FromDateTime(item.StartsAt), item.RoomId, item.Room.Name })
            .OrderBy(group => group.Key.Date).ThenBy(group => group.Key.RoomId)
            .Select(group => new RoomLoadItemResponse(
                group.Key.Date,
                new RoomLoadRoomResponse(group.Key.RoomId, group.Key.Name),
                group.Count(),
                group.Sum(item => item.Capacity),
                group.Sum(item => item.Enrollments.Where(enrollment => enrollment.Status == "active").Sum(enrollment => enrollment.Seats))))
            .ToArray();

        return new RoomLoadResponse(items);
    }
}
