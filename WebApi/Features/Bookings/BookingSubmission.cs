using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Repositories;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

public sealed record SeatRequest
{
    public required long ClassId { get; init; }
    [Range(1, int.MaxValue)]
    public required int Seats { get; init; }
}

internal sealed class BookingSubmission(ClubDbContext db, BookingRepository bookings,
    IConnectionMultiplexer redis, ILogger<BookingSubmission> logger)
{
    public async Task<T> Submit<T>(string operation, long userId, string key, SeatRequest request,
        Func<Class, Task<T>> create, CancellationToken ct)
    {
        // решение: ключ ограничен операцией и пользователем, неизменяемый ответ хранится вместе с бронью.
        string cacheKey = $"fitness-club:idempotency:{operation}:{userId}:{key}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey));
        string digest = Convert.ToHexString(hash);
        var cache = redis.GetDatabase();
        var value = await cache.StringGetAsync(cacheKey);
        if (value.HasValue) return Replay<T>(JsonSerializer.Deserialize<BookingReceipt>(value.ToString())!, request);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        long lockId = System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(hash);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockId})", ct);
        var receipt = await db.BookingReceipts.FindAsync([digest], ct);
        if (receipt is null)
        {
            var training = await bookings.LockClass(request.ClassId, ct) ?? throw ClubRejection.Missing();
            var response = await create(training);
            receipt = new BookingReceipt
            {
                Digest = digest, ClassId = training.Id, Seats = request.Seats,
                Response = JsonSerializer.Serialize(response)
            };
            db.BookingReceipts.Add(receipt);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);

        try
        {
            await cache.StringSetAsync(cacheKey, JsonSerializer.Serialize(receipt));
        }
        catch (RedisException error)
        {
            logger.LogWarning(error, "Booking committed, Redis write failed");
        }
        return Replay<T>(receipt, request);
    }

    private static T Replay<T>(BookingReceipt receipt, SeatRequest request)
    {
        if (receipt.ClassId != request.ClassId || receipt.Seats != request.Seats)
            throw ClubRejection.Conflict("idempotency-key-conflict");
        return JsonSerializer.Deserialize<T>(receipt.Response)!;
    }
}
