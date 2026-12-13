using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DataAccessLayer.Migrations;

[DbContext(typeof(ClubDbContext))]
[Migration("20260922072900_BookingRefund")]
public sealed class BookingRefund : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE enrollments ADD COLUMN refunded_visits integer NOT NULL DEFAULT 0;
            UPDATE enrollments e SET refunded_visits = e.seats
            FROM classes c WHERE c.id = e.class_id AND e.status = 'cancelled'
                AND (c.is_cancelled OR c.starts_at - e.cancelled_at >= interval '2 hours');
            CREATE INDEX order_by_start ON classes(starts_at, id);
            CREATE INDEX wait_order ON enrollments(class_id, created_at, id) WHERE status = 'queued';
            CREATE UNIQUE INDEX one_wait_per_user ON enrollments(class_id, user_id) WHERE status = 'queued';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX one_wait_per_user;
            DROP INDEX wait_order;
            DROP INDEX order_by_start;
            ALTER TABLE enrollments DROP COLUMN refunded_visits;
            """);
    }
}
