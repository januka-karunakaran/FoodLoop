using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Organizations.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationProfileMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AddressLine1",
                schema: "organizations",
                table: "organizations",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "City",
                schema: "organizations",
                table: "organizations",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                schema: "organizations",
                table: "organizations",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                schema: "organizations",
                table: "organizations",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "District",
                schema: "organizations",
                table: "organizations",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                schema: "organizations",
                table: "organizations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                schema: "organizations",
                table: "organizations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PostalCode",
                schema: "organizations",
                table: "organizations",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServiceAreaDescription",
                schema: "organizations",
                table: "organizations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AddressLine1",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "City",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "ContactEmail",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "District",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "Latitude",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "Longitude",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "PostalCode",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "ServiceAreaDescription",
                schema: "organizations",
                table: "organizations");
        }
    }
}
