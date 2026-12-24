using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Pickup.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPickup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "pickup");

            migrationBuilder.CreateTable(
                name: "pickup_audit_records",
                schema: "pickup",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PickupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PreviousStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    NewStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pickup_audit_records", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "pickups",
                schema: "pickup",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uuid", nullable: false),
                    OfferId = table.Column<Guid>(type: "uuid", nullable: false),
                    DonorOrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientOrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ExpectedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    ActualCollectedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    UnitCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ScheduledStartUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ScheduledEndUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AssignedCollectorAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssignedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EnRouteAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ArrivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PartialCollectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PickupCodeHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PickupCodeExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CodeFailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    CodeLockedUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DonorConfirmedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RecipientConfirmedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConcurrencyVersion = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pickups", x => x.Id);
                    table.CheckConstraint("ck_pickups_expected_quantity_positive", "\"ExpectedQuantity\" > 0");
                    table.CheckConstraint("ck_pickups_window_valid", "\"ScheduledEndUtc\" > \"ScheduledStartUtc\"");
                });

            migrationBuilder.CreateIndex(
                name: "IX_pickup_audit_records_ClaimId",
                schema: "pickup",
                table: "pickup_audit_records",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_audit_records_PickupId_OccurredAtUtc",
                schema: "pickup",
                table: "pickup_audit_records",
                columns: new[] { "PickupId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_pickups_AssignedCollectorAccountId",
                schema: "pickup",
                table: "pickups",
                column: "AssignedCollectorAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_pickups_ClaimId",
                schema: "pickup",
                table: "pickups",
                column: "ClaimId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pickups_DonorOrganizationId_Status",
                schema: "pickup",
                table: "pickups",
                columns: new[] { "DonorOrganizationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_pickups_RecipientOrganizationId_Status",
                schema: "pickup",
                table: "pickups",
                columns: new[] { "RecipientOrganizationId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pickup_audit_records",
                schema: "pickup");

            migrationBuilder.DropTable(
                name: "pickups",
                schema: "pickup");
        }
    }
}
