using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using StackExchange.Redis;

namespace WebApi.Infrastructure;

public sealed class ClubRequestLimit(IConnectionMultiplexer redis, TimeProvider clock) : IAsyncResourceFilter
{
    // решение: окно в Redis общее для экземпляров API, проверка и запись атомарны.
    private const string RecordRequest = """
        local now = tonumber(ARGV[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now - 60000)
        if redis.call('ZCARD', KEYS[1]) >= 60 then return 0 end
        redis.call('ZADD', KEYS[1], now, ARGV[2])
        redis.call('PEXPIRE', KEYS[1], 60000)
        return 1
        """;

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var userId = context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var accepted = await redis.GetDatabase().ScriptEvaluateAsync(RecordRequest,
            [$"fitness-club:rate-limit:{userId}"],
            [clock.GetUtcNow().ToUnixTimeMilliseconds(), Guid.NewGuid().ToString("N")]);
        if ((long)accepted == 0)
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests"
            }) { StatusCode = StatusCodes.Status429TooManyRequests };
            return;
        }

        await next();
    }
}
