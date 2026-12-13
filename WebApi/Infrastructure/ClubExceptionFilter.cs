using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace WebApi.Infrastructure;

public sealed class ClubRejection(int status, string title, string? reason = null) : Exception(title)
{
    public int Status { get; } = status;
    public string? Reason { get; } = reason;

    public static ClubRejection Missing() => new(404, "Not found");
    public static ClubRejection Conflict(string reason) => new(409, "Conflict", reason);
}

public sealed class ClubExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not ClubRejection error) return;
        var problem = new ProblemDetails { Title = error.Message, Status = error.Status };
        if (error.Reason is not null) problem.Extensions["reason"] = error.Reason;
        context.Result = new ObjectResult(problem)
        {
            StatusCode = error.Status,
            ContentTypes = { "application/problem+json" }
        };
        context.ExceptionHandled = true;
    }
}
