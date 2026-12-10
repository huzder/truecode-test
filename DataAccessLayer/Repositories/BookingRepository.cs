using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DataAccessLayer.Repositories;

public sealed partial class BookingRepository(ClubDbContext dbContext)
{
    private const int MaxAttempts = 8;

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            T result;
            try
            {
                // решение: повторяем всю команду из нового снимка при конфликте записей или прочитанных диапазонов.
                await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                result = await action(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception exception) when (attempt < MaxAttempts && IsWriteConflict(exception))
            {
                await Task.Delay(Random.Shared.Next(1, 1 << attempt), ct);
                continue;
            }

            return result;
        }
    }

    public Task<EnrollmentCreationResult> CreateEnrollmentAsync(
        long userId, long classId, int seats, DateTime createdAt, CancellationToken ct) =>
        ExecuteAsync(async token =>
        {
            FormattableString command = $"""
                WITH request AS (
                    SELECT {userId} AS user_id, {classId} AS class_id, {seats} AS seats, {createdAt} AS created_at
                ),
                decision AS (
                    SELECT request.*, pass.id AS pass_id,
                           CASE
                               WHEN training.id IS NULL THEN 'class-not-found'
                               WHEN training.is_cancelled THEN 'class-cancelled'
                               WHEN training.starts_at <= request.created_at THEN 'class-started'
                               WHEN training.capacity - COALESCE(occupancy.seats, 0) < request.seats THEN 'capacity-exceeded'
                               WHEN pass.id IS NULL OR pass.valid_until < (request.created_at AT TIME ZONE 'UTC')::date
                                   THEN 'pass-expired'
                               WHEN pass.remaining_visits < request.seats THEN 'pass-exhausted'
                           END AS failure
                    FROM request
                    LEFT JOIN classes AS training ON training.id = request.class_id
                    LEFT JOIN passes AS pass ON pass.user_id = request.user_id AND training.id IS NOT NULL
                    LEFT JOIN LATERAL (
                        SELECT SUM(enrollments.seats) AS seats
                        FROM enrollments
                        WHERE enrollments.class_id = training.id AND enrollments.status = 'active'
                    ) AS occupancy ON TRUE
                ),
                debited AS (
                    UPDATE passes
                    SET remaining_visits = passes.remaining_visits - decision.seats
                    FROM decision
                    WHERE passes.id = decision.pass_id AND decision.failure IS NULL
                    RETURNING passes.id
                ),
                created AS (
                    INSERT INTO enrollments (user_id, class_id, seats, status, created_at)
                    SELECT decision.user_id, decision.class_id, decision.seats, 'active', decision.created_at
                    FROM decision JOIN debited ON debited.id = decision.pass_id
                    RETURNING id, created_at
                )
                SELECT created.id AS "Id", decision.class_id AS "ClassId", decision.seats AS "Seats",
                       created.created_at AS "CreatedAt", decision.failure AS "Failure"
                FROM decision LEFT JOIN created ON TRUE
                """;

            // решение: материализуем запрос без SQL-обёртки, поскольку изменяющие данные CTE требуют верхнего уровня.
            var results = await dbContext.Database.SqlQuery<EnrollmentCreationResult>(command).ToListAsync(token);
            return results.Single();
        }, ct);

    public Task<WaitlistJoinResult> JoinWaitlistAsync(
        long userId, long classId, int seats, DateTime createdAt, CancellationToken ct) =>
        ExecuteAsync(async token =>
        {
            FormattableString command = $"""
                WITH request AS (
                    SELECT {userId} AS user_id, {classId} AS class_id, {seats} AS seats, {createdAt} AS created_at
                ),
                queued AS (
                    SELECT enrollment.id, enrollment.user_id, enrollment.created_at
                    FROM enrollments AS enrollment
                    JOIN request ON request.class_id = enrollment.class_id
                    WHERE enrollment.status = 'queued'
                ),
                decision AS (
                    SELECT request.*,
                           CASE
                               WHEN training.id IS NULL THEN 'class-not-found'
                               WHEN training.is_cancelled THEN 'class-cancelled'
                               WHEN training.starts_at <= request.created_at THEN 'class-started'
                               WHEN EXISTS (SELECT 1 FROM queued WHERE queued.user_id = request.user_id)
                                   THEN 'already-waiting'
                               WHEN training.capacity - COALESCE(occupancy.seats, 0) >= request.seats
                                   THEN 'seats-available'
                           END AS failure
                    FROM request
                    LEFT JOIN classes AS training ON training.id = request.class_id
                    LEFT JOIN LATERAL (
                        SELECT SUM(enrollments.seats) AS seats
                        FROM enrollments
                        WHERE enrollments.class_id = training.id AND enrollments.status = 'active'
                    ) AS occupancy ON TRUE
                ),
                created AS (
                    INSERT INTO enrollments (user_id, class_id, seats, status, created_at)
                    SELECT user_id, class_id, seats, 'queued', created_at
                    FROM decision WHERE failure IS NULL
                    RETURNING id, created_at
                ),
                ranked AS (
                    SELECT id, ROW_NUMBER() OVER (ORDER BY created_at, id)::int AS position
                    FROM (
                        SELECT queued.id, queued.created_at FROM queued CROSS JOIN created
                        UNION ALL
                        SELECT id, created_at FROM created
                    ) AS queue
                )
                SELECT created.id AS "Id", decision.class_id AS "ClassId", decision.seats AS "Seats",
                       created.created_at AS "CreatedAt", ranked.position AS "Position", decision.failure AS "Failure"
                FROM decision LEFT JOIN created ON TRUE LEFT JOIN ranked ON ranked.id = created.id
                """;

            var results = await dbContext.Database.SqlQuery<WaitlistJoinResult>(command).ToListAsync(token);
            return results.Single();
        }, ct);

    private static bool IsWriteConflict(Exception exception) =>
        exception.GetBaseException() is
            DbUpdateConcurrencyException or
            PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected } or
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_enrollments_class_id_user_id" };
}

public sealed record EnrollmentCreationResult(long? Id, long ClassId, int Seats, DateTime? CreatedAt, string? Failure);

public sealed record WaitlistJoinResult(long? Id, long ClassId, int Seats, DateTime? CreatedAt, int? Position, string? Failure);
