using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using StackExchange.Redis;
using WebApi.Auth;

namespace WebApi.RateLimiting;

public sealed class RpsLimitationMiddleware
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

    private readonly RequestDelegate _next;
    private readonly IDatabase _database;
    private readonly IRpsLimitationOptions _options;

    public RpsLimitationMiddleware(
        RequestDelegate next,
        IConnectionMultiplexer connection,
        IRpsLimitationOptions options)
    {
        _next = next;
        _database = connection.GetDatabase();
        _options = options;
    }

    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problemDetailsService)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<RpsLimitationAttribute>() is null)
        {
            await _next(context);
            return;
        }

        var authentication = await context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        if (authentication.Principal is null || !AuthenticatedUser.TryGetId(authentication.Principal, out var userId))
        {
            await context.ChallengeAsync(JwtBearerDefaults.AuthenticationScheme);
            return;
        }

        var key = $"fitness-club:rate-limit:{userId.ToString(CultureInfo.InvariantCulture)}";
        var retryAfter = (long)await _database.ScriptEvaluateAsync(
            AcquireScript,
            [key],
            [_options.RequestsPerMinute, WindowMilliseconds, Guid.NewGuid().ToString("N")])
            .WaitAsync(context.RequestAborted);

        if (retryAfter == 0)
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests"
            }
        });
    }
}
