using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations;

[Migration("20261213020000_WaitlistIdempotency")]
public partial class WaitlistIdempotency : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "idempotency_key", table: "waitlist_entries", type: "text", nullable: true);
        migrationBuilder.CreateIndex(name: "IX_waitlist_entries_user_id_idempotency_key", table: "waitlist_entries", columns: new[] { "user_id", "idempotency_key" }, unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_waitlist_entries_user_id_idempotency_key", table: "waitlist_entries");
        migrationBuilder.DropColumn(name: "idempotency_key", table: "waitlist_entries");
    }
}
