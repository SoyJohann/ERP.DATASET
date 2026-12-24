using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.DATA.Migrations
{
    /// <inheritdoc />
    public partial class AddSalePaymentIdempotencyKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalePayments_SaleId",
                table: "SalePayments");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "SalePayments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalePayments_SaleId_IdempotencyKey",
                table: "SalePayments",
                columns: new[] { "SaleId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalePayments_SaleId_IdempotencyKey",
                table: "SalePayments");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "SalePayments");

            migrationBuilder.CreateIndex(
                name: "IX_SalePayments_SaleId",
                table: "SalePayments",
                column: "SaleId");
        }
    }
}
