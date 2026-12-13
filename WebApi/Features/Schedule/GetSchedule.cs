using System.Text;
using System.Text.Json;
using DataAccessLayer.UnitOfWork;
using MediatR;

namespace WebApi.Features.Schedule;

public sealed record GetScheduleQuery(long UserId, DateTimeOffset? From, DateTimeOffset? To, long? RoomId, int? Limit, string? ContinuationToken)
    : IRequest<ScheduleResponse>;

public sealed record ScheduleResponse(IReadOnlyList<ScheduleItemResponse> Items, string? ContinuationToken);
public sealed record ScheduleItemResponse(long ClassId, string Title, DateTime StartsAt, int DurationMinutes, ScheduleRoomResponse Room, int Capacity, int FreeSeats, int MySeats);
public sealed record ScheduleRoomResponse(long Id, string Name);

public sealed class GetScheduleHandler(IUnitOfWork unitOfWork) : IRequestHandler<GetScheduleQuery, ScheduleResponse>
{
    public async Task<ScheduleResponse> Handle(GetScheduleQuery request, CancellationToken ct)
    {
        if (request.From is null || request.To is null)
            throw new ApiProblemException(400, "Invalid request");
        var from = request.From.Value.UtcDateTime;
        var to = request.To.Value.UtcDateTime;
        var limit = request.Limit ?? 20;
        if (to <= from || limit is < 1 or > 100)
            throw new ApiProblemException(400, "Invalid request");

        DateTime? afterStartsAt = null;
        long? afterId = null;
        if (request.ContinuationToken is not null)
        {
            try
            {
                var cursor = JsonSerializer.Deserialize<ScheduleCursor>(Convert.FromBase64String(request.ContinuationToken));
                if (cursor is null || cursor.StartsAt.Kind != DateTimeKind.Utc || cursor.Id < 1)
                    throw new FormatException();
                afterStartsAt = cursor.StartsAt;
                afterId = cursor.Id;
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                throw new ApiProblemException(400, "Invalid request");
            }
        }

        var classes = await unitOfWork.Class.GetSchedulePageAsync(from, to, request.RoomId, afterStartsAt, afterId, limit + 1, ct);
        var hasMore = classes.Count > limit;
        if (hasMore)
            classes.RemoveAt(classes.Count - 1);
        var items = classes.Select(item =>
        {
            var active = item.Enrollments;
            var occupied = active.Sum(x => x.Seats);
            return new ScheduleItemResponse(item.Id, item.Title, item.StartsAt, item.DurationMinutes,
                new(item.Room.Id, item.Room.Name), item.Capacity, Math.Max(0, item.Capacity - occupied),
                active.Where(x => x.UserId == request.UserId).Sum(x => x.Seats));
        }).ToArray();
        var token = hasMore && classes.Count > 0
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new ScheduleCursor(classes[^1].StartsAt, classes[^1].Id))))
            : null;
        return new(items, token);
    }

    private sealed record ScheduleCursor(DateTime StartsAt, long Id);
}
