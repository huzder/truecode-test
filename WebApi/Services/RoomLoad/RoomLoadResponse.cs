using System.Text.Json.Serialization;

namespace WebApi.Services.RoomLoad;

public sealed record RoomLoadResponse(
    IReadOnlyList<RoomLoadItem> Items,
    int Code = StatusCodes.Status200OK) : RequestResponse(Code)
{
    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; init; } = [];
}

public sealed record RoomLoadItem(
    DateOnly Date,
    RoomLoadRoom Room,
    int ClassesCount,
    int TotalCapacity,
    int BookedSeats);

public sealed record RoomLoadRoom(long Id, string Name);
