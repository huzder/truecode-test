using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.ClubEndpoints;

public static class ClubProblems
{
    public static ObjectResult Create(int status, string? reason = null, string? detail = null)
    {
        var problem = new ProblemDetails { Status = status, Title = ReasonPhrases.GetReasonPhrase(status), Detail = detail };
        if (reason is not null)
        {
            problem.Extensions["reason"] = reason;
        }

        var result = new ObjectResult(problem) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}
