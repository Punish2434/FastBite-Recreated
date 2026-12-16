using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FastBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "Orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "OrderLine",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MenuItemId",
                table: "OrderLine",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Email",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "OrderLine");

            migrationBuilder.DropColumn(
                name: "MenuItemId",
                table: "OrderLine");
        }
    }
}
