using System.Globalization;
using Common.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using StackExchange.Redis;

namespace Common.Infrastructure.RateLimiting;

internal sealed class RpsLimitationFilter(
    IConnectionMultiplexer connection,
    IRpsLimitationOptions options,
    ProblemDetailsFactory problemDetailsFactory) : IAsyncActionFilter
{
    private const int WindowMilliseconds = 60_000;

    // решение: скользящее окно в Redis использует единые часы и общий атомарный счётчик для всех экземпляров API.
    private const string AcquireScript = """
        local key = KEYS[1]
        local limit = tonumber(ARGV[1])
        local window = tonumber(ARGV[2])
        local time = redis.call('TIME')
        local now = time[1] * 1000 + math.floor(time[2] / 1000)

        redis.call('ZREMRANGEBYSCORE', key, '-inf', now - window)
        if redis.call('ZCARD', key) >= limit then
            local oldest = redis.call('ZRANGE', key, 0, 0, 'WITHSCORES')
            return math.ceil((oldest[2] + window - now) / 1000)
        end

        redis.call('ZADD', key, now, ARGV[3])
        redis.call('PEXPIRE', key, window)
        return 0
        """;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var httpContext = context.HttpContext;
        if (!context.ActionDescriptor.EndpointMetadata.OfType<RpsLimitationAttribute>().Any())
        {
            await next();
            return;
        }

        var authentication = await httpContext.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        if (authentication.Principal is null || !AuthenticatedUser.TryGetId(authentication.Principal, out var userId))
        {
            context.Result = new ChallengeResult(JwtBearerDefaults.AuthenticationScheme);
            return;
        }

        var key = $"fitness-club:rate-limit:{userId.ToString(CultureInfo.InvariantCulture)}";
        var retryAfter = (long)await connection.GetDatabase().ScriptEvaluateAsync(
            AcquireScript,
            [key],
            [options.RequestsPerMinute, WindowMilliseconds, Guid.NewGuid().ToString("N")])
            .WaitAsync(httpContext.RequestAborted);

        if (retryAfter == 0)
        {
            await next();
            return;
        }

        httpContext.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        var problem = problemDetailsFactory.CreateProblemDetails(httpContext, StatusCodes.Status429TooManyRequests,
            title: "Too many requests");
        context.Result = new ObjectResult(problem) { StatusCode = problem.Status };
    }
}
