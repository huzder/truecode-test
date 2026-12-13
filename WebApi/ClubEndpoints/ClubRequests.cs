using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.ClubEndpoints;

public record SeatsBody(
    [property: JsonRequired, JsonNumberHandling(JsonNumberHandling.Strict)] long ClassId,
    [param: Range(1, int.MaxValue)]
    [property: JsonRequired, JsonNumberHandling(JsonNumberHandling.Strict)] int Seats);

public record ChangeSeatsBody(
    [param: Range(1, int.MaxValue)]
    [property: JsonRequired, JsonNumberHandling(JsonNumberHandling.Strict)] int Seats);

public interface IClubRequest : IRequest<IActionResult>;

public interface IIdempotentClubRequest : IClubRequest
{
    long UserId { get; }
    string Key { get; }
    long ClassId { get; }
    int Seats { get; }
    string Operation { get; }
}

public record CreateEnrollment(long UserId, string Key, long ClassId, int Seats) : IIdempotentClubRequest
{
    public string Operation => "enrollment";
}

public record JoinWaitlist(long UserId, string Key, long ClassId, int Seats) : IIdempotentClubRequest
{
    public string Operation => "waitlist";
}

public record ChangeEnrollmentSeats(long UserId, long Id, int Seats) : IClubRequest;
public record CancelEnrollment(long UserId, long Id) : IClubRequest;
public record ReadEnrollment(long UserId, long Id) : IClubRequest;
public record LeaveWaitlist(long UserId, long Id) : IClubRequest;
public record ReadSchedule(long UserId, DateTime From, DateTime To, long? RoomId, int Limit,
    string? ContinuationToken) : IClubRequest;
public record ReadRoomLoad(DateOnly From, DateOnly To, long? RoomId) : IClubRequest;
