using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Organizations.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationModerationFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FlagReason",
                schema: "organizations",
                table: "organizations",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FlaggedAtUtc",
                schema: "organizations",
                table: "organizations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFlagged",
                schema: "organizations",
                table: "organizations",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FlagReason",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "FlaggedAtUtc",
                schema: "organizations",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "IsFlagged",
                schema: "organizations",
                table: "organizations");
        }
    }
}
