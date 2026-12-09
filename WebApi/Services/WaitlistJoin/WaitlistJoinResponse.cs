using System.Text.Json.Serialization;

namespace WebApi.Services.WaitlistJoin;

public sealed record WaitlistJoinResponse(long Id, long ClassId, int Seats, int Position, DateTime CreatedAt)
    : RequestResponse(StatusCodes.Status201Created)
{
    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; private init; } = [];

    internal static WaitlistJoinResponse Invalid(IReadOnlyList<RequestValidationError> errors) =>
        Failure(StatusCodes.Status400BadRequest) with { Errors = errors };

    internal static WaitlistJoinResponse Failure(int code, string? reason = null) =>
        new(default, default, default, default, default) { Code = code, Reason = reason };
}
