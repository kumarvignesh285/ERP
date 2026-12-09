using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ERP.Data;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;

namespace ERP.Tests;

public class InventoryAndWarehouseTests
{
    private class TestCompanyContext : ICompanyContext
    {
        public int? CurrentCompanyId { get; set; } = 1;
        public string? CurrentCompanyCode { get; set; } = "COMP_A";
        public string? CurrentCompanyName { get; set; } = "Company Alpha";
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

    private (AppDbContext Context, TestCompanyContext CompanyContext) CreateSeededDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var companyContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 1 };
        var context = new AppDbContext(options, companyContext);

        // Seed Company
        context.Companies.Add(new Company { Id = 1, CompanyName = "Company Alpha", CompanyCode = "COMP_A", IsActive = true });

        // Seed Warehouses
        context.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseName = "Main Store", WarehouseCode = "WH-MAIN", IsActive = true });
        context.Warehouses.Add(new Warehouse { Id = 2, CompanyId = 1, WarehouseName = "Branch Store", WarehouseCode = "WH-BRANCH", IsActive = true });

        // Seed Customer & Supplier
        context.Customers.Add(new Customer { Id = 1, CompanyId = 1, CustomerName = "Acme Corp", CustomerCode = "CUST-ACME", IsActive = true });
        context.Suppliers.Add(new Supplier { Id = 1, CompanyId = 1, SupplierName = "Global Supplies", SupplierCode = "SUPP-GLOBAL", IsActive = true });

        // Seed Product with 100 units total (60 in Main Store, 40 in Branch Store)
        var product = new Product
        {
            Id = 1,
            CompanyId = 1,
            ProductName = "Industrial Valve",
            ProductCode = "VALVE-01",
            PurchasePrice = 100m,
            SalesPrice = 150m,
            CurrentStock = 100m,
            OpeningStock = 100m,
            WarehouseId = 1,
            IsActive = true
        };
        context.Products.Add(product);

        // Seed Stock Transactions representing 60 in WH1 and 40 in WH2
        context.StockTransactions.Add(new StockTransaction
        {
            Id = 1,
            CompanyId = 1,
            ProductId = 1,
            WarehouseId = 1,
            TransactionDate = DateTime.Today.AddDays(-10),
            TransactionType = "Opening",
            ReferenceNumber = "OP-VALVE-01",
            Quantity = 60m,
            Rate = 100m,
            IsActive = true
        });

        context.StockTransactions.Add(new StockTransaction
        {
            Id = 2,
            CompanyId = 1,
            ProductId = 1,
            WarehouseId = 2,
            TransactionDate = DateTime.Today.AddDays(-10),
            TransactionType = "Transfer-In",
            ReferenceNumber = "INIT-TRANSFER",
            Quantity = 40m,
            Rate = 100m,
            IsActive = true
        });

        context.SaveChanges();

        // Switch companyContext to normal active company
        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        return (context, companyContext);
    }

    [Fact]
    public async Task TwoWarehouses_DifferentStockBalances_CalculatedAccurately()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);

        var wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        var wh2Stock = await inventoryService.GetWarehouseStockAsync(1, 2);
        var product = await context.Products.FindAsync(1);

        Assert.Equal(60m, wh1Stock);
        Assert.Equal(40m, wh2Stock);
        Assert.NotNull(product);
        Assert.Equal(100m, product.CurrentStock);
        Assert.Equal(wh1Stock + wh2Stock, product.CurrentStock);
    }

    [Fact]
    public async Task PartialStockTransfer_DeductsSourceAndAddsDestination()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);

        var transfer = new StockTransfer
        {
            CompanyId = 1,
            TransferNumber = "TRF-001",
            TransferDate = DateTime.Today,
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            Status = "Completed",
            IsActive = true,
            Items = new List<StockTransferItem>
            {
                new StockTransferItem { ProductId = 1, Quantity = 15m }
            }
        };

        var saved = await inventoryService.SaveStockTransferAsync(transfer);
        Assert.NotNull(saved);

        var wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        var wh2Stock = await inventoryService.GetWarehouseStockAsync(1, 2);
        var product = await context.Products.FindAsync(1);

        // WH1: 60 - 15 = 45
        Assert.Equal(45m, wh1Stock);
        // WH2: 40 + 15 = 55
        Assert.Equal(55m, wh2Stock);
        // Global stock remains unchanged: 45 + 55 = 100
        Assert.NotNull(product);
        Assert.Equal(100m, product.CurrentStock);
    }

    [Fact]
    public async Task CompleteStockTransfer_MovesAllStockToDestination()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);

        var transfer = new StockTransfer
        {
            CompanyId = 1,
            TransferNumber = "TRF-FULL",
            TransferDate = DateTime.Today,
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            Status = "Completed",
            IsActive = true,
            Items = new List<StockTransferItem>
            {
                new StockTransferItem { ProductId = 1, Quantity = 60m }
            }
        };

        await inventoryService.SaveStockTransferAsync(transfer);

        var wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        var wh2Stock = await inventoryService.GetWarehouseStockAsync(1, 2);
        var product = await context.Products.FindAsync(1);

        Assert.Equal(0m, wh1Stock);
        Assert.Equal(100m, wh2Stock);
        Assert.NotNull(product);
        Assert.Equal(100m, product.CurrentStock);
    }

    [Fact]
    public async Task DEF_CRIT_02_PhysicalStockVerification_InOneWarehouse_PreservesOtherWarehouseStock()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);

        // Before verification: WH1 = 60, WH2 = 40, Global = 100
        // Physical count in WH1 counts 58 units (2 units missing)
        var verification = new PhysicalStockVerification
        {
            CompanyId = 1,
            VerificationNumber = "VERIF-001",
            VerificationDate = DateTime.Today,
            WarehouseId = 1,
            IsActive = true,
            Items = new List<PhysicalStockVerificationItem>
            {
                new PhysicalStockVerificationItem
                {
                    ProductId = 1,
                    PhysicalStock = 58m
                }
            }
        };

        var saved = await inventoryService.SavePhysicalStockVerificationAsync(verification);
        Assert.NotNull(saved);

        var item = saved.Items.First();
        Assert.Equal(60m, item.BookStock); // Computed correctly from WH1, NOT company stock (100)
        Assert.Equal(-2m, item.Variance); // 58 - 60 = -2

        var wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        var wh2Stock = await inventoryService.GetWarehouseStockAsync(1, 2);
        var product = await context.Products.FindAsync(1);

        // WH1 now has 58
        Assert.Equal(58m, wh1Stock);
        // CRITICAL CHECK: WH2 stock must NOT be wiped or overwritten! It must remain 40!
        Assert.Equal(40m, wh2Stock);
        // Company-wide stock must be 98 (100 - 2 = 58 + 40)
        Assert.NotNull(product);
        Assert.Equal(98m, product.CurrentStock);

        // Verify Verification StockTransaction exists for WH1
        var verifTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Verification" && t.ReferenceNumber == "VERIF-001");
        Assert.NotNull(verifTx);
        Assert.Equal(-2m, verifTx.Quantity);
        Assert.Equal(1, verifTx.WarehouseId);

        // Verify reverting on delete
        var (delSuccess, _) = await inventoryService.DeletePhysicalStockVerificationAsync(saved.Id);
        Assert.True(delSuccess);

        var wh1Reverted = await inventoryService.GetWarehouseStockAsync(1, 1);
        var productReverted = await context.Products.FindAsync(1);
        Assert.Equal(60m, wh1Reverted);
        Assert.NotNull(productReverted);
        Assert.Equal(100m, productReverted.CurrentStock);
    }

    [Fact]
    public async Task StockAdjustment_AdditionAndDeduction_UpdatesWarehouseAndGlobalStock()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);

        // Addition adjustment of 10 units in WH1
        var addAdj = new StockAdjustment
        {
            CompanyId = 1,
            AdjustmentNumber = "ADJ-ADD-01",
            AdjustmentDate = DateTime.Today,
            AdjustmentType = "Addition",
            WarehouseId = 1,
            IsActive = true,
            Items = new List<StockAdjustmentItem>
            {
                new StockAdjustmentItem { ProductId = 1, Quantity = 10m, Rate = 100m }
            }
        };

        await inventoryService.SaveStockAdjustmentAsync(addAdj);

        var wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        var product = await context.Products.FindAsync(1);
        Assert.Equal(70m, wh1Stock);
        Assert.NotNull(product);
        Assert.Equal(110m, product.CurrentStock);

        // Deduction adjustment of 5 units in WH1
        var subAdj = new StockAdjustment
        {
            CompanyId = 1,
            AdjustmentNumber = "ADJ-SUB-01",
            AdjustmentDate = DateTime.Today,
            AdjustmentType = "Deduction",
            WarehouseId = 1,
            IsActive = true,
            Items = new List<StockAdjustmentItem>
            {
                new StockAdjustmentItem { ProductId = 1, Quantity = 5m, Rate = 100m }
            }
        };

        await inventoryService.SaveStockAdjustmentAsync(subAdj);

        wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        product = await context.Products.FindAsync(1);
        Assert.Equal(65m, wh1Stock);
        Assert.NotNull(product);
        Assert.Equal(105m, product.CurrentStock);
    }

    [Fact]
    public async Task DEF_HIGH_01_GoodsReceiptNote_IncrementsStock_And_PreventsDuplicateOnInvoice()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        var initialStock = product.CurrentStock; // 100

        // 1. Create GRN for 25 units
        var grn = new GoodsReceiptNote
        {
            CompanyId = 1,
            GRNNumber = "GRN-2026-001",
            GRNDate = DateTime.Today,
            SupplierId = 1,
            Status = "Received",
            IsActive = true,
            Items = new List<GoodsReceiptNoteItem>
            {
                new GoodsReceiptNoteItem { ProductId = 1, ProductName = product.ProductName, Quantity = 25m, Rate = 100m }
            }
        };

        var savedGrn = await purchaseService.SaveGRNAsync(grn);
        Assert.NotNull(savedGrn);

        // Verify GRN increased stock
        product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        Assert.Equal(initialStock + 25m, product.CurrentStock); // 125

        // Verify GRN transaction was recorded
        var grnTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "GRN" && t.ReferenceNumber == "GRN-2026-001");
        Assert.NotNull(grnTx);
        Assert.Equal(25m, grnTx.Quantity);

        // 2. Later, save Purchase Invoice referencing this GoodsReceiptNoteId
        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-2026-001",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            GoodsReceiptNoteId = savedGrn.Id, // Linked to GRN
            Status = "Posted",
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem { ProductId = 1, ProductName = product.ProductName, Quantity = 25m, Rate = 100m, Amount = 2500m }
            }
        };

        var savedInvoice = await purchaseService.SaveInvoiceAsync(invoice);
        Assert.NotNull(savedInvoice);

        // CRITICAL CHECK: Stock must NOT be incremented a second time! Still 125!
        product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        Assert.Equal(initialStock + 25m, product.CurrentStock); // Still 125

        // Verify NO duplicate "Purchase" stock transaction was created
        var duplicatePurchaseTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Purchase" && t.ReferenceNumber == "PINV-2026-001");
        Assert.Null(duplicatePurchaseTx);
    }

    [Fact]
    public async Task DEF_HIGH_01_DeliveryChallan_DecrementsStock_And_PreventsDuplicateOnInvoice()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        var initialStock = product.CurrentStock; // 100

        // 1. Create Delivery Challan for 18 units
        var challan = new DeliveryChallan
        {
            CompanyId = 1,
            ChallanNumber = "DC-2026-001",
            ChallanDate = DateTime.Today,
            CustomerId = 1,
            Status = "Dispatched",
            IsActive = true,
            Items = new List<DeliveryChallanItem>
            {
                new DeliveryChallanItem { ProductId = 1, ProductName = product.ProductName, Quantity = 18m, Rate = 150m, Amount = 2700m }
            }
        };

        var savedChallan = await salesService.SaveDeliveryChallanAsync(challan);
        Assert.NotNull(savedChallan);

        // Verify Challan decremented stock
        product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        Assert.Equal(initialStock - 18m, product.CurrentStock); // 82

        // Verify Challan transaction was recorded
        var challanTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Challan" && t.ReferenceNumber == "DC-2026-001");
        Assert.NotNull(challanTx);
        Assert.Equal(-18m, challanTx.Quantity);

        // 2. Later, save Sales Invoice referencing this Delivery Challan
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-2026-001",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            ReferenceNumber = "DC-2026-001", // References Challan
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, ProductName = product.ProductName, Quantity = 18m, Rate = 150m, Amount = 2700m }
            }
        };

        var savedInvoice = await salesService.SaveInvoiceAsync(invoice);
        Assert.NotNull(savedInvoice);

        // CRITICAL CHECK: Stock must NOT be decremented a second time! Still 82!
        product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        Assert.Equal(initialStock - 18m, product.CurrentStock); // Still 82

        // Verify NO duplicate "Sales" stock transaction was created
        var duplicateSalesTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Sales" && t.ReferenceNumber == "SINV-2026-001");
        Assert.Null(duplicateSalesTx);
    }

    [Fact]
    public async Task DirectInvoices_WithoutGRNOrChallan_MoveInventoryNormally()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);
        var salesService = new SalesService(context);

        var product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        var initialStock = product.CurrentStock; // 100

        // Direct purchase invoice (no GRN)
        var purchaseInvoice = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-DIRECT-01",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            GoodsReceiptNoteId = null,
            Status = "Posted",
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem { ProductId = 1, ProductName = product.ProductName, Quantity = 10m, Rate = 100m, Amount = 1000m }
            }
        };

        await purchaseService.SaveInvoiceAsync(purchaseInvoice);
        product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        Assert.Equal(initialStock + 10m, product.CurrentStock); // 110

        // Direct sales invoice (no Challan)
        var salesInvoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-DIRECT-01",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            ReferenceNumber = "PO-CUSTOMER-123", // Not a Challan
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, ProductName = product.ProductName, Quantity = 5m, Rate = 150m, Amount = 750m }
            }
        };

        await salesService.SaveInvoiceAsync(salesInvoice);
        product = await context.Products.FindAsync(1);
        Assert.NotNull(product);
        Assert.Equal(initialStock + 10m - 5m, product.CurrentStock); // 105
    }

    [Fact]
    public async Task DuplicateSubmissions_AreRejected()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);
        var purchaseService = new PurchaseService(context);
        var salesService = new SalesService(context);

        // 1. Duplicate Stock Transfer
        var trf1 = new StockTransfer
        {
            CompanyId = 1,
            TransferNumber = "TRF-DUP",
            TransferDate = DateTime.Today,
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            IsActive = true,
            Items = new List<StockTransferItem> { new StockTransferItem { ProductId = 1, Quantity = 5m } }
        };
        await inventoryService.SaveStockTransferAsync(trf1);

        var trf2 = new StockTransfer
        {
            CompanyId = 1,
            TransferNumber = "TRF-DUP", // Duplicate!
            TransferDate = DateTime.Today,
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            IsActive = true,
            Items = new List<StockTransferItem> { new StockTransferItem { ProductId = 1, Quantity = 5m } }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => inventoryService.SaveStockTransferAsync(trf2));

        // 2. Duplicate Stock Adjustment
        var adj1 = new StockAdjustment
        {
            CompanyId = 1,
            AdjustmentNumber = "ADJ-DUP",
            AdjustmentDate = DateTime.Today,
            AdjustmentType = "Addition",
            WarehouseId = 1,
            IsActive = true,
            Items = new List<StockAdjustmentItem> { new StockAdjustmentItem { ProductId = 1, Quantity = 5m, Rate = 100m } }
        };
        await inventoryService.SaveStockAdjustmentAsync(adj1);

        var adj2 = new StockAdjustment
        {
            CompanyId = 1,
            AdjustmentNumber = "ADJ-DUP", // Duplicate!
            AdjustmentDate = DateTime.Today,
            AdjustmentType = "Addition",
            WarehouseId = 1,
            IsActive = true,
            Items = new List<StockAdjustmentItem> { new StockAdjustmentItem { ProductId = 1, Quantity = 5m, Rate = 100m } }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => inventoryService.SaveStockAdjustmentAsync(adj2));

        // 3. Duplicate Physical Verification
        var ver1 = new PhysicalStockVerification
        {
            CompanyId = 1,
            VerificationNumber = "VER-DUP",
            VerificationDate = DateTime.Today,
            WarehouseId = 1,
            IsActive = true,
            Items = new List<PhysicalStockVerificationItem> { new PhysicalStockVerificationItem { ProductId = 1, PhysicalStock = 60m } }
        };
        await inventoryService.SavePhysicalStockVerificationAsync(ver1);

        var ver2 = new PhysicalStockVerification
        {
            CompanyId = 1,
            VerificationNumber = "VER-DUP", // Duplicate!
            VerificationDate = DateTime.Today,
            WarehouseId = 1,
            IsActive = true,
            Items = new List<PhysicalStockVerificationItem> { new PhysicalStockVerificationItem { ProductId = 1, PhysicalStock = 60m } }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => inventoryService.SavePhysicalStockVerificationAsync(ver2));

        // 4. Duplicate GRN
        var grn1 = new GoodsReceiptNote
        {
            CompanyId = 1,
            GRNNumber = "GRN-DUP",
            GRNDate = DateTime.Today,
            SupplierId = 1,
            IsActive = true,
            Items = new List<GoodsReceiptNoteItem> { new GoodsReceiptNoteItem { ProductId = 1, Quantity = 5m, Rate = 100m } }
        };
        await purchaseService.SaveGRNAsync(grn1);

        var grn2 = new GoodsReceiptNote
        {
            CompanyId = 1,
            GRNNumber = "GRN-DUP", // Duplicate!
            GRNDate = DateTime.Today,
            SupplierId = 1,
            IsActive = true,
            Items = new List<GoodsReceiptNoteItem> { new GoodsReceiptNoteItem { ProductId = 1, Quantity = 5m, Rate = 100m } }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseService.SaveGRNAsync(grn2));

        // 5. Duplicate Delivery Challan
        var dc1 = new DeliveryChallan
        {
            CompanyId = 1,
            ChallanNumber = "DC-DUP",
            ChallanDate = DateTime.Today,
            CustomerId = 1,
            IsActive = true,
            Items = new List<DeliveryChallanItem> { new DeliveryChallanItem { ProductId = 1, Quantity = 5m, Rate = 150m } }
        };
        await salesService.SaveDeliveryChallanAsync(dc1);

        var dc2 = new DeliveryChallan
        {
            CompanyId = 1,
            ChallanNumber = "DC-DUP", // Duplicate!
            ChallanDate = DateTime.Today,
            CustomerId = 1,
            IsActive = true,
            Items = new List<DeliveryChallanItem> { new DeliveryChallanItem { ProductId = 1, Quantity = 5m, Rate = 150m } }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveDeliveryChallanAsync(dc2));
    }

    [Fact]
    public async Task DEF_HIGH_04_WarehouseValuation_ReflectsStockTransfers()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);
        var reportService = new ERPReportService(context, companyContext);

        // Before transfer: WH1 = 60 units (₹6,000), WH2 = 40 units (₹4,000)
        var preValuation = await reportService.GetStockValuationByWarehouseAsync();
        var preWh1 = preValuation.FirstOrDefault(v => v.WarehouseName == "Main Store");
        var preWh2 = preValuation.FirstOrDefault(v => v.WarehouseName == "Branch Store");

        Assert.NotNull(preWh1);
        Assert.NotNull(preWh2);
        Assert.Equal(60m, preWh1.CurrentStock);
        Assert.Equal(6000m, preWh1.SuggestedReorderQty); // Valuation
        Assert.Equal(40m, preWh2.CurrentStock);
        Assert.Equal(4000m, preWh2.SuggestedReorderQty); // Valuation

        // Transfer 20 units from WH1 to WH2
        var transfer = new StockTransfer
        {
            CompanyId = 1,
            TransferNumber = "TRF-VAL-01",
            TransferDate = DateTime.Today,
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            Status = "Completed",
            IsActive = true,
            Items = new List<StockTransferItem>
            {
                new StockTransferItem { ProductId = 1, Quantity = 20m }
            }
        };
        await inventoryService.SaveStockTransferAsync(transfer);

        // After transfer: WH1 = 40 units (₹4,000), WH2 = 60 units (₹6,000)
        var postValuation = await reportService.GetStockValuationByWarehouseAsync();
        var postWh1 = postValuation.FirstOrDefault(v => v.WarehouseName == "Main Store");
        var postWh2 = postValuation.FirstOrDefault(v => v.WarehouseName == "Branch Store");

        Assert.NotNull(postWh1);
        Assert.NotNull(postWh2);
        // CRITICAL CHECK: Valuation must reflect the transferred stock!
        Assert.Equal(40m, postWh1.CurrentStock);
        Assert.Equal(4000m, postWh1.SuggestedReorderQty); // ₹4,000
        Assert.Equal(60m, postWh2.CurrentStock);
        Assert.Equal(6000m, postWh2.SuggestedReorderQty); // ₹6,000

        // Total company valuation remains ₹10,000
        Assert.Equal(10000m, postWh1.SuggestedReorderQty + postWh2.SuggestedReorderQty);
    }

    [Fact]
    public async Task CompanyWideStockReconciliation_MatchesAcrossMultipleMovements()
    {
        var (context, _) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);
        var purchaseService = new PurchaseService(context);
        var salesService = new SalesService(context);

        // Initial: WH1 = 60, WH2 = 40. Total = 100.

        // 1. Transfer 10 from WH1 to WH2 -> WH1 = 50, WH2 = 50. Total = 100.
        await inventoryService.SaveStockTransferAsync(new StockTransfer
        {
            CompanyId = 1,
            TransferNumber = "REC-TRF-01",
            TransferDate = DateTime.Today,
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            IsActive = true,
            Items = new List<StockTransferItem> { new StockTransferItem { ProductId = 1, Quantity = 10m } }
        });

        // 2. GRN receipt of 20 (defaults to product warehouse = WH1) -> WH1 = 70, WH2 = 50. Total = 120.
        await purchaseService.SaveGRNAsync(new GoodsReceiptNote
        {
            CompanyId = 1,
            GRNNumber = "REC-GRN-01",
            GRNDate = DateTime.Today,
            SupplierId = 1,
            IsActive = true,
            Items = new List<GoodsReceiptNoteItem> { new GoodsReceiptNoteItem { ProductId = 1, Quantity = 20m, Rate = 100m } }
        });

        // 3. Delivery Challan dispatch of 15 (defaults to product warehouse = WH1) -> WH1 = 55, WH2 = 50. Total = 105.
        await salesService.SaveDeliveryChallanAsync(new DeliveryChallan
        {
            CompanyId = 1,
            ChallanNumber = "REC-DC-01",
            ChallanDate = DateTime.Today,
            CustomerId = 1,
            IsActive = true,
            Items = new List<DeliveryChallanItem> { new DeliveryChallanItem { ProductId = 1, Quantity = 15m, Rate = 150m } }
        });

        // 4. Physical Stock Verification in WH2: Count is 48 (variance -2) -> WH2 = 48, WH1 = 55. Total = 103.
        await inventoryService.SavePhysicalStockVerificationAsync(new PhysicalStockVerification
        {
            CompanyId = 1,
            VerificationNumber = "REC-VER-01",
            VerificationDate = DateTime.Today,
            WarehouseId = 2,
            IsActive = true,
            Items = new List<PhysicalStockVerificationItem> { new PhysicalStockVerificationItem { ProductId = 1, PhysicalStock = 48m } }
        });

        // Reconcile
        var wh1Stock = await inventoryService.GetWarehouseStockAsync(1, 1);
        var wh2Stock = await inventoryService.GetWarehouseStockAsync(1, 2);
        var product = await context.Products.FindAsync(1);

        Assert.NotNull(product);
        Assert.Equal(55m, wh1Stock);
        Assert.Equal(48m, wh2Stock);
        Assert.Equal(103m, product.CurrentStock);
        Assert.Equal(wh1Stock + wh2Stock, product.CurrentStock);
    }

    [Fact]
    public async Task ConcurrentStockUpdates_ReconcileCorrectly()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var companyContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 1 };

        using (var initContext = new AppDbContext(options, companyContext))
        {
            initContext.Companies.Add(new Company { Id = 1, CompanyName = "Company Alpha", CompanyCode = "COMP_A", IsActive = true });
            initContext.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseName = "Main Store", WarehouseCode = "WH-MAIN", IsActive = true });
            initContext.Warehouses.Add(new Warehouse { Id = 2, CompanyId = 1, WarehouseName = "Branch Store", WarehouseCode = "WH-BRANCH", IsActive = true });
            initContext.Products.Add(new Product { Id = 1, CompanyId = 1, ProductName = "Valve", ProductCode = "V1", CurrentStock = 100m, OpeningStock = 100m, WarehouseId = 1, IsActive = true });
            initContext.StockTransactions.Add(new StockTransaction { Id = 1, CompanyId = 1, ProductId = 1, WarehouseId = 1, TransactionType = "Opening", ReferenceNumber = "OP-1", Quantity = 100m, IsActive = true });
            await initContext.SaveChangesAsync();
        }

        // Execute 5 adjustments across separate context instances
        for (int i = 1; i <= 5; i++)
        {
            using var taskContext = new AppDbContext(options, companyContext);
            var invService = new InventoryService(taskContext);
            await invService.SaveStockAdjustmentAsync(new StockAdjustment
            {
                CompanyId = 1,
                AdjustmentNumber = $"ADJ-CONC-{i}",
                AdjustmentDate = DateTime.Today,
                AdjustmentType = "Addition",
                WarehouseId = 1,
                IsActive = true,
                Items = new List<StockAdjustmentItem> { new StockAdjustmentItem { ProductId = 1, Quantity = 10m, Rate = 50m } }
            });
        }

        using (var verifyContext = new AppDbContext(options, companyContext))
        {
            var invService = new InventoryService(verifyContext);
            var wh1Stock = await invService.GetWarehouseStockAsync(1, 1);
            var product = await verifyContext.Products.FindAsync(1);

            Assert.NotNull(product);
            // 100 initial + (5 * 10) = 150
            Assert.Equal(150m, wh1Stock);
            Assert.Equal(150m, product.CurrentStock);
        }
    }
}
