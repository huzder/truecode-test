using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using DataAccessLayer;

#nullable disable

namespace DataAccessLayer.Migrations;

[DbContext(typeof(ClubDbContext))]
[Migration("20261213010000_EnrollmentCancellation")]
public partial class EnrollmentCancellation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "refunded_visits", table: "enrollments", type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.CreateTable(
            name: "waitlist_entries",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false).Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                class_id = table.Column<long>(type: "bigint", nullable: false),
                seats = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_waitlist_entries", x => x.id);
                table.ForeignKey("FK_waitlist_entries_classes_class_id", x => x.class_id, "classes", "id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_waitlist_entries_users_user_id", x => x.user_id, "users", "id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex(name: "IX_waitlist_entries_class_id_status_created_at", table: "waitlist_entries", columns: new[] { "class_id", "status", "created_at" });
        migrationBuilder.CreateIndex(name: "IX_waitlist_entries_user_id", table: "waitlist_entries", column: "user_id");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("waitlist_entries");
        migrationBuilder.DropColumn(name: "refunded_visits", table: "enrollments");
    }
}
