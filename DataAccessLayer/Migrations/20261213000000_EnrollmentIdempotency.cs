using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations;

public partial class EnrollmentIdempotency : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "idempotency_key", table: "enrollments", type: "text", nullable: true);
        migrationBuilder.CreateIndex(name: "IX_enrollments_user_id_idempotency_key", table: "enrollments", columns: new[] { "user_id", "idempotency_key" }, unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_enrollments_user_id_idempotency_key", table: "enrollments");
        migrationBuilder.DropColumn(name: "idempotency_key", table: "enrollments");
    }
}
