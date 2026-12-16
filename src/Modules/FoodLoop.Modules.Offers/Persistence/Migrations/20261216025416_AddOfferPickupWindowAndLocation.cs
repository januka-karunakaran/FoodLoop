using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferPickupWindowAndLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAtUtc",
                schema: "offers",
                table: "food_offers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PickupAddress",
                schema: "offers",
                table: "food_offers",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PickupCity",
                schema: "offers",
                table: "food_offers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PickupDistrict",
                schema: "offers",
                table: "food_offers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PickupLatitude",
                schema: "offers",
                table: "food_offers",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PickupLongitude",
                schema: "offers",
                table: "food_offers",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PickupWindowEndUtc",
                schema: "offers",
                table: "food_offers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PickupWindowStartUtc",
                schema: "offers",
                table: "food_offers",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExpiresAtUtc",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupAddress",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupCity",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupDistrict",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupLatitude",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupLongitude",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupWindowEndUtc",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupWindowStartUtc",
                schema: "offers",
                table: "food_offers");
        }
    }
}
