using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.ClubEndpoints;

namespace WebApi.Controllers;

[ApiController]
[Authorize]
[ClubEndpoint]
public sealed class ClubController(ISender sender) : BaseApiController
{
    [HttpPost("/enrollments")]
    public Task<IActionResult> Create([FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow), Required] SeatsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        SendCreation(key, value => new CreateEnrollment(CurrentUserId, value, body.ClassId, body.Seats), ct);

    [HttpPost("/enrollments/{id}/seats")]
    public Task<IActionResult> ChangeSeats([FromRoute] long id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow), Required] ChangeSeatsBody body,
        CancellationToken ct) =>
        sender.Send(new ChangeEnrollmentSeats(CurrentUserId, id, body.Seats), ct);

    [HttpPost("/enrollments/{id}/cancel")]
    public Task<IActionResult> Cancel([FromRoute] long id, CancellationToken ct) =>
        sender.Send(new CancelEnrollment(CurrentUserId, id), ct);

    [HttpGet("/enrollments/{id}")]
    public Task<IActionResult> Read([FromRoute] long id, CancellationToken ct) =>
        sender.Send(new ReadEnrollment(CurrentUserId, id), ct);

    [HttpGet("/schedule")]
    public Task<IActionResult> Schedule([FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] long? roomId, [FromQuery, Range(1, 100)] int limit = 20,
        [FromQuery] string? continuationToken = null, CancellationToken ct = default)
    {
        if (!ClubTime.TryReadInstant(from, out var start) ||
            !ClubTime.TryReadInstant(to, out var end) || end <= start)
        {
            return Task.FromResult<IActionResult>(ClubProblems.Create(400, detail: "Invalid schedule period."));
        }

        if (roomId is null && Request.Query.ContainsKey(nameof(roomId)) ||
            continuationToken is null && Request.Query.ContainsKey(nameof(continuationToken)))
        {
            return Task.FromResult<IActionResult>(ClubProblems.Create(400, detail: "Invalid schedule filter."));
        }

        return sender.Send(new ReadSchedule(CurrentUserId, start, end, roomId, limit, continuationToken), ct);
    }

    [Authorize(Roles = AdminRole)]
    [HttpGet("/analytics/load")]
    public Task<IActionResult> RoomLoad([FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] long? roomId, CancellationToken ct)
    {
        if (!ClubTime.TryReadDate(from, out var start) || !ClubTime.TryReadDate(to, out var end) || end < start)
        {
            return Task.FromResult<IActionResult>(ClubProblems.Create(400, detail: "Invalid analytics period."));
        }

        if (roomId is null && Request.Query.ContainsKey(nameof(roomId)))
        {
            return Task.FromResult<IActionResult>(ClubProblems.Create(400, detail: "Invalid room filter."));
        }

        return sender.Send(new ReadRoomLoad(start, end, roomId), ct);
    }

    [HttpPost("/enrollments/waitlist")]
    public Task<IActionResult> Waitlist([FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow), Required] SeatsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        SendCreation(key, value => new JoinWaitlist(CurrentUserId, value, body.ClassId, body.Seats), ct);

    [HttpPost("/enrollments/waitlist/{id}/cancel")]
    public Task<IActionResult> CancelWaitlist([FromRoute] long id, CancellationToken ct) =>
        sender.Send(new LeaveWaitlist(CurrentUserId, id), ct);

    private Task<IActionResult> SendCreation(string? key, Func<string, IClubRequest> request, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(key)
            ? Task.FromResult<IActionResult>(ClubProblems.Create(400, detail: "Idempotency-Key is required."))
            : sender.Send<IActionResult>(request(key), ct);
}
