using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Notifications.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "notification_preferences",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmailOptIn = table.Column<bool>(type: "boolean", nullable: false),
                    RealtimeOptIn = table.Column<bool>(type: "boolean", nullable: false),
                    SavedSearchEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SavedCategoryFilter = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    SavedLatitude = table.Column<double>(type: "double precision", nullable: true),
                    SavedLongitude = table.Column<double>(type: "double precision", nullable: true),
                    SavedRadiusKm = table.Column<double>(type: "double precision", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_preferences", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_notification_preferences_AccountId",
                schema: "notifications",
                table: "notification_preferences",
                column: "AccountId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notification_preferences",
                schema: "notifications");
        }
    }
}
