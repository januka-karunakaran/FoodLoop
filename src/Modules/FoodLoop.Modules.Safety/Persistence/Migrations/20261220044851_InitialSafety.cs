using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Safety.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSafety : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "safety");

            migrationBuilder.CreateTable(
                name: "safety_listing_policy_rules",
                schema: "safety",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsPublishingPermitted = table.Column<bool>(type: "boolean", nullable: false),
                    BlockedKeywordsCsv = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RestrictionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UpdatedByAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_safety_listing_policy_rules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "safety_policy_settings",
                schema: "safety",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DenyUnconfiguredCategories = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedByAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_safety_policy_settings", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "ix_safety_listing_policy_rules_category_code",
                schema: "safety",
                table: "safety_listing_policy_rules",
                column: "CategoryCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "safety_listing_policy_rules",
                schema: "safety");

            migrationBuilder.DropTable(
                name: "safety_policy_settings",
                schema: "safety");
        }
    }
}
