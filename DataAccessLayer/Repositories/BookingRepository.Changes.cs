using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public sealed partial class BookingRepository
{
    public Task<EnrollmentResizeResult> UpdateEnrollmentSeatsAsync(
        long id, long userId, int seats, DateTime now, CancellationToken ct) =>
        ExecuteChangeAsync<EnrollmentResizeResult>($"""
            WITH request AS (
                SELECT {id} AS id, {userId} AS user_id, {seats} AS requested_seats, {now} AS requested_at
            ),
            assessment AS (
                SELECT request.*, booking.id AS enrollment_id, booking.status, booking.created_at,
                       training.id AS class_id, training.capacity, training.title, training.starts_at,
                       training.duration_minutes, training.is_cancelled, room.id AS room_id, room.name AS room_name,
                       pass.remaining_visits, pass.valid_until,
                       booking.seats - request.requested_seats AS visit_delta,
                       training.capacity - COALESCE(occupancy.seats, 0) AS available_seats
                FROM request
                LEFT JOIN enrollments AS booking ON booking.id = request.id AND booking.user_id = request.user_id
                    AND booking.status IN ('active', 'cancelled')
                LEFT JOIN classes AS training ON training.id = booking.class_id
                LEFT JOIN rooms AS room ON room.id = training.room_id
                LEFT JOIN passes AS pass ON pass.user_id = booking.user_id
                LEFT JOIN LATERAL (
                    SELECT SUM(e.seats) AS seats FROM enrollments AS e
                    WHERE e.class_id = training.id AND e.status = 'active'
                ) AS occupancy ON TRUE
            ),
            decision AS (
                SELECT assessment.*, available_seats + visit_delta AS free_seats, TRUE AS reallocate,
                       CASE
                           WHEN enrollment_id IS NULL THEN 'not-found'
                           WHEN status = 'cancelled' THEN 'enrollment-cancelled'
                           WHEN is_cancelled THEN 'class-cancelled'
                           WHEN starts_at <= requested_at THEN 'class-started'
                           WHEN visit_delta < 0 AND -visit_delta > available_seats THEN 'capacity-exceeded'
                           WHEN visit_delta < 0 AND (valid_until IS NULL OR
                                valid_until < (requested_at AT TIME ZONE 'UTC')::date) THEN 'pass-expired'
                           WHEN visit_delta < 0 AND remaining_visits < -visit_delta THEN 'pass-exhausted'
                           WHEN remaining_visits IS NULL THEN 'not-found'
                       END AS failure
                FROM assessment
            ),
            changed AS (
                UPDATE enrollments AS booking SET seats = decision.requested_seats
                FROM decision
                WHERE booking.id = decision.enrollment_id AND decision.failure IS NULL AND decision.visit_delta <> 0
                RETURNING booking.id
            )
            """, """
            SELECT decision.enrollment_id AS "Id", decision.status AS "Status", decision.requested_seats AS "Seats",
                   decision.created_at AS "CreatedAt", decision.class_id AS "ClassId", decision.title AS "ClassTitle",
                   decision.starts_at AS "StartsAt", decision.duration_minutes AS "DurationMinutes",
                   decision.is_cancelled AS "ClassCancelled", decision.room_id AS "RoomId", decision.room_name AS "RoomName",
                   COALESCE(balances.remaining_visits, decision.remaining_visits) AS "RemainingVisits",
                   decision.valid_until AS "ValidUntil", decision.failure AS "Failure"
            FROM decision LEFT JOIN balances ON balances.user_id = decision.user_id
            """, ct);

    public Task<EnrollmentCancellationResult> CancelEnrollmentAsync(long id, long userId, DateTime now, CancellationToken ct) =>
        ExecuteChangeAsync<EnrollmentCancellationResult>($"""
            WITH request AS (
                SELECT {id} AS id, {userId} AS user_id, {now} AS requested_at
            ),
            assessment AS (
                SELECT request.*, booking.id AS enrollment_id, booking.status, booking.refunded_visits,
                       training.id AS class_id, training.capacity, training.is_cancelled, training.starts_at,
                       training.capacity - COALESCE(occupancy.seats, 0) + booking.seats AS free_seats,
                       CASE WHEN booking.status = 'active' AND (training.is_cancelled OR
                                  training.starts_at - request.requested_at >= INTERVAL '2 hours')
                            THEN booking.seats ELSE 0 END AS visit_delta,
                       pass.id AS pass_id
                FROM request
                LEFT JOIN enrollments AS booking ON booking.id = request.id AND booking.user_id = request.user_id
                    AND booking.status IN ('active', 'cancelled')
                LEFT JOIN classes AS training ON training.id = booking.class_id
                LEFT JOIN passes AS pass ON pass.user_id = booking.user_id
                LEFT JOIN LATERAL (
                    SELECT SUM(e.seats) AS seats FROM enrollments AS e
                    WHERE e.class_id = training.id AND e.status = 'active'
                ) AS occupancy ON TRUE
            ),
            decision AS (
                SELECT assessment.*, NOT is_cancelled AND starts_at > requested_at AS reallocate,
                       CASE
                           WHEN enrollment_id IS NULL THEN 'not-found'
                           WHEN status = 'cancelled' THEN NULL
                           WHEN NOT is_cancelled AND starts_at <= requested_at THEN 'class-started'
                           WHEN visit_delta > 0 AND pass_id IS NULL THEN 'pass-missing'
                       END AS failure
                FROM assessment
            ),
            changed AS (
                UPDATE enrollments AS booking
                SET status = 'cancelled', cancelled_at = decision.requested_at, refunded_visits = decision.visit_delta
                FROM decision
                WHERE booking.id = decision.enrollment_id AND decision.failure IS NULL AND decision.status = 'active'
                RETURNING booking.id, booking.refunded_visits
            )
            """, """
            SELECT decision.id AS "Id", COALESCE(changed.refunded_visits, decision.refunded_visits, 0) AS "RefundedVisits",
                   decision.failure AS "Failure"
            FROM decision LEFT JOIN changed ON TRUE
            """, ct);

    public Task<WaitlistCancellationResult> CancelWaitlistAsync(long id, long userId, DateTime now, CancellationToken ct) =>
        ExecuteChangeAsync<WaitlistCancellationResult>($"""
            WITH request AS (
                SELECT {id} AS id, {userId} AS user_id, {now} AS requested_at
            ),
            decision AS (
                SELECT request.*, entry.id AS enrollment_id, entry.status,
                       training.id AS class_id, training.capacity, 0 AS visit_delta,
                       NOT training.is_cancelled AND training.starts_at > request.requested_at AS reallocate,
                       training.capacity - COALESCE(occupancy.seats, 0) AS free_seats,
                       CASE
                           WHEN entry.id IS NULL THEN 'not-found'
                           WHEN entry.status = 'queue-promoted' THEN 'waitlist-already-promoted'
                       END AS failure
                FROM request
                LEFT JOIN enrollments AS entry ON entry.id = request.id AND entry.user_id = request.user_id
                    AND entry.status IN ('queued', 'queue-cancelled', 'queue-promoted')
                LEFT JOIN classes AS training ON training.id = entry.class_id
                LEFT JOIN LATERAL (
                    SELECT SUM(e.seats) AS seats FROM enrollments AS e
                    WHERE e.class_id = training.id AND e.status = 'active'
                ) AS occupancy ON TRUE
            ),
            changed AS (
                UPDATE enrollments AS entry SET status = 'queue-cancelled'
                FROM decision
                WHERE entry.id = decision.enrollment_id AND decision.status = 'queued'
                RETURNING entry.id
            )
            """, """
            SELECT decision.id AS "Id", decision.failure AS "Failure" FROM decision
            """, ct);

    private Task<TResult> ExecuteChangeAsync<TResult>(
        FormattableString change, string result, CancellationToken ct) =>
        ExecuteAsync(async token =>
        {
            var command = FormattableStringFactory.Create(
                change.Format + "\n" + QueueAllocationSql + "\n" + result, change.GetArguments());
            var rows = await dbContext.Database.SqlQuery<TResult>(command).ToListAsync(token);
            return rows.Single();
        }, ct);

    // решение: берём префикс подходящих групп, а возврат и списание объединяем в одно изменение абонемента.
    private const string QueueAllocationSql = """
        , eligible AS (
            SELECT entry.id, decision.requested_at, decision.free_seats,
                   SUM(entry.seats) OVER (ORDER BY entry.created_at, entry.id) AS requested_seats
            FROM decision
            JOIN changed ON changed.id = decision.enrollment_id
            JOIN enrollments AS entry ON entry.class_id = decision.class_id
                AND entry.status = 'queued' AND entry.id <> changed.id
            JOIN passes AS pass ON pass.user_id = entry.user_id
            WHERE decision.reallocate AND decision.free_seats > 0 AND entry.seats <= decision.capacity
                AND pass.valid_until >= (decision.requested_at AT TIME ZONE 'UTC')::date
                AND pass.remaining_visits::bigint
                    + CASE WHEN entry.user_id = decision.user_id THEN decision.visit_delta ELSE 0 END >= entry.seats
        ),
        selected AS (
            SELECT id, requested_at FROM eligible WHERE requested_seats <= free_seats
        ),
        promoted AS (
            UPDATE enrollments AS entry SET status = 'queue-promoted'
            FROM selected
            WHERE entry.id = selected.id
            RETURNING entry.user_id, entry.class_id, entry.seats, selected.requested_at
        ),
        created AS (
            INSERT INTO enrollments (user_id, class_id, seats, status, created_at)
            SELECT user_id, class_id, seats, 'active', requested_at FROM promoted
            RETURNING user_id, seats
        ),
        deltas AS (
            SELECT decision.user_id, decision.visit_delta AS delta
            FROM decision JOIN changed ON changed.id = decision.enrollment_id
            WHERE decision.visit_delta <> 0
            UNION ALL
            SELECT user_id, -seats FROM created
        ),
        balances AS (
            UPDATE passes AS pass SET remaining_visits = pass.remaining_visits + totals.delta
            FROM (SELECT user_id, SUM(delta) AS delta FROM deltas GROUP BY user_id) AS totals
            WHERE pass.user_id = totals.user_id AND totals.delta <> 0
            RETURNING pass.user_id, pass.remaining_visits
        )
        """;
}

public sealed record EnrollmentResizeResult(
    long? Id, string? Status, int Seats, DateTime? CreatedAt, long? ClassId, string? ClassTitle,
    DateTime? StartsAt, int? DurationMinutes, bool? ClassCancelled, long? RoomId, string? RoomName,
    int? RemainingVisits, DateOnly? ValidUntil, string? Failure);

public sealed record EnrollmentCancellationResult(long Id, int RefundedVisits, string? Failure);

public sealed record WaitlistCancellationResult(long Id, string? Failure);
