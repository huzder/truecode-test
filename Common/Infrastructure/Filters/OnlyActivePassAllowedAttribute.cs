using Common.Infrastructure.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Common.Infrastructure.Filters;

[AttributeUsage(AttributeTargets.Method)]
public sealed class OnlyActivePassAllowedAttribute : TypeFilterAttribute
{
    public OnlyActivePassAllowedAttribute() : base(typeof(ActivePassFilter))
    {
    }

    private sealed class ActivePassFilter(ProblemDetailsFactory problemDetailsFactory) : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            if (!AuthenticatedUser.TryGetId(context.HttpContext.User, out _))
            {
                context.Result = new ChallengeResult();
                return;
            }

            if (!context.HttpContext.HasActivePass())
            {
                var problem = problemDetailsFactory.CreateProblemDetails(context.HttpContext, StatusCodes.Status409Conflict);
                problem.Extensions["reason"] = "pass-expired";
                context.Result = new ObjectResult(problem) { StatusCode = problem.Status };
            }
        }

        public void OnActionExecuted(ActionExecutedContext context)
        {
        }
    }
}
