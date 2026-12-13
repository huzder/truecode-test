using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DataAccessLayer.Migrations;

[DbContext(typeof(ClubDbContext))]
[Migration("20260922072800_ClubIdempotency")]
public sealed class ClubIdempotency : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE club_idempotency (
                user_id bigint NOT NULL,
                operation text NOT NULL,
                request_key text NOT NULL,
                class_id bigint NOT NULL,
                seats integer NOT NULL,
                response text NOT NULL
            );
            CREATE INDEX club_idempotency_scope ON club_idempotency (user_id, operation);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE club_idempotency");
    }
}
