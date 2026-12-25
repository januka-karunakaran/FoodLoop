using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodLoop.Modules.Notifications.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationDeliveryLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "notification_delivery_logs",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutboxEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false),
                    ErrorSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AttemptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_delivery_logs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_notification_delivery_logs_OutboxEventId",
                schema: "notifications",
                table: "notification_delivery_logs",
                column: "OutboxEventId");

            migrationBuilder.CreateIndex(
                name: "IX_notification_delivery_logs_OutboxEventId_RecipientAccountId~",
                schema: "notifications",
                table: "notification_delivery_logs",
                columns: new[] { "OutboxEventId", "RecipientAccountId", "Channel" },
                unique: true,
                filter: "\"Status\" = 'Succeeded'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notification_delivery_logs",
                schema: "notifications");
        }
    }
}
