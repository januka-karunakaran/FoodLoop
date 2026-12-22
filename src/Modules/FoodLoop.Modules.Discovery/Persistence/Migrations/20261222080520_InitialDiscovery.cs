using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace FoodLoop.Modules.Discovery.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "discovery");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "recipient_service_areas",
                schema: "discovery",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientOrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CenterLatitude = table.Column<double>(type: "double precision", nullable: false),
                    CenterLongitude = table.Column<double>(type: "double precision", nullable: false),
                    CenterPoint = table.Column<Point>(type: "geography (point)", nullable: false),
                    RadiusMeters = table.Column<double>(type: "double precision", nullable: true),
                    ServicePolygon = table.Column<Polygon>(type: "geography (polygon)", nullable: true),
                    UpdatedByAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recipient_service_areas", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_recipient_service_areas_center_gist",
                schema: "discovery",
                table: "recipient_service_areas",
                column: "CenterPoint")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_recipient_service_areas_org_id",
                schema: "discovery",
                table: "recipient_service_areas",
                column: "RecipientOrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recipient_service_areas_polygon_gist",
                schema: "discovery",
                table: "recipient_service_areas",
                column: "ServicePolygon")
                .Annotation("Npgsql:IndexMethod", "gist");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recipient_service_areas",
                schema: "discovery");
        }
    }
}
