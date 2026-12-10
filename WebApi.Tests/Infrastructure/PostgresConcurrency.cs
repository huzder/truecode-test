using DataAccessLayer;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Tests;

internal static class PostgresConcurrency
{
    public static async Task WaitForBlockedTransactionAsync(ClubDbContext db)
    {
        const string blockedByCurrentConnection = """
            SELECT EXISTS (
                SELECT FROM pg_locks AS waiting
                WHERE NOT waiting.granted AND pg_backend_pid() = ANY(pg_blocking_pids(waiting.pid))
            ) AS "Value"
            """;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!await db.Database.SqlQueryRaw<bool>(blockedByCurrentConnection).SingleAsync(timeout.Token))
            await Task.Delay(20, timeout.Token);
    }
}
