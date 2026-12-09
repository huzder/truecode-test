using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace WebApi.Tests;

[TestClass]
internal sealed class BookingTransactionTests
{
    [TestMethod]
    [DataRow(PostgresErrorCodes.SerializationFailure, null, false)]
    [DataRow(PostgresErrorCodes.DeadlockDetected, null, true)]
    [DataRow(PostgresErrorCodes.UniqueViolation, "IX_enrollments_class_id_user_id", true)]
    public async Task WriteConflictRollsBackAndRetriesTheWholeOperation(
        string sqlState, string? constraint, bool wrapped)
    {
        await using var factory = new ApiApplicationFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingRepository>();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var name = Guid.NewGuid().ToString("N");
        var attempts = 0;

        var committed = await booking.ExecuteAsync(async ct =>
        {
            var attempt = ++attempts;
            db.Rooms.Add(new Room { Name = name });
            await db.SaveChangesAsync(ct);
            if (attempt == 1)
            {
                var conflict = new PostgresException("Test conflict", "ERROR", "ERROR", sqlState, constraintName: constraint);
                throw wrapped
                    ? new InvalidOperationException("Test provider wrapper", new DbUpdateException("Test write", conflict))
                    : conflict;
            }

            return attempt;
        }, default);

        Assert.AreEqual(2, committed);
        Assert.AreEqual(1, await db.Rooms.CountAsync(room => room.Name == name));
    }

    [TestMethod]
    public async Task UnrelatedConstraintFailureIsNotRetried()
    {
        await using var factory = new ApiApplicationFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingRepository>();
        var attempts = 0;

        await Assert.ThrowsExactlyAsync<PostgresException>(() => booking.ExecuteAsync<int>(_ =>
        {
            attempts++;
            throw new PostgresException("Test constraint", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
                constraintName: "PK_enrollments");
        }, default));
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task RetriesAreBounded()
    {
        await using var factory = new ApiApplicationFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingRepository>();
        var attempts = 0;

        await Assert.ThrowsExactlyAsync<DbUpdateConcurrencyException>(() => booking.ExecuteAsync<int>(_ =>
        {
            attempts++;
            throw new DbUpdateConcurrencyException("Test retry limit");
        }, default));
        Assert.AreEqual(8, attempts);
    }
}
