using System.Security.Claims;
using ERP.Controllers;
using ERP.Data;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace ERP.Tests;

public class BarcodeManagementTests
{
    private class TestCompanyContext : ICompanyContext
    {
        public int? CurrentCompanyId { get; set; } = 1;
        public string? CurrentCompanyCode { get; set; } = "CMP1";
        public string? CurrentCompanyName { get; set; } = "Company One";
        public int? CompanyId => CurrentCompanyId;
        public string? CompanyCode => CurrentCompanyCode;
        public string? CompanyName => CurrentCompanyName;
        public bool HasActiveCompany => CurrentCompanyId.HasValue && CurrentCompanyId.Value > 0;
        public bool HasCompanyContext => HasActiveCompany;
        public bool IsSuperAdmin { get; set; } = false;
        public bool IsAuthenticated => true;

        public void SetCompanyOverride(int? companyId, string? companyCode, string? companyName)
        {
            CurrentCompanyId = companyId;
            CurrentCompanyCode = companyCode;
            CurrentCompanyName = companyName;
        }
    }

    private sealed class TestFixture : IDisposable
    {
        public AppDbContext Context { get; }
        public TestCompanyContext CompanyContext { get; }
        public SettingsService SettingsService { get; }
        public InventoryService InventoryService { get; }
        public BarcodeService BarcodeService { get; }
        public MasterService MasterService { get; }

        public TestFixture()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            CompanyContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 1 };
            Context = new AppDbContext(options, CompanyContext);

            Context.Companies.AddRange(
                new Company { Id = 1, CompanyName = "VMR Retail Store", CompanyCode = "VMR1", IsActive = true },
                new Company { Id = 2, CompanyName = "Qubrix Wholesale", CompanyCode = "QUB2", IsActive = true }
            );
            Context.Categories.AddRange(
                new Category { Id = 1, CompanyId = 1, CategoryName = "Groceries", IsActive = true },
                new Category { Id = 2, CompanyId = 2, CategoryName = "Hardware", IsActive = true }
            );
            Context.Units.AddRange(
                new Unit { Id = 1, CompanyId = 1, UnitName = "Pieces", UnitSymbol = "PCS", IsActive = true },
                new Unit { Id = 2, CompanyId = 2, UnitName = "Boxes", UnitSymbol = "BOX", IsActive = true }
            );
            Context.Warehouses.AddRange(
                new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "WH1", WarehouseName = "Main Store", IsActive = true },
                new Warehouse { Id = 2, CompanyId = 2, WarehouseCode = "WH2", WarehouseName = "Warehouse B", IsActive = true }
            );
            Context.Taxes.Add(new Tax { Id = 1, CompanyId = 1, TaxName = "GST 18%", TaxPercentage = 18m, IsActive = true });

            Context.Products.AddRange(
                new Product
                {
                    Id = 1,
                    CompanyId = 1,
                    ProductCode = "MILK-1L",
                    ProductName = "Fresh Milk 1L",
                    CategoryId = 1,
                    UnitId = 1,
                    WarehouseId = 1,
                    TaxId = 1,
                    GSTPercentage = 18m,
                    PurchasePrice = 42m,
                    SalesPrice = 55m,
                    MRP = 60m,
                    CurrentStock = 12m,
                    MinimumStock = 3m,
                    IsBarcodeEnabled = true,
                    IsActive = true
                },
                new Product
                {
                    Id = 2,
                    CompanyId = 1,
                    ProductCode = "RICE-5K",
                    ProductName = "Basmati Rice 5kg",
                    CategoryId = 1,
                    UnitId = 1,
                    WarehouseId = 1,
                    GSTPercentage = 5m,
                    PurchasePrice = 320m,
                    SalesPrice = 390m,
                    MRP = 420m,
                    CurrentStock = 25m,
                    MinimumStock = 5m,
                    IsBarcodeEnabled = true,
                    IsActive = true
                },
                new Product
                {
                    Id = 3,
                    CompanyId = 2,
                    ProductCode = "BOLT-M8",
                    ProductName = "Hex Bolt M8",
                    CategoryId = 2,
                    UnitId = 2,
                    WarehouseId = 2,
                    GSTPercentage = 18m,
                    PurchasePrice = 80m,
                    SalesPrice = 120m,
                    MRP = 140m,
                    CurrentStock = 50m,
                    IsBarcodeEnabled = true,
                    IsActive = true
                }
            );
            Context.SaveChanges();

            SettingsService = new SettingsService(Context, NullLogger<SettingsService>.Instance);
            SettingsService.EnsureSystemSettingsInitializedAsync().GetAwaiter().GetResult();
            SettingsService.EnsureDefaultSettingsForCompanyAsync(1).GetAwaiter().GetResult();
            SettingsService.EnsureDefaultSettingsForCompanyAsync(2).GetAwaiter().GetResult();

            InventoryService = new InventoryService(Context);
            BarcodeService = new BarcodeService(
                Context,
                CompanyContext,
                SettingsService,
                InventoryService,
                Mock.Of<IAuditService>(),
                null,
                NullLogger<BarcodeService>.Instance);

            MasterService = new MasterService(
                Context,
                Mock.Of<IPdfProductParserService>(),
                CompanyContext,
                Mock.Of<IAuditService>(),
                SettingsService);

            // Switch to strict non-SuperAdmin company-isolated mode for tests
            CompanyContext.IsSuperAdmin = false;
        }

        public void Dispose() => Context.Dispose();
    }

    [Fact]
    public void BarcodeHelper_ValidatesFormatsAndCheckDigits_WithoutRandomEan13()
    {
        Assert.True(BarcodeHelper.ValidateBarcode("4006381333931", BarcodeHelper.TypeEan13).IsValid);
        Assert.False(BarcodeHelper.ValidateBarcode("4006381333939", BarcodeHelper.TypeEan13).IsValid);
        Assert.False(BarcodeHelper.ValidateBarcode("12345", BarcodeHelper.TypeEan13).IsValid);

        Assert.True(BarcodeHelper.ValidateBarcode("036000291452", BarcodeHelper.TypeUpcA).IsValid);
        Assert.False(BarcodeHelper.ValidateBarcode("036000291459", BarcodeHelper.TypeUpcA).IsValid);

        Assert.True(BarcodeHelper.ValidateBarcode("PRDMILK1L", BarcodeHelper.TypeCode128).IsValid);
        Assert.True(BarcodeHelper.ValidateBarcode("CODE-39-TEST", BarcodeHelper.TypeCode39).IsValid);
        Assert.False(BarcodeHelper.ValidateBarcode("bad_lower", BarcodeHelper.TypeCode39).IsValid);

        var candidate = BarcodeHelper.BuildInternalCode128Candidate("PRD", "MILK-1L", 0);
        Assert.StartsWith("PRD", candidate);
        Assert.NotEqual(BarcodeHelper.TypeEan13, BarcodeHelper.NormalizeBarcodeType(candidate));

        var svg128 = BarcodeHelper.RenderBarcodeSvg("PRDMILK1L", BarcodeHelper.TypeCode128);
        var svgEan = BarcodeHelper.RenderBarcodeSvg("4006381333931", BarcodeHelper.TypeEan13);
        var svgUpc = BarcodeHelper.RenderBarcodeSvg("036000291452", BarcodeHelper.TypeUpcA);
        var svg39 = BarcodeHelper.RenderBarcodeSvg("BOLT-M8", BarcodeHelper.TypeCode39);
        Assert.Contains("<svg", svg128);
        Assert.Contains("<rect", svg128);
        Assert.Contains("<svg", svgEan);
        Assert.Contains("<svg", svgUpc);
        Assert.Contains("<svg", svg39);
    }

    [Fact]
    public async Task BarcodeService_MultiBarcode_Primary_Toggle_Delete_DuplicateValidation()
    {
        using var fx = new TestFixture();

        var b1 = await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "PRDMILK1L",
            BarcodeType = "Code 128",
            IsPrimary = true
        });
        Assert.True(b1.IsPrimary);
        Assert.True(b1.IsActive);

        // Assign second manufacturer EAN-13 barcode
        var b2 = await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "4006381333931",
            BarcodeType = "EAN-13",
            IsPrimary = false
        });
        Assert.False(b2.IsPrimary);

        // Duplicate within same company must fail even on a different product
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
            {
                ProductId = 2,
                BarcodeValue = "4006381333931",
                BarcodeType = "EAN-13"
            }));

        // Switch primary to EAN-13
        var updatedPrimary = await fx.BarcodeService.SetPrimaryBarcodeAsync(b2.Id);
        Assert.True(updatedPrimary.IsPrimary);

        var prodAfterPrimary = await fx.Context.Products.FindAsync(1);
        Assert.Equal("4006381333931", prodAfterPrimary!.Barcode);

        // Toggle secondary barcode disabled -> lookup must reject with Inactive
        await fx.BarcodeService.ToggleBarcodeStatusAsync(b1.Id, false);
        var inactiveLookup = await fx.BarcodeService.LookupByBarcodeAsync("PRDMILK1L");
        Assert.False(inactiveLookup.Found);
        Assert.Equal("Inactive", inactiveLookup.Status);

        // Re-enable -> lookup works again
        await fx.BarcodeService.ToggleBarcodeStatusAsync(b1.Id, true);
        var activeLookup = await fx.BarcodeService.LookupByBarcodeAsync("PRDMILK1L");
        Assert.True(activeLookup.Found);
        Assert.Equal(1, activeLookup.ProductId);

        // Delete current primary -> promotes remaining active barcode cleanly
        var deleted = await fx.BarcodeService.DeleteProductBarcodeAsync(b2.Id);
        Assert.True(deleted);

        var prodAfterDelete = await fx.Context.Products.FindAsync(1);
        Assert.Equal("PRDMILK1L", prodAfterDelete!.Barcode);
    }

    [Fact]
    public async Task BarcodeService_EnforcesStrictMultiCompanyIsolation()
    {
        using var fx = new TestFixture();

        // Company 1 assigns manufacturer EAN-13 & internal code
        var c1Ean = await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "4006381333931",
            BarcodeType = "EAN-13",
            IsPrimary = true
        });
        await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "CMP1-EXCLUSIVE",
            BarcodeType = "Code 128"
        });

        // Switch to Company 2
        fx.CompanyContext.CurrentCompanyId = 2;

        // Company 2 cannot look up Company 1 exclusive barcode
        var leakCheck = await fx.BarcodeService.LookupByBarcodeAsync("CMP1-EXCLUSIVE");
        Assert.False(leakCheck.Found);
        Assert.Equal("NotFound", leakCheck.Status);

        // Company 2 CAN register same manufacturer EAN-13 for its own Product #3
        var c2Ean = await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 3,
            BarcodeValue = "4006381333931",
            BarcodeType = "EAN-13",
            IsPrimary = true
        });
        Assert.Equal(2, c2Ean.CompanyId);
        Assert.Equal(3, c2Ean.ProductId);

        var lookupC2 = await fx.BarcodeService.LookupByBarcodeAsync("4006381333931");
        Assert.True(lookupC2.Found);
        Assert.Equal(3, lookupC2.ProductId);

        // Company 2 cannot mutate or read Company 1 barcode/product
        await Assert.ThrowsAsync<KeyNotFoundException>(() => fx.BarcodeService.GetByProductIdAsync(1));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => fx.BarcodeService.SetPrimaryBarcodeAsync(c1Ean.Id));
        Assert.False(await fx.BarcodeService.DeleteProductBarcodeAsync(c1Ean.Id));
    }

    [Fact]
    public async Task BarcodeService_RespectsAllCompanyBarcodeSettings()
    {
        using var fx = new TestFixture();

        await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "PRD-M1",
            BarcodeType = "Code 128",
            IsPrimary = true
        });

        // Turn off AllowMultipleBarcodes -> second barcode blocked
        var settings = await fx.BarcodeService.GetSettingsAsync();
        settings.AllowMultipleBarcodes = false;
        await fx.BarcodeService.SaveSettingsAsync(settings);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
            {
                ProductId = 1,
                BarcodeValue = "PRD-M1-ALT",
                BarcodeType = "Code 128"
            }));

        // Turn off AutoGenerateBarcode -> generation blocked, manual still allowed on another product
        settings.AutoGenerateBarcode = false;
        await fx.BarcodeService.SaveSettingsAsync(settings);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fx.BarcodeService.GenerateInternalCode128Async(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fx.BarcodeService.BulkGenerateBarcodesAsync(new BarcodeBulkGenerateRequest()));

        // Unknown barcode registration off vs on
        settings.AllowUnknownBarcodeRegistration = false;
        await fx.BarcodeService.SaveSettingsAsync(settings);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            fx.BarcodeService.RegisterUnknownBarcodeAsync(new RegisterUnknownBarcodeRequest
            {
                ProductId = 2,
                BarcodeValue = "8901234567896" // check
            }));

        settings.AllowUnknownBarcodeRegistration = true;
        await fx.BarcodeService.SaveSettingsAsync(settings);
        var regResult = await fx.BarcodeService.RegisterUnknownBarcodeAsync(new RegisterUnknownBarcodeRequest
        {
            ProductId = 2,
            BarcodeValue = "4006381333931",
            BarcodeType = "EAN-13",
            MakePrimary = true
        });
        Assert.True(regResult.Found);
        Assert.Equal(2, regResult.ProductId);

        // Disable module entirely -> lookup & add rejected
        settings.EnableBarcodeModule = false;
        await fx.BarcodeService.SaveSettingsAsync(settings);
        var disabledLookup = await fx.BarcodeService.LookupByBarcodeAsync("PRD-M1");
        Assert.False(disabledLookup.Found);
        Assert.Equal("ModuleDisabled", disabledLookup.Status);
    }

    [Fact]
    public async Task BarcodeService_LookupReturnsPricingTaxAndWarehouseStock_AndRespectsProductToggle()
    {
        using var fx = new TestFixture();

        await fx.InventoryService.UpdateOpeningStockAsync(1, 9m, 1);
        await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "MILK-SCAN-01",
            BarcodeType = "Code 128",
            IsPrimary = true
        });

        var res = await fx.BarcodeService.LookupByBarcodeAsync("MILK-SCAN-01", warehouseId: 1);
        Assert.True(res.Found);
        Assert.Equal(55m, res.SalesPrice);
        Assert.Equal(42m, res.PurchasePrice);
        Assert.Equal(18m, res.GSTPercentage);
        Assert.Equal(9m, res.WarehouseStock);
        Assert.False(res.AllowNegativeStock);

        // Disabling barcode on the product itself blocks scanning
        var product = await fx.Context.Products.FindAsync(1);
        product!.IsBarcodeEnabled = false;
        await fx.Context.SaveChangesAsync();

        var disabledRes = await fx.BarcodeService.LookupByBarcodeAsync("MILK-SCAN-01");
        Assert.False(disabledRes.Found);
        Assert.Equal("BarcodeDisabled", disabledRes.Status);
    }

    [Fact]
    public async Task BarcodeService_BulkGenerateAndLabelPrinting_WorksCorrectly()
    {
        using var fx = new TestFixture();

        await fx.BarcodeService.AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = 1,
            BarcodeValue = "EXISTING-1",
            BarcodeType = "Code 128",
            IsPrimary = true
        });

        var bulk = await fx.BarcodeService.BulkGenerateBarcodesAsync(new BarcodeBulkGenerateRequest
        {
            OnlyProductsWithoutBarcode = true,
            MakePrimary = true
        });

        Assert.Equal(2, bulk.TotalTargeted);
        Assert.Equal(1, bulk.GeneratedCount);
        Assert.Equal(1, bulk.SkippedCount);

        var printModel = await fx.BarcodeService.GetPrintLabelsAsync(new BarcodeLabelPrintRequest
        {
            LabelSize = "50x25mm",
            ShowCompanyName = true,
            ShowProductName = true,
            ShowProductCode = true,
            ShowSellingPrice = true,
            Items = new List<BarcodeLabelSelectionItem>
            {
                new() { ProductId = 1, Quantity = 3 },
                new() { ProductId = 2, Quantity = 2 }
            }
        });

        Assert.Equal("VMR Retail Store", printModel.CompanyName);
        Assert.Equal(2, printModel.SelectedLabels.Count);
        Assert.Equal(3, printModel.SelectedLabels[0].Quantity);
        Assert.Contains("<svg", printModel.SelectedLabels[0].BarcodeSvg);
    }

    [Fact]
    public async Task MasterService_SaveProduct_SyncsProductBarcodesAndValidatesSymbology()
    {
        using var fx = new TestFixture();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fx.MasterService.SaveProductAsync(new Product
            {
                CompanyId = 1,
                ProductCode = "TEA-100",
                ProductName = "Green Tea",
                Barcode = "4006381333939" // Invalid EAN-13 check digit
            }, "EAN-13"));

        var saved = await fx.MasterService.SaveProductAsync(new Product
        {
            CompanyId = 1,
            ProductCode = "TEA-100",
            ProductName = "Green Tea",
            SalesPrice = 150m,
            Barcode = "4006381333931"
        }, "EAN-13");

        var pb = await fx.Context.ProductBarcodes.FirstOrDefaultAsync(x => x.ProductId == saved.Id);
        Assert.NotNull(pb);
        Assert.Equal("4006381333931", pb!.BarcodeValue);
        Assert.Equal("EAN-13", pb.BarcodeType);
        Assert.True(pb.IsPrimary);
    }

    [Fact]
    public async Task BarcodeApiController_EndpointsReturnProperHttpResponses()
    {
        using var fx = new TestFixture();
        var api = new BarcodeApiController(fx.BarcodeService, NullLogger<BarcodeApiController>.Instance);

        var genAction = await api.Generate(new BarcodeGenerateRequest { ProductId = 1, AssignToProduct = true, MakePrimary = true });
        var genOk = Assert.IsType<OkObjectResult>(genAction);
        var envelope = Assert.IsType<ApiResponse>(genOk.Value);
        var genResult = Assert.IsType<BarcodeGenerateResult>(envelope.Data);
        Assert.Equal("PRDMILK-1L", genResult.BarcodeValue);

        var lookupOk = Assert.IsType<OkObjectResult>(await api.LookupByBarcode(genResult.BarcodeValue));
        Assert.NotNull(lookupOk.Value);

        var lookupNotFound = Assert.IsType<NotFoundObjectResult>(await api.LookupByBarcode("NO-SUCH-CODE"));
        Assert.Equal(404, lookupNotFound.StatusCode);

        var listOk = Assert.IsType<OkObjectResult>(await api.GetByProduct(1));
        Assert.NotNull(listOk.Value);
    }

    [Fact]
    public async Task PermissionService_GrantsExpectedBarcodeManagementPermissionsByRole()
    {
        using var fx = new TestFixture();

        var store = Mock.Of<IUserStore<AppUser>>();
        var userMgr = new Mock<UserManager<AppUser>>(store, null!, null!, null!, null!, null!, null!, null!, null!);

        var salesUser = new AppUser { Id = "u-sales", UserName = "sales@test.com" };
        var purchaseUser = new AppUser { Id = "u-purch", UserName = "purch@test.com" };

        var salesPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "u-sales"),
            new Claim(ClaimTypes.Role, "Sales User")
        }, "Test"));

        var purchasePrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "u-purch"),
            new Claim(ClaimTypes.Role, "Purchase User")
        }, "Test"));

        userMgr.Setup(m => m.GetUserAsync(salesPrincipal)).ReturnsAsync(salesUser);
        userMgr.Setup(m => m.GetRolesAsync(salesUser)).ReturnsAsync(new[] { "Sales User" });
        userMgr.Setup(m => m.GetUserAsync(purchasePrincipal)).ReturnsAsync(purchaseUser);
        userMgr.Setup(m => m.GetRolesAsync(purchaseUser)).ReturnsAsync(new[] { "Purchase User" });

        var perm = new PermissionService(userMgr.Object, fx.Context);

        Assert.True(await perm.HasPermissionAsync(salesPrincipal, "Barcode Management", "View"));
        Assert.False(await perm.HasPermissionAsync(salesPrincipal, "Barcode Management", "Edit"));
        Assert.False(await perm.HasPermissionAsync(salesPrincipal, "Barcode Management", "Delete"));

        Assert.True(await perm.HasPermissionAsync(purchasePrincipal, "Barcode Management", "View"));
        Assert.True(await perm.HasPermissionAsync(purchasePrincipal, "Barcode Management", "Edit"));
        Assert.False(await perm.HasPermissionAsync(purchasePrincipal, "Barcode Management", "Delete"));
    }

    [Fact]
    public async Task BarcodeIntegration_SalesPurchaseAndInventory_WorkWithScannedBarcodes()
    {
        using var fx = new TestFixture();

        fx.CompanyContext.IsSuperAdmin = true;
        fx.Context.Customers.Add(new Customer { Id = 1, CompanyId = 1, CustomerName = "Walk-in POS Customer", CustomerCode = "CUST-POS", IsActive = true });
        fx.Context.Suppliers.Add(new Supplier { Id = 1, CompanyId = 1, SupplierName = "Dairy Distributor", SupplierCode = "SUPP-01", IsActive = true });
        await fx.Context.SaveChangesAsync();
        fx.CompanyContext.IsSuperAdmin = false;

        // 1. Purchase registers unknown vendor EAN-13 barcode and receives +10 stock via PurchaseService
        var registered = await fx.BarcodeService.RegisterUnknownBarcodeAsync(new RegisterUnknownBarcodeRequest
        {
            ProductId = 1,
            BarcodeValue = "4006381333931",
            BarcodeType = "EAN-13",
            MakePrimary = true
        });
        Assert.True(registered.Found);

        var purchaseService = new PurchaseService(fx.Context, fx.SettingsService);
        var purchaseInv = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-SCAN-01",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            Status = "Posted",
            SubTotal = registered.PurchasePrice * 10m,
            TaxAmount = 0m,
            GrandTotal = registered.PurchasePrice * 10m,
            BalanceAmount = registered.PurchasePrice * 10m,
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new()
                {
                    ProductId = registered.ProductId!.Value,
                    ProductName = registered.ProductName,
                    Quantity = 10m,
                    Rate = registered.PurchasePrice,
                    Amount = registered.PurchasePrice * 10m
                }
            }
        };
        await purchaseService.SaveInvoiceAsync(purchaseInv);

        // Stock should now be initial 12 + 10 = 22
        var afterPurchase = await fx.BarcodeService.LookupByBarcodeAsync("4006381333931");
        Assert.Equal(22m, afterPurchase.CurrentStock);

        // 2. POS scans EAN-13 barcode -> builds SalesInvoice with fetched SalesPrice + GST -> deducts 2 units
        var salesService = new SalesService(fx.Context, fx.SettingsService, fx.CompanyContext);
        var lineSubtotal = afterPurchase.SalesPrice * 2m;
        var lineTax = lineSubtotal * (afterPurchase.GSTPercentage / 100m);
        var salesInv = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-POS-01",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            Status = "Posted",
            WithGST = true,
            SubTotal = lineSubtotal,
            TaxAmount = lineTax,
            GrandTotal = lineSubtotal + lineTax,
            BalanceAmount = lineSubtotal + lineTax,
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new()
                {
                    ProductId = afterPurchase.ProductId!.Value,
                    ProductName = afterPurchase.ProductName,
                    Quantity = 2m,
                    Rate = afterPurchase.SalesPrice,
                    TaxPercentage = afterPurchase.GSTPercentage,
                    TaxAmount = lineTax,
                    Amount = lineSubtotal + lineTax
                }
            }
        };
        await salesService.SaveInvoiceAsync(salesInv);

        // Stock should now be 22 - 2 = 20
        var afterSale = await fx.BarcodeService.LookupByBarcodeAsync("4006381333931");
        Assert.Equal(20m, afterSale.CurrentStock);

        // 3. Inventory adjustment via existing InventoryService adjusts +3 units
        await fx.InventoryService.SaveStockAdjustmentAsync(new StockAdjustment
        {
            CompanyId = 1,
            AdjustmentNumber = "ADJ-SCAN-01",
            AdjustmentDate = DateTime.Today,
            WarehouseId = 1,
            AdjustmentType = "Addition",
            Remarks = "Barcode audit reconciliation",
            IsActive = true,
            Items = new List<StockAdjustmentItem>
            {
                new()
                {
                    ProductId = afterSale.ProductId!.Value,
                    Quantity = 3m,
                    Rate = afterSale.PurchasePrice
                }
            }
        });

        var afterAdjustment = await fx.BarcodeService.LookupByBarcodeAsync("4006381333931");
        Assert.Equal(23m, afterAdjustment.CurrentStock);
        Assert.True(await fx.Context.StockTransactions.AnyAsync(t => t.ProductId == 1));
    }
}
