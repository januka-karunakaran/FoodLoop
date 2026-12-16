using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferSafetyDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AllergenInfo",
                schema: "offers",
                table: "food_offers",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BestBeforeUtc",
                schema: "offers",
                table: "food_offers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DonorSafetyAttestationConfirmed",
                schema: "offers",
                table: "food_offers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "HandlingNotes",
                schema: "offers",
                table: "food_offers",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PreparedAtUtc",
                schema: "offers",
                table: "food_offers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StorageCondition",
                schema: "offers",
                table: "food_offers",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllergenInfo",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "BestBeforeUtc",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "DonorSafetyAttestationConfirmed",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "HandlingNotes",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PreparedAtUtc",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "StorageCondition",
                schema: "offers",
                table: "food_offers");
        }
    }
}
