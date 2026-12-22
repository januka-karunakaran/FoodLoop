using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace FoodLoop.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferPostGisLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.AddColumn<Point>(
                name: "PickupLocation",
                schema: "offers",
                table: "food_offers",
                type: "geography (point)",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE offers.food_offers
                SET "PickupLocation" = ST_SetSRID(ST_MakePoint("PickupLongitude", "PickupLatitude"), 4326)::geography
                WHERE "PickupLatitude" IS NOT NULL AND "PickupLongitude" IS NOT NULL AND "PickupLocation" IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_food_offers_pickup_location_gist",
                schema: "offers",
                table: "food_offers",
                column: "PickupLocation")
                .Annotation("Npgsql:IndexMethod", "gist");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_food_offers_pickup_location_gist",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.DropColumn(
                name: "PickupLocation",
                schema: "offers",
                table: "food_offers");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:postgis", ",,");
        }
    }
}
