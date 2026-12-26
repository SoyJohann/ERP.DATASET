using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ERP.DATA.Migrations
{
    /// <inheritdoc />
    public partial class AddUnidadesRecepcionCompraYCalidadPorUnidad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FechaVencimiento",
                table: "DetallesRecepcion",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Lote",
                table: "DetallesRecepcion",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UbicacionFisica",
                table: "DetallesRecepcion",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "UnidadesRecepcionCompra",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecepcionCompraId = table.Column<int>(type: "integer", nullable: false),
                    DetalleRecepcionCompraId = table.Column<int>(type: "integer", nullable: false),
                    DetalleOrdenCompraId = table.Column<int>(type: "integer", nullable: false),
                    ProductoVarianteId = table.Column<int>(type: "integer", nullable: false),
                    SerialNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Lote = table.Column<string>(type: "text", nullable: true),
                    FechaVencimiento = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UbicacionFisica = table.Column<string>(type: "text", nullable: true),
                    Estado = table.Column<int>(type: "integer", nullable: false),
                    QualityReviewId = table.Column<int>(type: "integer", nullable: true),
                    MotivoRechazo = table.Column<string>(type: "text", nullable: true),
                    UnidadProductoId = table.Column<int>(type: "integer", nullable: true),
                    CreatedBy = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnidadesRecepcionCompra", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UnidadesRecepcionCompra_DetalleOrdenCompra_DetalleOrdenComp~",
                        column: x => x.DetalleOrdenCompraId,
                        principalTable: "DetalleOrdenCompra",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UnidadesRecepcionCompra_DetallesRecepcion_DetalleRecepcionC~",
                        column: x => x.DetalleRecepcionCompraId,
                        principalTable: "DetallesRecepcion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UnidadesRecepcionCompra_ProductoVariantes_ProductoVarianteId",
                        column: x => x.ProductoVarianteId,
                        principalTable: "ProductoVariantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UnidadesRecepcionCompra_QualityReviews_QualityReviewId",
                        column: x => x.QualityReviewId,
                        principalTable: "QualityReviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_UnidadesRecepcionCompra_RecepcionesDeCompra_RecepcionCompra~",
                        column: x => x.RecepcionCompraId,
                        principalTable: "RecepcionesDeCompra",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UnidadesRecepcionCompra_UnidadesProductos_UnidadProductoId",
                        column: x => x.UnidadProductoId,
                        principalTable: "UnidadesProductos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_DetalleOrdenCompraId",
                table: "UnidadesRecepcionCompra",
                column: "DetalleOrdenCompraId");

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_DetalleRecepcionCompraId",
                table: "UnidadesRecepcionCompra",
                column: "DetalleRecepcionCompraId");

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_ProductoVarianteId",
                table: "UnidadesRecepcionCompra",
                column: "ProductoVarianteId");

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_QualityReviewId",
                table: "UnidadesRecepcionCompra",
                column: "QualityReviewId");

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_RecepcionCompraId",
                table: "UnidadesRecepcionCompra",
                column: "RecepcionCompraId");

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_SerialNumber",
                table: "UnidadesRecepcionCompra",
                column: "SerialNumber");

            migrationBuilder.CreateIndex(
                name: "IX_UnidadesRecepcionCompra_UnidadProductoId",
                table: "UnidadesRecepcionCompra",
                column: "UnidadProductoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UnidadesRecepcionCompra");

            migrationBuilder.DropColumn(
                name: "FechaVencimiento",
                table: "DetallesRecepcion");

            migrationBuilder.DropColumn(
                name: "Lote",
                table: "DetallesRecepcion");

            migrationBuilder.DropColumn(
                name: "UbicacionFisica",
                table: "DetallesRecepcion");
        }
    }
}
