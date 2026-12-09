using System.Text.Json.Serialization;

namespace WebApi.Services.EnrollmentCancel;

public sealed record EnrollmentCancelResponse : RequestResponse
{
    private EnrollmentCancelResponse(int code, string? reason = null) : base(code, reason)
    {
    }

    public long Id { get; private init; }

    public string Status { get; } = "cancelled";

    public int RefundedVisits { get; private init; }

    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; private init; } = [];

    internal static EnrollmentCancelResponse Cancelled(long id, int refundedVisits) =>
        new(StatusCodes.Status200OK) { Id = id, RefundedVisits = refundedVisits };

    internal static EnrollmentCancelResponse Invalid(IReadOnlyList<RequestValidationError> errors) =>
        new(StatusCodes.Status400BadRequest) { Errors = errors };

    internal static EnrollmentCancelResponse NotFound() => new(StatusCodes.Status404NotFound);

    internal static EnrollmentCancelResponse Started() => new(StatusCodes.Status409Conflict, "class-started");
}
