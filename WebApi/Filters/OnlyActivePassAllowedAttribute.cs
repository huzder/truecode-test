using Common.Infrastructure;
using Common.Infrastructure.Auth;
using DataAccessLayer.UnitOfWork;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace WebApi.Filters;

[AttributeUsage(AttributeTargets.Method)]
public sealed class OnlyActivePassAllowedAttribute : TypeFilterAttribute
{
    public OnlyActivePassAllowedAttribute() : base(typeof(ActivePassFilter))
    {
    }

    private sealed class ActivePassFilter(IUnitOfWork unitOfWork, ProblemDetailsFactory problemDetailsFactory) : IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var httpContext = context.HttpContext;
            if (!AuthenticatedUser.TryGetId(httpContext.User, out var userId))
            {
                context.Result = new ChallengeResult(JwtBearerDefaults.AuthenticationScheme);
                return;
            }

            var pass = await unitOfWork.Pass.GetByUserAsync(userId, httpContext.RequestAborted);
            var today = DateOnly.FromDateTime(httpContext.GetRequestDateTime());
            if (pass is not null && pass.ValidUntil >= today)
            {
                await next();
                return;
            }
            var problem = problemDetailsFactory.CreateProblemDetails(httpContext, StatusCodes.Status409Conflict);
            problem.Extensions["reason"] = "pass-expired";
            context.Result = new ObjectResult(problem) { StatusCode = problem.Status };
        }
    }
}
