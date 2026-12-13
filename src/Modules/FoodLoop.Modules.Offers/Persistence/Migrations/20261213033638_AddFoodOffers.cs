using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFoodOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "food_offers",
                schema: "offers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DonorOrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Unit = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TotalQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    ReservedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    CollectedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    ConcurrencyVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_food_offers", x => x.Id);
                    table.CheckConstraint("ck_food_offers_collected_nonnegative", "\"CollectedQuantity\" >= 0");
                    table.CheckConstraint("ck_food_offers_no_overallocation", "\"ReservedQuantity\" + \"CollectedQuantity\" <= \"TotalQuantity\"");
                    table.CheckConstraint("ck_food_offers_reserved_nonnegative", "\"ReservedQuantity\" >= 0");
                    table.CheckConstraint("ck_food_offers_total_qty_positive", "\"TotalQuantity\" > 0");
                });

            migrationBuilder.CreateIndex(
                name: "ix_food_offers_donor_status",
                schema: "offers",
                table: "food_offers",
                columns: new[] { "DonorOrganizationId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "food_offers",
                schema: "offers");
        }
    }
}
