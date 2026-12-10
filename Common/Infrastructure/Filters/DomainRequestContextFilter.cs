using Common.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Common.Infrastructure.Filters;

internal sealed class DomainRequestContextFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var request in context.ActionArguments.Values.OfType<DomainRequestBase>())
        {
            request.IsAdmin = context.HttpContext.User.IsInRole(AuthenticatedUser.AdminRole);
            request.RequestDateTime = context.HttpContext.GetRequestDateTime();
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
