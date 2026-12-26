using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.DATA.Migrations
{
    /// <inheritdoc />
    public partial class AddCodigoProveedorVariante : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodigoProveedor",
                table: "ProductoVariantes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductoVariantes_CodigoProveedor",
                table: "ProductoVariantes",
                column: "CodigoProveedor");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductoVariantes_CodigoProveedor",
                table: "ProductoVariantes");

            migrationBuilder.DropColumn(
                name: "CodigoProveedor",
                table: "ProductoVariantes");
        }
    }
}
