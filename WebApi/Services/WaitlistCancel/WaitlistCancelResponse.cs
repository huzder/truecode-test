using System.Text.Json.Serialization;

namespace WebApi.Services.WaitlistCancel;

public sealed record WaitlistCancelResponse(long Id) : RequestResponse(StatusCodes.Status200OK)
{
    public string Status => "cancelled";

    [JsonIgnore]
    public IReadOnlyList<RequestValidationError> Errors { get; private init; } = [];

    internal static WaitlistCancelResponse Invalid(IReadOnlyList<RequestValidationError> errors) =>
        Failure(StatusCodes.Status400BadRequest) with { Errors = errors };

    internal static WaitlistCancelResponse Failure(int code, string? reason = null) =>
        new(default(long)) { Code = code, Reason = reason };
}
