using DataAccessLayer.UnitOfWork;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using WebApi.Auth;

namespace WebApi.Filters;

[AttributeUsage(AttributeTargets.Method)]
public sealed class OnlyActivePassAllowedAttribute : TypeFilterAttribute
{
    public OnlyActivePassAllowedAttribute() : base(typeof(ActivePassFilter))
    {
    }

    private sealed class ActivePassFilter(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        ProblemDetailsFactory problemDetailsFactory) : IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (!AuthenticatedUser.TryGetId(context.HttpContext.User, out var userId))
            {
                context.Result = new ChallengeResult();
                return;
            }

            var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            var pass = await unitOfWork.Pass.GetByUserAsync(userId, context.HttpContext.RequestAborted);

            // решение: отсутствие абонемента трактуем как отсутствие действующего абонемента.
            if (pass is null || pass.ValidUntil < today)
            {
                var problem = problemDetailsFactory.CreateProblemDetails(context.HttpContext, StatusCodes.Status409Conflict);
                problem.Extensions["reason"] = "pass-expired";
                context.Result = new ObjectResult(problem) { StatusCode = problem.Status };
                return;
            }

            await next();
        }
    }
}
