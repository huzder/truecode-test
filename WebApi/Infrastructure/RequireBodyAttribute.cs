using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace WebApi.Infrastructure;

[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireBodyAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var http = context.HttpContext;
        var detection = http.Features.Get<IHttpRequestBodyDetectionFeature>();
        if (detection?.CanHaveBody == false || http.Request.ContentLength == 0)
        {
            context.Result = new BadRequestObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Request body is required"
            });
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
