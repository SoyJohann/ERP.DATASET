using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.DATA.Migrations
{
    /// <inheritdoc />
    public partial class AddPosPaymentsCollectionsAndRowVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "SaleNumber",
                table: "Sales",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30);

            migrationBuilder.AddColumn<bool>(
                name: "IsInitial",
                table: "SalePayments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PosShiftId",
                table: "SalePayments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CashCollections",
                table: "PosShifts",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.Sql("""
                UPDATE "SalePayments" AS p
                SET "IsInitial" = TRUE
                WHERE p."Id" = (
                    SELECT MIN(p2."Id")
                    FROM "SalePayments" AS p2
                    WHERE p2."SaleId" = p."SaleId"
                );
                """);

            migrationBuilder.CreateIndex(
                name: "IX_SalePayments_PosShiftId",
                table: "SalePayments",
                column: "PosShiftId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalePayments_PosShifts_PosShiftId",
                table: "SalePayments",
                column: "PosShiftId",
                principalTable: "PosShifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalePayments_PosShifts_PosShiftId",
                table: "SalePayments");

            migrationBuilder.DropIndex(
                name: "IX_SalePayments_PosShiftId",
                table: "SalePayments");

            migrationBuilder.DropColumn(
                name: "IsInitial",
                table: "SalePayments");

            migrationBuilder.DropColumn(
                name: "PosShiftId",
                table: "SalePayments");

            migrationBuilder.DropColumn(
                name: "CashCollections",
                table: "PosShifts");

            migrationBuilder.AlterColumn<string>(
                name: "SaleNumber",
                table: "Sales",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);
        }
    }
}
