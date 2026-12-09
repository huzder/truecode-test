namespace WebApi.Services.RoomLoad;

public sealed class RoomLoadValidator : IValidator<RoomLoadRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(RoomLoadRequest request) =>
        request.To < request.From
            ? [new(nameof(request.To), "The end date must not precede the start date.")]
            : [];
}
