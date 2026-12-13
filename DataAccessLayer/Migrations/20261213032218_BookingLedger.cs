using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class BookingLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_passes_user_id",
                table: "passes");

            migrationBuilder.DropIndex(
                name: "IX_enrollments_class_id",
                table: "enrollments");

            migrationBuilder.AddColumn<int>(
                name: "refunded_visits",
                table: "enrollments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                UPDATE enrollments e SET refunded_visits = e.seats
                FROM classes c
                WHERE e.class_id = c.id AND e.status = 'cancelled'
                  AND (c.is_cancelled OR c.starts_at - e.cancelled_at >= interval '2 hours')
                """);

            migrationBuilder.CreateTable(
                name: "BookingReceipts",
                columns: table => new
                {
                    Digest = table.Column<string>(type: "text", nullable: false),
                    ClassId = table.Column<long>(type: "bigint", nullable: false),
                    Seats = table.Column<int>(type: "integer", nullable: false),
                    Response = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingReceipts", x => x.Digest);
                });

            migrationBuilder.CreateIndex(
                name: "IX_passes_user_id",
                table: "passes",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_id_status_created_at_id",
                table: "enrollments",
                columns: new[] { "class_id", "status", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_id_user_id",
                table: "enrollments",
                columns: new[] { "class_id", "user_id" },
                unique: true,
                filter: "status = 'queued'");

            migrationBuilder.CreateIndex(
                name: "IX_classes_starts_at_id",
                table: "classes",
                columns: new[] { "starts_at", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookingReceipts");

            migrationBuilder.DropIndex(
                name: "IX_passes_user_id",
                table: "passes");

            migrationBuilder.DropIndex(
                name: "IX_enrollments_class_id_status_created_at_id",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "IX_enrollments_class_id_user_id",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "IX_classes_starts_at_id",
                table: "classes");

            migrationBuilder.DropColumn(
                name: "refunded_visits",
                table: "enrollments");

            migrationBuilder.CreateIndex(
                name: "IX_passes_user_id",
                table: "passes",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_class_id",
                table: "enrollments",
                column: "class_id");
        }
    }
}
