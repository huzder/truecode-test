using StackExchange.Redis;
using System.Data;
using System.Globalization;
using System.Text.Json;
using DataAccessLayer;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace WebApi.ClubEndpoints;

public sealed class IdempotencyBehavior<TRequest>(
    ClubDbContext db, IOptions<JsonOptions> jsonOptions, IConnectionMultiplexer redis) : IPipelineBehavior<TRequest, IActionResult>
    where TRequest : IIdempotentClubRequest
{
    public async Task<IActionResult> Handle(TRequest request, RequestHandlerDelegate<IActionResult> next,
        CancellationToken cancellationToken)
    {
        var ct = cancellationToken;
        var operation = request switch
        {
            CreateEnrollment => "enrollment-create",
            JoinWaitlist => "waitlist-join",
            _ => throw new InvalidOperationException("Unknown creation operation")
        };
        var cache = redis.GetDatabase();
        RedisKey key = FormattableString.Invariant($"fitness-club:idempotency:{operation}:{request.UserId}:{request.Key}");
        // решение: Redis ускоряет повторы. После потери ключа результат восстанавливается из PostgreSQL.
        var cached = await cache.StringGetAsync(key);
        if (cached.HasValue && JsonSerializer.Deserialize<StoredResponse>(cached.ToString()) is { } replay)
            return Replay(request, replay);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // решение: транзакционная блокировка по пользователю, операции и ключу оставляет ключ без ограничения длины.
        var scope = request.UserId.ToString(CultureInfo.InvariantCulture) + ":" + request.Operation + ":" + request.Key;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", ct);

        var stored = await db.Database.SqlQuery<StoredResponse>($"""
            SELECT class_id AS "ClassId", seats AS "Seats", response AS "Response"
            FROM club_idempotency
            WHERE user_id = {request.UserId} AND operation = {request.Operation} AND request_key = {request.Key}
            """).SingleOrDefaultAsync(ct);

        if (stored is not null)
        {
            // решение: ключ с изменёнными значимыми полями отклоняется, чтобы первая операция сохранила результат.
            await transaction.CommitAsync(ct);
            await cache.StringSetAsync(key, JsonSerializer.Serialize(stored));
            return Replay(request, stored);
        }

        var result = await next();
        if (result is not ObjectResult { StatusCode: StatusCodes.Status201Created } created)
        {
            return result;
        }

        var response = JsonSerializer.Serialize(created.Value, jsonOptions.Value.JsonSerializerOptions);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO club_idempotency (user_id, operation, request_key, class_id, seats, response)
            VALUES ({request.UserId}, {request.Operation}, {request.Key}, {request.ClassId}, {request.Seats}, {response})
            """, ct);

        await transaction.CommitAsync(ct);
        await cache.StringSetAsync(key, JsonSerializer.Serialize(new StoredResponse(request.ClassId, request.Seats, response)));
        return CreatedJson(response);
    }

    private static IActionResult Replay(TRequest request, StoredResponse stored) =>
        stored.ClassId == request.ClassId && stored.Seats == request.Seats
            ? CreatedJson(stored.Response)
            : ClubProblems.Create(409, "idempotency-key-conflict");

    private static ContentResult CreatedJson(string response) => new()
    {
        Content = response,
        ContentType = "application/json; charset=utf-8",
        StatusCode = StatusCodes.Status201Created
    };

    private sealed record StoredResponse(long ClassId, int Seats, string Response);
}
