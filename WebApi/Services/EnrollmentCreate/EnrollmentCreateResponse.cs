using System.Text.Json.Serialization;

namespace WebApi.Services.EnrollmentCreate;

public sealed record EnrollmentCreateResponse(long Id, long ClassId, int Seats, DateTime CreatedAt)
    : RequestResponse(StatusCodes.Status201Created)
{
    public string Status { get; } = "active";

    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; private init; } = [];

    internal static EnrollmentCreateResponse Created(long id, long classId, int seats, DateTime createdAt) =>
        new(id, classId, seats, createdAt);

    internal static EnrollmentCreateResponse Invalid(IReadOnlyList<RequestValidationError> errors) =>
        new(default, default, default, default) { Code = StatusCodes.Status400BadRequest, Errors = errors };

    internal static EnrollmentCreateResponse NotFound() =>
        new(default, default, default, default) { Code = StatusCodes.Status404NotFound };

    internal static EnrollmentCreateResponse Conflict(string reason) =>
        new(default, default, default, default) { Code = StatusCodes.Status409Conflict, Reason = reason };
}
