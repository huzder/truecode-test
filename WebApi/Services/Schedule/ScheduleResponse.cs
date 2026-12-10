using System.Text.Json.Serialization;

namespace WebApi.Services.Schedule;

public sealed record ScheduleResponse(
    IReadOnlyList<ScheduleItem> Items,
    string? ContinuationToken,
    int Code = StatusCodes.Status200OK) : RequestResponse(Code)
{
    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; init; } = [];
}

public sealed record ScheduleItem(
    long ClassId,
    string Title,
    DateTime StartsAt,
    int DurationMinutes,
    ScheduleRoom Room,
    int Capacity,
    int FreeSeats,
    int MySeats);

public sealed record ScheduleRoom(long Id, string Name);
