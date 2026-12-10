using System.Text.Json.Serialization;
using DataAccessLayer.Entities;

namespace WebApi.Services.EnrollmentDetails;

public record EnrollmentDetailsResponse(
    long Id,
    string Status,
    int Seats,
    DateTime CreatedAt,
    EnrollmentClass Class,
    EnrollmentPass Pass,
    int Code = StatusCodes.Status200OK,
    string? Reason = null) : RequestResponse(Code, Reason)
{
    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; init; } = [];

    public static EnrollmentDetailsResponse Create(Enrollment enrollment, Class trainingClass, Room room, Pass pass) =>
        new(enrollment.Id, enrollment.Status, enrollment.Seats, enrollment.CreatedAt,
            new EnrollmentClass(trainingClass.Id, trainingClass.Title, trainingClass.StartsAt,
                trainingClass.DurationMinutes, trainingClass.IsCancelled, new EnrollmentRoom(room.Id, room.Name)),
            new EnrollmentPass(pass.RemainingVisits, pass.ValidUntil));

    internal static EnrollmentDetailsResponse Failure(
        int code, string? reason = null, IReadOnlyList<RequestValidationError>? errors = null) =>
        new(0, string.Empty, 0, default, null!, null!, code, reason) { Errors = errors ?? [] };
}

public sealed record EnrollmentClass(
    long Id,
    string Title,
    DateTime StartsAt,
    int DurationMinutes,
    bool IsCancelled,
    EnrollmentRoom Room);

public sealed record EnrollmentRoom(long Id, string Name);

public sealed record EnrollmentPass(int RemainingVisits, DateOnly ValidUntil);
