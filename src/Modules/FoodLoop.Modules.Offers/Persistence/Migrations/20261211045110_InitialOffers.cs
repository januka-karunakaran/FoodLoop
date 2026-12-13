using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace FoodLoop.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "offers");

            migrationBuilder.CreateTable(
                name: "food_categories",
                schema: "offers",
                columns: table => new
                {
                    Category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    RequiresColdChainByDefault = table.Column<bool>(type: "boolean", nullable: false),
                    AllowedUnitsCsv = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_food_categories", x => x.Category);
                });

            migrationBuilder.CreateTable(
                name: "measurement_units",
                schema: "offers",
                columns: table => new
                {
                    Unit = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Symbol = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_measurement_units", x => x.Unit);
                });

            migrationBuilder.InsertData(
                schema: "offers",
                table: "food_categories",
                columns: new[] { "Category", "AllowedUnitsCsv", "Code", "DisplayName", "RequiresColdChainByDefault" },
                values: new object[,]
                {
                    { "BakeryAndPastry", "Loaf,Pack,Portion,Kilogram,Gram", "BAKERY_PASTRY", "Bakery & Pastry", false },
                    { "Beverages", "Liter,Milliliter,Pack,Crate", "BEVERAGES", "Beverages", false },
                    { "DairyAndChilled", "Liter,Milliliter,Kilogram,Gram,Pack", "DAIRY_CHILLED", "Dairy & Chilled", true },
                    { "DryAndPackaged", "Kilogram,Gram,Pack,Crate", "DRY_PACKAGED", "Dry & Packaged", false },
                    { "FreshProduce", "Kilogram,Gram,Crate,Pack", "FRESH_PRODUCE", "Fresh Produce", false },
                    { "PreparedMeals", "Portion,Pack,Kilogram,Gram", "PREPARED_MEALS", "Prepared Meals", true }
                });

            migrationBuilder.InsertData(
                schema: "offers",
                table: "measurement_units",
                columns: new[] { "Unit", "Code", "DisplayName", "Symbol" },
                values: new object[,]
                {
                    { "Crate", "CRATE", "Crate", "crate" },
                    { "Gram", "G", "Gram", "g" },
                    { "Kilogram", "KG", "Kilogram", "kg" },
                    { "Liter", "L", "Liter", "L" },
                    { "Loaf", "LOAF", "Loaf", "loaf" },
                    { "Milliliter", "ML", "Milliliter", "mL" },
                    { "Pack", "PACK", "Pack", "pack" },
                    { "Portion", "PORTION", "Portion", "portion" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_food_categories_code",
                schema: "offers",
                table: "food_categories",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_measurement_units_code",
                schema: "offers",
                table: "measurement_units",
                column: "Code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "food_categories",
                schema: "offers");

            migrationBuilder.DropTable(
                name: "measurement_units",
                schema: "offers");
        }
    }
}
