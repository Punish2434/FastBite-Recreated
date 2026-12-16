using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FastBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class OfferPicture : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "Picture",
                table: "Offers",
                type: "BLOB",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Picture",
                table: "Offers");
        }
    }
}
