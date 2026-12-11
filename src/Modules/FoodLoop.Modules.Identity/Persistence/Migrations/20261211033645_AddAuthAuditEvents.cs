using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Identity.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthAuditEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "auth_audit_events",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmailMasked = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DetailCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auth_audit_events", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_auth_audit_events_occurred_at_utc",
                schema: "identity",
                table: "auth_audit_events",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "ix_auth_audit_events_user_account_id",
                schema: "identity",
                table: "auth_audit_events",
                column: "UserAccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "auth_audit_events",
                schema: "identity");
        }
    }
}
