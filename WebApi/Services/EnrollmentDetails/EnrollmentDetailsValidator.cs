namespace WebApi.Services.EnrollmentDetails;

public sealed class EnrollmentDetailsValidator : IValidator<EnrollmentDetailsRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(EnrollmentDetailsRequest request) =>
        request.UserId > 0
            ? []
            : [new(nameof(request.UserId), "The request requires an authenticated user.")];
}
