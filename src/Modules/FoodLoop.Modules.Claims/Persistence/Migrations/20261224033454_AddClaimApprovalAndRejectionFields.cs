using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Claims.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimApprovalAndRejectionFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AcceptedAtUtc",
                schema: "claims",
                table: "claims",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RejectedAtUtc",
                schema: "claims",
                table: "claims",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                schema: "claims",
                table: "claims",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcceptedAtUtc",
                schema: "claims",
                table: "claims");

            migrationBuilder.DropColumn(
                name: "RejectedAtUtc",
                schema: "claims",
                table: "claims");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                schema: "claims",
                table: "claims");
        }
    }
}
