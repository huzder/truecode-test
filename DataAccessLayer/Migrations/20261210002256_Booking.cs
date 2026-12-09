using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    public partial class Booking : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_passes_user_id", table: "passes");
            migrationBuilder.DropIndex(name: "IX_enrollments_class_id", table: "enrollments");

            migrationBuilder.AddColumn<int>(
                name: "refunded_visits",
                table: "enrollments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_classes_starts_at_id",
                table: "classes",
                columns: new[] { "starts_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_active_class_id",
                table: "enrollments",
                column: "class_id",
                filter: "status = 'active'");

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_id_created_at_id",
                table: "enrollments",
                columns: new[] { "class_id", "created_at", "id" },
                filter: "status = 'queued'");

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_id_user_id",
                table: "enrollments",
                columns: new[] { "class_id", "user_id" },
                unique: true,
                filter: "status = 'queued'");

            migrationBuilder.CreateIndex(
                name: "IX_passes_user_id",
                table: "passes",
                column: "user_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_enrollments_positive_seats",
                table: "enrollments",
                sql: "seats > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_passes_nonnegative_visits",
                table: "passes",
                sql: "remaining_visits >= 0");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM enrollments WHERE status IN ('queued', 'queue-cancelled', 'queue-promoted')");

            migrationBuilder.DropIndex(name: "IX_classes_starts_at_id", table: "classes");
            migrationBuilder.DropIndex(name: "IX_enrollments_active_class_id", table: "enrollments");
            migrationBuilder.DropIndex(name: "IX_enrollments_class_id_created_at_id", table: "enrollments");
            migrationBuilder.DropIndex(name: "IX_enrollments_class_id_user_id", table: "enrollments");
            migrationBuilder.DropIndex(name: "IX_passes_user_id", table: "passes");

            migrationBuilder.DropCheckConstraint(name: "CK_enrollments_positive_seats", table: "enrollments");
            migrationBuilder.DropCheckConstraint(name: "CK_passes_nonnegative_visits", table: "passes");

            migrationBuilder.DropColumn(name: "refunded_visits", table: "enrollments");

            migrationBuilder.CreateIndex(name: "IX_enrollments_class_id", table: "enrollments", column: "class_id");
            migrationBuilder.CreateIndex(name: "IX_passes_user_id", table: "passes", column: "user_id");
        }
    }
}
