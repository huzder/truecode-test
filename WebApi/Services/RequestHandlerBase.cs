using System.ComponentModel.DataAnnotations;

namespace WebApi.Services;

public abstract class RequestHandlerBase<TRequest, TResponse>(IValidator<TRequest> validator)
    where TRequest : class
    where TResponse : class
{
    public async Task<TResponse> HandleAsync(TRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = Validate(request);
        var result = errors.Count == 0 ? await ExecuteAsync(request, ct) : null;
        return CreateResponse(result, errors);
    }

    protected abstract Task<TResponse> ExecuteAsync(TRequest request, CancellationToken ct);

    protected abstract TResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors);

    private IReadOnlyList<RequestValidationError> Validate(TRequest request)
    {
        var errors = new List<ValidationResult>();
        if (Validator.TryValidateObject(request, new ValidationContext(request), errors, validateAllProperties: true))
            return validator.Validate(request);

        return errors.SelectMany(error => error.MemberNames.DefaultIfEmpty(string.Empty)
            .Select(field => new RequestValidationError(field, error.ErrorMessage!)))
            .ToArray();
    }

    private TResponse CreateResponse(TResponse? result, IReadOnlyList<RequestValidationError> errors) =>
        result ?? CreateInvalidResponse(errors);
}
