using System.Diagnostics;
using System.Text.Json;
using StackExchange.Redis;

namespace WebApi.Services;

public sealed class RedisIdempotency(IConnectionMultiplexer connection)
{
    private const string PendingPrefix = "pending:";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(25);
    private readonly IDatabase _redis = connection.GetDatabase();

    private const string FinishScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        if ARGV[2] == '' then return redis.call('DEL', KEYS[1]) end
        redis.call('SET', KEYS[1], ARGV[2])
        return 1
        """;

    internal async Task<TResponse> ExecuteAsync<TResponse>(
        IdempotencyRequest request,
        Func<CancellationToken, Task<TResponse>> execute,
        Func<string, TResponse> conflict,
        CancellationToken ct) where TResponse : RequestResponse
    {
        var key = RedisKeyFor(request);
        var pending = PendingPrefix + Guid.NewGuid().ToString("N");
        var elapsed = Stopwatch.StartNew();

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var value = (string?)await _redis.StringSetAndGetAsync(key, pending, when: When.NotExists);
            if (value is null)
            {
                // решение: после резервирования завершаем запись даже при отключении клиента.
                var response = await execute(CancellationToken.None);
                var saved = response.Code == StatusCodes.Status201Created ? Serialize(request, response) : string.Empty;
                var finished = (long)await _redis.ScriptEvaluateAsync(FinishScript, [key], [pending, saved]);
                if (finished != 1)
                    throw new InvalidOperationException("The idempotency reservation was lost.");

                return response;
            }

            if (!value.StartsWith(PendingPrefix, StringComparison.Ordinal))
            {
                var replay = JsonSerializer.Deserialize<Replay<TResponse>>(value)!;
                return replay.ClassId == request.ClassId && replay.Seats == request.Seats
                    ? replay.Response
                    : conflict("idempotency-key-conflict");
            }

            // решение: незавершённый ключ не истекает, поскольку результат коммита может быть неизвестен.
            if (elapsed.Elapsed >= WaitLimit)
                return conflict("idempotency-in-progress");

            await Task.Delay(PollInterval, ct);
        }
    }

    private static string Serialize<TResponse>(IdempotencyRequest request, TResponse response) =>
        JsonSerializer.Serialize(new Replay<TResponse>(request.ClassId, request.Seats, response));

    private static RedisKey RedisKeyFor(IdempotencyRequest request) =>
        FormattableString.Invariant($"fitness-club:idempotency:{request.Operation}:{request.UserId}:{request.Key}");

    private sealed record Replay<TResponse>(long ClassId, int Seats, TResponse Response);
}

internal sealed record IdempotencyRequest(string Operation, long UserId, string Key, long ClassId, int Seats);
