namespace WebApi.Services.Schedule;

public sealed class ScheduleValidator : IValidator<ScheduleRequest>
{
    public IReadOnlyList<RequestValidationError> Validate(ScheduleRequest request)
    {
        if (request.From >= request.To)
        {
            return [new(nameof(request.To), "The end must be later than the start.")];
        }

        if (request.ContinuationToken is not null && ScheduleCursor.Read(request) is null)
        {
            return [new(nameof(request.ContinuationToken), "The token is invalid for this schedule query.")];
        }

        return [];
    }
}
