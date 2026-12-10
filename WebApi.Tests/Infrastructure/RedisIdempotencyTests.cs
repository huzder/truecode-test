using StackExchange.Redis;
using WebApi.Services;
using WebApi.Services.EnrollmentCreate;

namespace WebApi.Tests;

[TestClass]
internal sealed class RedisIdempotencyTests
{
    [TestMethod]
    public async Task UnknownOperationOutcomeDoesNotAllowAnotherWrite()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var service = new RedisIdempotency(connection);
        var request = new IdempotencyRequest("test", 1, Guid.NewGuid().ToString("N"), 2, 1);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ExecuteAsync(
            request, _ => throw new InvalidOperationException("Unknown commit outcome."),
            EnrollmentCreateResponse.Conflict, default));

        var retry = await service.ExecuteAsync(request,
            _ => throw new InvalidOperationException("The unconfirmed command must not run again."),
            EnrollmentCreateResponse.Conflict, default);
        Assert.AreEqual(409, retry.Code);
        Assert.AreEqual("idempotency-in-progress", retry.Reason);
    }

    [TestMethod]
    public async Task LostReservationDoesNotAllowAWriteToBeReportedAsSaved()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var service = new RedisIdempotency(connection);
        var key = Guid.NewGuid().ToString("N");
        var request = new IdempotencyRequest("test", 1, key, 2, 1);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.ExecuteAsync(request, async _ =>
        {
            await connection.GetDatabase().KeyDeleteAsync($"fitness-club:idempotency:test:1:{key}");
            return EnrollmentCreateResponse.Created(1, 2, 1, DateTime.UtcNow);
        }, EnrollmentCreateResponse.Conflict, default));
    }
}
