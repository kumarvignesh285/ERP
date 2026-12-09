using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Migrations
{
    /// <inheritdoc />
    public partial class AddBarcodeManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsBarcodeEnabled",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "ProductBarcodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    BarcodeValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    BarcodeType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductBarcodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductBarcodes_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductBarcodes_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_CompanyId_BarcodeValue",
                table: "ProductBarcodes",
                columns: new[] { "CompanyId", "BarcodeValue" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_CompanyId_BarcodeValue_IsActive",
                table: "ProductBarcodes",
                columns: new[] { "CompanyId", "BarcodeValue", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_CompanyId_ProductId",
                table: "ProductBarcodes",
                columns: new[] { "CompanyId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_ProductId",
                table: "ProductBarcodes",
                column: "ProductId");

            migrationBuilder.Sql(@"
                ;WITH DistinctBarcodes AS (
                    SELECT
                        p.CompanyId,
                        p.Id AS ProductId,
                        LTRIM(RTRIM(p.Barcode)) AS CleanBarcode,
                        CASE
                            WHEN LEN(LTRIM(RTRIM(p.Barcode))) = 13 AND LTRIM(RTRIM(p.Barcode)) NOT LIKE '%[^0-9]%' THEN 'EAN-13'
                            WHEN LEN(LTRIM(RTRIM(p.Barcode))) = 12 AND LTRIM(RTRIM(p.Barcode)) NOT LIKE '%[^0-9]%' THEN 'UPC-A'
                            ELSE 'Code 128'
                        END AS BarcodeType,
                        p.IsActive,
                        p.CreatedAt,
                        ROW_NUMBER() OVER (PARTITION BY p.CompanyId, LOWER(LTRIM(RTRIM(p.Barcode))) ORDER BY p.Id) AS rn
                    FROM [Products] p
                    WHERE p.Barcode IS NOT NULL AND LTRIM(RTRIM(p.Barcode)) <> ''
                )
                INSERT INTO [ProductBarcodes] ([CompanyId], [ProductId], [BarcodeValue], [BarcodeType], [IsPrimary], [IsActive], [CreatedAt], [CreatedBy])
                SELECT
                    d.CompanyId,
                    d.ProductId,
                    d.CleanBarcode,
                    d.BarcodeType,
                    1,
                    d.IsActive,
                    ISNULL(d.CreatedAt, GETUTCDATE()),
                    'MigrationBackfill'
                FROM DistinctBarcodes d
                WHERE d.rn = 1
                  AND NOT EXISTS (
                      SELECT 1 FROM [ProductBarcodes] pb
                      WHERE pb.CompanyId = d.CompanyId AND LOWER(pb.BarcodeValue) = LOWER(d.CleanBarcode)
                  );
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductBarcodes");

            migrationBuilder.DropColumn(
                name: "IsBarcodeEnabled",
                table: "Products");
        }
    }
}
