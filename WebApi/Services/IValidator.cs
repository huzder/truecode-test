namespace WebApi.Services;

public interface IValidator<in TRequest>
{
    IReadOnlyList<RequestValidationError> Validate(TRequest request);
}

public sealed record RequestValidationError(string Field, string Message);
