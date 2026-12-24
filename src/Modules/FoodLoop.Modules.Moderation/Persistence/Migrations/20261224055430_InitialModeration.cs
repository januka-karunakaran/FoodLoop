using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Moderation.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "moderation");

            migrationBuilder.CreateTable(
                name: "issue_audit_records",
                schema: "moderation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IssueReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PreviousStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    NewStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_issue_audit_records", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "issue_reports",
                schema: "moderation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReporterAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReporterOrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                    TargetKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OfferId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClaimId = table.Column<Guid>(type: "uuid", nullable: true),
                    PickupId = table.Column<Guid>(type: "uuid", nullable: true),
                    TargetOrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                    IssueType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ResolutionReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ResolvedByAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyVersion = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_issue_reports", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_issue_audit_records_IssueReportId",
                schema: "moderation",
                table: "issue_audit_records",
                column: "IssueReportId");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_ClaimId",
                schema: "moderation",
                table: "issue_reports",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_IssueType",
                schema: "moderation",
                table: "issue_reports",
                column: "IssueType");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_OfferId",
                schema: "moderation",
                table: "issue_reports",
                column: "OfferId");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_PickupId",
                schema: "moderation",
                table: "issue_reports",
                column: "PickupId");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_ReporterAccountId",
                schema: "moderation",
                table: "issue_reports",
                column: "ReporterAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_Status",
                schema: "moderation",
                table: "issue_reports",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_issue_reports_TargetOrganizationId",
                schema: "moderation",
                table: "issue_reports",
                column: "TargetOrganizationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "issue_audit_records",
                schema: "moderation");

            migrationBuilder.DropTable(
                name: "issue_reports",
                schema: "moderation");
        }
    }
}
