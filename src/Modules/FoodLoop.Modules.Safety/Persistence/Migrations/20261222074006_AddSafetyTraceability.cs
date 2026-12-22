using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Safety.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSafetyTraceability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offer_trace_links",
                schema: "safety",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TraceCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OfferId = table.Column<Guid>(type: "uuid", nullable: false),
                    DonorOrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DonorBatchReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ClaimId = table.Column<Guid>(type: "uuid", nullable: true),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClaimLinkedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CollectionLinkedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offer_trace_links", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "safety_trace_events",
                schema: "safety",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TraceLinkId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ActorAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_safety_trace_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_safety_trace_events_offer_trace_links_TraceLinkId",
                        column: x => x.TraceLinkId,
                        principalSchema: "safety",
                        principalTable: "offer_trace_links",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_offer_trace_links_offer_id",
                schema: "safety",
                table: "offer_trace_links",
                column: "OfferId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_offer_trace_links_trace_code",
                schema: "safety",
                table: "offer_trace_links",
                column: "TraceCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_safety_trace_events_link_occurred",
                schema: "safety",
                table: "safety_trace_events",
                columns: new[] { "TraceLinkId", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "safety_trace_events",
                schema: "safety");

            migrationBuilder.DropTable(
                name: "offer_trace_links",
                schema: "safety");
        }
    }
}
