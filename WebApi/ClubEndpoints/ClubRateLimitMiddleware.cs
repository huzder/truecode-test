using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using StackExchange.Redis;

namespace WebApi.ClubEndpoints;

public sealed class ClubRateLimitMiddleware(RequestDelegate next)
{
    // решение: точное скользящее окно в Redis использует единые часы для всех экземпляров API.
    private const string Consume = """
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now - 60000)
        if redis.call('ZCARD', KEYS[1]) >= 60 then
            return 0
        end
        redis.call('ZADD', KEYS[1], now, ARGV[1])
        redis.call('PEXPIRE', KEYS[1], 60001)
        return 1
        """;

    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problems)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<ClubEndpointAttribute>() is null ||
            context.User.Identity?.IsAuthenticated != true ||
            !long.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), CultureInfo.InvariantCulture,
                out var userId))
        {
            await next(context);
            return;
        }

        var database = context.RequestServices.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        RedisKey key = "fitness-club:rate-limit:" + userId.ToString(CultureInfo.InvariantCulture);
        var admitted = (int)await database.ScriptEvaluateAsync(Consume, [key], [Guid.NewGuid().ToString("N")]);
        if (admitted == 1)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = StatusCodes.Status429TooManyRequests }
        });
    }
}
