using DataAccessLayer.Repositories;

namespace WebApi.Services.Schedule;

public sealed class ScheduleHandler(IValidator<ScheduleRequest> validator, FitnessReadRepository repository)
    : RequestHandlerBase<ScheduleRequest, ScheduleResponse>(validator)
{
    protected override async Task<ScheduleResponse> ExecuteAsync(ScheduleRequest request, CancellationToken ct)
    {
        var rows = await repository.GetScheduleAsync(
            request.From, request.To, request.RoomId, request.UserId,
            request.Limit + 1, ScheduleCursor.Read(request), ct);

        var items = rows.Take(request.Limit)
            .Select(x => new ScheduleItem(
                x.ClassId, x.Title, x.StartsAt, x.DurationMinutes, new ScheduleRoom(x.RoomId, x.RoomName),
                x.Capacity, Math.Max(0, x.Capacity - x.BookedSeats), x.MySeats))
            .ToArray();

        var continuationToken = rows.Count > request.Limit
            ? ScheduleCursor.Write(request, rows[request.Limit - 1])
            : null;
        return new ScheduleResponse(items, continuationToken);
    }

    protected override ScheduleResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        new([], null, StatusCodes.Status400BadRequest) { Errors = errors };
}
