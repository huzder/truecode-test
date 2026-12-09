using DataAccessLayer.Repositories;

namespace WebApi.Services.EnrollmentDetails;

public sealed class EnrollmentDetailsHandler(
    IValidator<EnrollmentDetailsRequest> validator,
    FitnessReadRepository repository) : RequestHandlerBase<EnrollmentDetailsRequest, EnrollmentDetailsResponse>(validator)
{
    protected override async Task<EnrollmentDetailsResponse> ExecuteAsync(
        EnrollmentDetailsRequest request, CancellationToken ct)
    {
        // решение: карточка читается одним запросом к базе, чтобы все брони сразу показывали актуальный остаток абонемента.
        var card = await repository.GetEnrollmentCardAsync(request.EnrollmentId, request.UserId, ct);
        return card is null
            ? EnrollmentDetailsResponse.Failure(StatusCodes.Status404NotFound)
            : EnrollmentDetailsResponse.Create(card.Enrollment, card.Class, card.Room, card.Pass);
    }

    protected override EnrollmentDetailsResponse CreateInvalidResponse(IReadOnlyList<RequestValidationError> errors) =>
        EnrollmentDetailsResponse.Failure(StatusCodes.Status400BadRequest, errors: errors);
}
