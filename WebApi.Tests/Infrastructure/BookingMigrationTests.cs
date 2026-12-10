using DataAccessLayer;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace WebApi.Tests;

[TestClass]
internal sealed class BookingMigrationTests
{
    [TestMethod]
    public async Task MigrationPreservesHistoricalEnrollmentsAndVisitBalances()
    {
        const string initialMigration = "20260922072701_Initial";
        var connection = new NpgsqlConnectionStringBuilder(TestDatabase.PostgresConnectionString)
        {
            Database = $"club_migration_tests_{Guid.NewGuid():N}"
        };
        await using var dbContext = new ClubDbContext(new DbContextOptionsBuilder<ClubDbContext>()
            .UseNpgsql(connection.ConnectionString).Options);
        try
        {
            await dbContext.Database.MigrateAsync(initialMigration);
            await dbContext.Database.ExecuteSqlRawAsync("""
                INSERT INTO users (id, email, password_hash, role, created_at)
                VALUES (1, 'migration@club.test', 'unused', 'user', now());
                INSERT INTO rooms (id, name) VALUES (1, 'Historical room');
                INSERT INTO classes (id, room_id, title, starts_at, duration_minutes, capacity, is_cancelled)
                VALUES (1, 1, 'Historical class', now(), 30, 2, false);
                INSERT INTO passes (user_id, remaining_visits, valid_until) VALUES (1, 4, current_date);
                INSERT INTO enrollments (user_id, class_id, seats, status, created_at, cancelled_at)
                VALUES (1, 1, 2, 'cancelled', now(), now());
                """);

            await dbContext.Database.MigrateAsync();
            var enrollment = await dbContext.Enrollments.AsNoTracking().SingleAsync();
            var pass = await dbContext.Passes.AsNoTracking().SingleAsync();
            Assert.AreEqual("cancelled", enrollment.Status);
            Assert.AreEqual(2, enrollment.Seats);
            Assert.AreEqual(0, enrollment.RefundedVisits);
            Assert.AreEqual(4, pass.RemainingVisits);

            await dbContext.Database.ExecuteSqlRawAsync("""
                INSERT INTO enrollments (user_id, class_id, seats, status, created_at)
                VALUES (1, 1, 1, 'queued', now());
                """);
            await dbContext.Database.MigrateAsync(initialMigration);
            Assert.AreEqual("cancelled", await dbContext.Database
                .SqlQueryRaw<string>("""SELECT status AS "Value" FROM enrollments""").SingleAsync());
            Assert.AreEqual(2, await dbContext.Database.SqlQueryRaw<int>(
                """SELECT seats AS "Value" FROM enrollments""").SingleAsync());
            Assert.AreEqual(4, await dbContext.Database
                .SqlQueryRaw<int>("""SELECT remaining_visits AS "Value" FROM passes""").SingleAsync());
        }
        finally
        {
            await dbContext.Database.EnsureDeletedAsync();
        }
    }
}
