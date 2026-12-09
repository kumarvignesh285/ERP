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

public class SalesAndPurchaseWorkflowTests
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

        // Seed Company Alpha & Beta
        context.Companies.Add(new Company { Id = 1, CompanyName = "Company Alpha", CompanyCode = "COMP_A", SalesBillNextNumber = 1, PurchaseBillNextNumber = 1, SalesBillPrefix = "SINV-", PurchaseBillPrefix = "PINV-", IsActive = true });
        context.Companies.Add(new Company { Id = 2, CompanyName = "Company Beta", CompanyCode = "COMP_B", SalesBillNextNumber = 1, PurchaseBillNextNumber = 1, SalesBillPrefix = "SINV-", PurchaseBillPrefix = "PINV-", IsActive = true });

        // Seed Warehouse
        context.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseName = "Main Store Alpha", WarehouseCode = "WH-MAIN-A", IsActive = true });
        context.Warehouses.Add(new Warehouse { Id = 2, CompanyId = 2, WarehouseName = "Main Store Beta", WarehouseCode = "WH-MAIN-B", IsActive = true });

        // Seed Customer & Supplier
        context.Customers.Add(new Customer { Id = 1, CompanyId = 1, CustomerName = "Apex Industrial", CustomerCode = "CUST-APEX", IsActive = true });
        context.Customers.Add(new Customer { Id = 2, CompanyId = 2, CustomerName = "Beta Buyer", CustomerCode = "CUST-BETA", IsActive = true });
        context.Suppliers.Add(new Supplier { Id = 1, CompanyId = 1, SupplierName = "Prime Metallurgy", SupplierCode = "SUPP-PRIME", IsActive = true });
        context.Suppliers.Add(new Supplier { Id = 2, CompanyId = 2, SupplierName = "Beta Supplier", SupplierCode = "SUPP-BETA", IsActive = true });

        // Seed Account Groups
        context.AccountGroups.Add(new AccountGroup { Id = 1, CompanyId = 1, GroupName = "Sales Accounts", GroupType = "Income", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 2, CompanyId = 1, GroupName = "Sundry Debtors", GroupType = "Asset", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 3, CompanyId = 1, GroupName = "Purchase Accounts", GroupType = "Expense", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 4, CompanyId = 1, GroupName = "Sundry Creditors", GroupType = "Liability", IsActive = true });

        // Seed Products for Company 1 with 100 units initial stock
        var product1 = new Product
        {
            Id = 1,
            CompanyId = 1,
            ProductName = "Steel Turbine Valve",
            ProductCode = "TURB-VLV-01",
            PurchasePrice = 100m,
            SalesPrice = 150m,
            CurrentStock = 100m,
            OpeningStock = 100m,
            WarehouseId = 1,
            GSTPercentage = 18m,
            IsActive = true
        };
        context.Products.Add(product1);

        // Seed Products for Company 2
        var product2 = new Product
        {
            Id = 2,
            CompanyId = 2,
            ProductName = "Beta Valve",
            ProductCode = "BETA-VLV-01",
            PurchasePrice = 80m,
            SalesPrice = 120m,
            CurrentStock = 50m,
            OpeningStock = 50m,
            WarehouseId = 2,
            GSTPercentage = 18m,
            IsActive = true
        };
        context.Products.Add(product2);

        context.SaveChanges();

        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        return (context, companyContext);
    }

    // ==========================================
    // 1. SALES WORKFLOW TESTS
    // Quotation -> Sales Order -> Delivery Challan -> Sales Invoice
    // ==========================================

    [Fact]
    public async Task QuotationToSalesOrder_CopiesLineItems_SetsQuotationId_MarksQuotationConverted()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Create Quotation
        var quotation = new SalesQuotation
        {
            CompanyId = 1,
            QuotationNumber = "SQ-2026-001",
            QuotationDate = DateTime.Today,
            CustomerId = 1,
            Status = "Sent",
            WithGST = true,
            SubTotal = 1500m,
            TaxAmount = 270m,
            GrandTotal = 1770m,
            IsActive = true,
            Items = new List<SalesQuotationItem>
            {
                new SalesQuotationItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 150m,
                    TaxPercentage = 18m,
                    TaxAmount = 270m,
                    Amount = 1770m
                }
            }
        };
        await salesService.SaveQuotationAsync(quotation);

        // 2. Convert Quotation to Order
        var order = await salesService.ConvertQuotationToOrderAsync(quotation.Id);

        // Assertions
        Assert.NotNull(order);
        Assert.Equal(quotation.Id, order.QuotationId);
        Assert.Equal(quotation.CustomerId, order.CustomerId);
        Assert.Equal("Pending", order.Status);
        Assert.Equal(1770m, order.GrandTotal);
        Assert.Single(order.Items);
        Assert.Equal(10m, order.Items.First().Quantity);
        Assert.Equal(0m, order.Items.First().DeliveredQuantity);

        // Verify Quotation status is updated to Converted
        var updatedQuotation = await salesService.GetQuotationByIdAsync(quotation.Id);
        Assert.NotNull(updatedQuotation);
        Assert.Equal("Converted", updatedQuotation.Status);
    }

    [Fact]
    public async Task QuotationToSalesOrder_AlreadyConvertedOrCancelled_ThrowsInvalidOperation()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var quotation = new SalesQuotation
        {
            CompanyId = 1,
            QuotationNumber = "SQ-2026-002",
            QuotationDate = DateTime.Today,
            CustomerId = 1,
            Status = "Cancelled",
            IsActive = true,
            Items = new List<SalesQuotationItem>
            {
                new SalesQuotationItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 5m, Rate = 150m, Amount = 750m }
            }
        };
        await salesService.SaveQuotationAsync(quotation);

        // Attempt converting cancelled quotation
        await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.ConvertQuotationToOrderAsync(quotation.Id));

        // Now test converting an already converted quotation
        quotation.Status = "Converted";
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.ConvertQuotationToOrderAsync(quotation.Id));
    }

    [Fact]
    public async Task OrderToChallan_FullDelivery_DeductsPhysicalStock_UpdatesDeliveredQuantity_MarksOrderDelivered()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Create Sales Order for 10 units
        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-001",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Pending",
            SubTotal = 1500m,
            TaxAmount = 0m,
            GrandTotal = 1500m,
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    DeliveredQuantity = 0m,
                    Rate = 150m,
                    Amount = 1500m
                }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // Initial product stock is 100
        var prodBefore = await context.Products.FindAsync(1);
        Assert.Equal(100m, prodBefore!.CurrentStock);

        // 2. Convert Order to Delivery Challan (full 10 units)
        var challan = await salesService.ConvertOrderToChallanAsync(order.Id);

        // Assertions on Challan
        Assert.NotNull(challan);
        Assert.Equal(order.Id, challan.SalesOrderId);
        Assert.Single(challan.Items);
        Assert.Equal(10m, challan.Items.First().Quantity);

        // Verify physical stock deducted to 90
        var prodAfter = await context.Products.FindAsync(1);
        Assert.Equal(90m, prodAfter!.CurrentStock);

        // Verify DeliveredQuantity updated on SalesOrderItem
        var updatedOrder = await salesService.GetSalesOrderByIdAsync(order.Id);
        Assert.NotNull(updatedOrder);
        Assert.Equal(10m, updatedOrder.Items.First().DeliveredQuantity);
        Assert.Equal("Delivered", updatedOrder.Status);

        // Verify StockTransaction was recorded
        var stockTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Challan" && t.ReferenceNumber == challan.ChallanNumber);
        Assert.NotNull(stockTx);
        Assert.Equal(-10m, stockTx.Quantity);
    }

    [Fact]
    public async Task OrderToChallan_PartialDelivery_DeductsPartialStock_UpdatesDeliveredQuantity_AllowsSubsequentDelivery()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Order for 10 units
        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-PARTIAL",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Pending",
            SubTotal = 1500m,
            GrandTotal = 1500m,
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    DeliveredQuantity = 0m,
                    Rate = 150m,
                    Amount = 1500m
                }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // 2. First Challan: partial delivery of 4 units
        var challan1 = new DeliveryChallan
        {
            CompanyId = 1,
            ChallanNumber = "DC-PART-1",
            ChallanDate = DateTime.Today,
            CustomerId = 1,
            SalesOrderId = order.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<DeliveryChallanItem>
            {
                new DeliveryChallanItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 4m,
                    Rate = 150m,
                    Amount = 600m
                }
            }
        };
        await salesService.SaveDeliveryChallanAsync(challan1);

        // Verify stock deducted by 4 (100 -> 96)
        var prodAfterChallan1 = await context.Products.FindAsync(1);
        Assert.Equal(96m, prodAfterChallan1!.CurrentStock);

        // Verify Order status is "Partially Delivered" and DeliveredQuantity is 4
        var orderAfterChallan1 = await salesService.GetSalesOrderByIdAsync(order.Id);
        Assert.Equal(4m, orderAfterChallan1!.Items.First().DeliveredQuantity);
        Assert.Equal("Partially Delivered", orderAfterChallan1.Status);

        // 3. Second Challan: convert remaining pending units (6 units)
        var pendingItems = await salesService.GetOrderPendingItemsForDeliveryAsync(order.Id);
        Assert.Single(pendingItems);
        Assert.Equal(6m, pendingItems.First().PendingQuantity);

        var challan2 = await salesService.ConvertOrderToChallanAsync(order.Id);
        Assert.Equal(6m, challan2.Items.First().Quantity);

        // Verify stock deducted by remaining 6 (96 -> 90)
        var prodAfterChallan2 = await context.Products.FindAsync(1);
        Assert.Equal(90m, prodAfterChallan2!.CurrentStock);

        // Verify order is now fully delivered
        var orderAfterChallan2 = await salesService.GetSalesOrderByIdAsync(order.Id);
        Assert.Equal(10m, orderAfterChallan2!.Items.First().DeliveredQuantity);
        Assert.Equal("Delivered", orderAfterChallan2.Status);
    }

    [Fact]
    public async Task OrderToChallan_NoRemainingPendingQuantity_ThrowsInvalidOperation()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-FULL",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Delivered",
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 5m,
                    DeliveredQuantity = 5m,
                    Rate = 150m,
                    Amount = 750m
                }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // Attempting to convert fully delivered order should throw
        await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.ConvertOrderToChallanAsync(order.Id));
    }

    [Fact]
    public async Task ChallanThenInvoice_DoesNotDuplicateStockDeduction()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Create Order for 10 units
        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-CHALLAN-INV",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Pending",
            SubTotal = 1500m,
            GrandTotal = 1500m,
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 150m,
                    Amount = 1500m
                }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // 2. Dispatch via Challan (stock moves: 100 -> 90)
        var challan = await salesService.ConvertOrderToChallanAsync(order.Id);
        var prodAfterChallan = await context.Products.FindAsync(1);
        Assert.Equal(90m, prodAfterChallan!.CurrentStock);

        // 3. Now create Sales Invoice referencing this Sales Order (covered by Challan)
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-CHALLAN-COVERED",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            SalesOrderId = order.Id,
            ReferenceNumber = challan.ChallanNumber,
            Status = "Posted",
            SubTotal = 1500m,
            GrandTotal = 1500m,
            BalanceAmount = 1500m,
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 150m,
                    Amount = 1500m
                }
            }
        };

        await salesService.SaveInvoiceAsync(invoice);

        // CRITICAL CHECK: Physical stock must REMAIN 90, NOT be double-deducted to 80!
        var prodAfterInvoice = await context.Products.FindAsync(1);
        Assert.Equal(90m, prodAfterInvoice!.CurrentStock);

        // Verify only 1 Outward stock transaction exists for this product (from the challan, not from invoice)
        var stockTxs = await context.StockTransactions
            .Where(t => t.ProductId == 1 && t.Quantity < 0)
            .ToListAsync();
        Assert.Single(stockTxs);
        Assert.Equal("Challan", stockTxs.First().TransactionType);

        // But verify accounting vouchers were generated for the invoice
        var voucher = await context.Vouchers.FirstOrDefaultAsync(v => v.ReferenceNumber == invoice.InvoiceNumber);
        Assert.NotNull(voucher);
        Assert.Equal(1500m, voucher.TotalAmount);
    }

    [Fact]
    public async Task OrderToInvoice_DirectConversion_DeductsStockOnce_WhenNoChallanExists()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Create Sales Order
        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-DIRECT-INV",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Pending",
            SubTotal = 1500m,
            GrandTotal = 1500m,
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 150m,
                    Amount = 1500m
                }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // Stock before is 100
        var prodBefore = await context.Products.FindAsync(1);
        Assert.Equal(100m, prodBefore!.CurrentStock);

        // 2. Convert Order directly to Invoice without Challan
        var invoice = await salesService.ConvertOrderToInvoiceAsync(order.Id);

        // Assertions
        Assert.NotNull(invoice);
        Assert.Equal(order.Id, invoice.SalesOrderId);

        // Verify stock deducted once to 90
        var prodAfter = await context.Products.FindAsync(1);
        Assert.Equal(90m, prodAfter!.CurrentStock);

        // Verify Order status is updated to Invoiced
        var updatedOrder = await salesService.GetSalesOrderByIdAsync(order.Id);
        Assert.Equal("Invoiced", updatedOrder!.Status);
    }

    [Fact]
    public async Task OrderToInvoice_DuplicateConversion_ThrowsInvalidOperationException_FixesDEF_HIGH_05()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-DEF-HIGH-05",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Pending",
            SubTotal = 1500m,
            GrandTotal = 1500m,
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 150m, Amount = 150m }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // First conversion succeeds
        var invoice1 = await salesService.ConvertOrderToInvoiceAsync(order.Id);
        Assert.NotNull(invoice1);

        // Second conversion on the same order MUST fail with InvalidOperationException
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.ConvertOrderToInvoiceAsync(order.Id));
        Assert.True(ex.Message.Contains("already been invoiced", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DeleteDeliveryChallan_RestoresPhysicalStock_AndResetsDeliveredQuantity()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var order = new SalesOrder
        {
            CompanyId = 1,
            OrderNumber = "SO-2026-DEL-CHALLAN",
            OrderDate = DateTime.Today,
            CustomerId = 1,
            Status = "Pending",
            SubTotal = 1500m,
            GrandTotal = 1500m,
            IsActive = true,
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 150m, Amount = 1500m }
            }
        };
        await salesService.SaveSalesOrderAsync(order);

        // Convert to Challan (stock 100 -> 90)
        var challan = await salesService.ConvertOrderToChallanAsync(order.Id);
        var prodAfterChallan = await context.Products.FindAsync(1);
        Assert.Equal(90m, prodAfterChallan!.CurrentStock);

        // Delete Challan
        var (success, msg) = await salesService.DeleteDeliveryChallanAsync(challan.Id);
        Assert.True(success);

        // Stock restored back to 100
        var prodAfterDelete = await context.Products.FindAsync(1);
        Assert.Equal(100m, prodAfterDelete!.CurrentStock);

        // DeliveredQuantity reset back to 0, status reset to Pending
        var updatedOrder = await salesService.GetSalesOrderByIdAsync(order.Id);
        Assert.Equal(0m, updatedOrder!.Items.First().DeliveredQuantity);
        Assert.Equal("Pending", updatedOrder.Status);
    }

    // ==========================================
    // 2. PURCHASE WORKFLOW TESTS
    // Purchase Order -> GRN -> Purchase Invoice
    // ==========================================

    [Fact]
    public async Task OrderToGRN_FullReceipt_AddsPhysicalStock_UpdatesReceivedQuantity_MarksOrderReceived()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // 1. Create Purchase Order for 20 units
        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-001",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Pending",
            SubTotal = 2000m,
            GrandTotal = 2000m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 20m,
                    ReceivedQuantity = 0m,
                    Rate = 100m,
                    Amount = 2000m
                }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // Stock before is 100
        var prodBefore = await context.Products.FindAsync(1);
        Assert.Equal(100m, prodBefore!.CurrentStock);

        // 2. Convert Order to GRN (full 20 units)
        var grn = await purchaseService.ConvertOrderToGRNAsync(order.Id);

        // Assertions
        Assert.NotNull(grn);
        Assert.Equal(order.Id, grn.PurchaseOrderId);
        Assert.Single(grn.Items);
        Assert.Equal(20m, grn.Items.First().Quantity);

        // Stock increases from 100 to 120
        var prodAfter = await context.Products.FindAsync(1);
        Assert.Equal(120m, prodAfter!.CurrentStock);

        // ReceivedQuantity updated on PO item, order status marked "Received"
        var updatedOrder = await purchaseService.GetPurchaseOrderByIdAsync(order.Id);
        Assert.Equal(20m, updatedOrder!.Items.First().ReceivedQuantity);
        Assert.Equal("Received", updatedOrder.Status);

        // Verify StockTransaction was recorded
        var stockTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "GRN" && t.ReferenceNumber == grn.GRNNumber);
        Assert.NotNull(stockTx);
        Assert.Equal(20m, stockTx.Quantity);
    }

    [Fact]
    public async Task OrderToGRN_PartialReceipt_AddsPartialStock_UpdatesReceivedQuantity_AllowsSubsequentGRN()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // 1. PO for 20 units
        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-PARTIAL",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Pending",
            SubTotal = 2000m,
            GrandTotal = 2000m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 20m,
                    ReceivedQuantity = 0m,
                    Rate = 100m,
                    Amount = 2000m
                }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // 2. First GRN: receive partial 8 units
        var grn1 = new GoodsReceiptNote
        {
            CompanyId = 1,
            GRNNumber = "GRN-PART-1",
            GRNDate = DateTime.Today,
            SupplierId = 1,
            PurchaseOrderId = order.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<GoodsReceiptNoteItem>
            {
                new GoodsReceiptNoteItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 8m,
                    Rate = 100m,
                    Amount = 800m
                }
            }
        };
        await purchaseService.SaveGRNAsync(grn1);

        // Stock increased from 100 to 108
        var prodAfterGRN1 = await context.Products.FindAsync(1);
        Assert.Equal(108m, prodAfterGRN1!.CurrentStock);

        // PO status is "Partially Received" and ReceivedQuantity is 8
        var orderAfterGRN1 = await purchaseService.GetPurchaseOrderByIdAsync(order.Id);
        Assert.Equal(8m, orderAfterGRN1!.Items.First().ReceivedQuantity);
        Assert.Equal("Partially Received", orderAfterGRN1.Status);

        // 3. Second GRN: convert remaining pending units (12 units)
        var pendingItems = await purchaseService.GetOrderPendingItemsForReceiptAsync(order.Id);
        Assert.Single(pendingItems);
        Assert.Equal(12m, pendingItems.First().PendingQuantity);

        var grn2 = await purchaseService.ConvertOrderToGRNAsync(order.Id);
        Assert.Equal(12m, grn2.Items.First().Quantity);

        // Stock increased by remaining 12 (108 -> 120)
        var prodAfterGRN2 = await context.Products.FindAsync(1);
        Assert.Equal(120m, prodAfterGRN2!.CurrentStock);

        // PO is now fully received
        var orderAfterGRN2 = await purchaseService.GetPurchaseOrderByIdAsync(order.Id);
        Assert.Equal(20m, orderAfterGRN2!.Items.First().ReceivedQuantity);
        Assert.Equal("Received", orderAfterGRN2.Status);
    }

    [Fact]
    public async Task OrderToGRN_NoRemainingPendingQuantity_ThrowsInvalidOperation()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-FULL",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Received",
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    ReceivedQuantity = 10m,
                    Rate = 100m,
                    Amount = 1000m
                }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // Attempting to convert fully received order should throw
        await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseService.ConvertOrderToGRNAsync(order.Id));
    }

    [Fact]
    public async Task GRNThenInvoice_DoesNotDuplicateStockAddition()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // 1. Create Purchase Order for 20 units
        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-GRN-INV",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Pending",
            SubTotal = 2000m,
            GrandTotal = 2000m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 20m,
                    Rate = 100m,
                    Amount = 2000m
                }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // 2. Receive goods via GRN (stock increases from 100 to 120)
        var grn = await purchaseService.ConvertOrderToGRNAsync(order.Id);
        var prodAfterGRN = await context.Products.FindAsync(1);
        Assert.Equal(120m, prodAfterGRN!.CurrentStock);

        // 3. Convert GRN to Purchase Invoice (or create Purchase Invoice referencing GRN)
        var invoice = await purchaseService.ConvertGRNToInvoiceAsync(grn.Id);

        // CRITICAL CHECK: Physical stock must REMAIN 120, NOT be double-added to 140!
        var prodAfterInvoice = await context.Products.FindAsync(1);
        Assert.Equal(120m, prodAfterInvoice!.CurrentStock);

        // Verify only 1 Inward stock transaction exists for this product
        var stockTxs = await context.StockTransactions
            .Where(t => t.ProductId == 1 && t.Quantity > 0 && t.TransactionType == "GRN")
            .ToListAsync();
        Assert.Single(stockTxs);
        Assert.Equal(20m, stockTxs.First().Quantity);

        // Verify accounting voucher was generated for the invoice
        var voucher = await context.Vouchers.FirstOrDefaultAsync(v => v.ReferenceNumber == invoice.InvoiceNumber);
        Assert.NotNull(voucher);
        Assert.Equal(2000m, voucher.TotalAmount);
    }

    [Fact]
    public async Task OrderToInvoice_DirectConversion_AddsStockOnce_WhenNoGRNExists()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // 1. Create PO
        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-DIRECT-INV",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Pending",
            SubTotal = 2000m,
            GrandTotal = 2000m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 20m,
                    Rate = 100m,
                    Amount = 2000m
                }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // Initial stock 100
        var prodBefore = await context.Products.FindAsync(1);
        Assert.Equal(100m, prodBefore!.CurrentStock);

        // 2. Direct conversion without GRN
        var invoice = await purchaseService.ConvertOrderToInvoiceAsync(order.Id);

        // Assertions
        Assert.NotNull(invoice);
        Assert.Equal(order.Id, invoice.PurchaseOrderId);

        // Stock increased once to 120
        var prodAfter = await context.Products.FindAsync(1);
        Assert.Equal(120m, prodAfter!.CurrentStock);

        // PO status is updated to Invoiced
        var updatedOrder = await purchaseService.GetPurchaseOrderByIdAsync(order.Id);
        Assert.Equal("Invoiced", updatedOrder!.Status);
    }

    [Fact]
    public async Task OrderToInvoice_DuplicatePurchaseConversion_ThrowsInvalidOperationException()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-DUP-INV",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Pending",
            SubTotal = 1000m,
            GrandTotal = 1000m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 100m, Amount = 1000m }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // First conversion succeeds
        var invoice1 = await purchaseService.ConvertOrderToInvoiceAsync(order.Id);
        Assert.NotNull(invoice1);

        // Second conversion on same PO MUST fail
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseService.ConvertOrderToInvoiceAsync(order.Id));
        Assert.True(ex.Message.Contains("already been invoiced", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DeleteGRN_ReducesPhysicalStock_AndResetsReceivedQuantity()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var order = new PurchaseOrder
        {
            CompanyId = 1,
            OrderNumber = "PO-2026-DEL-GRN",
            OrderDate = DateTime.Today,
            SupplierId = 1,
            Status = "Pending",
            SubTotal = 2000m,
            GrandTotal = 2000m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 20m, Rate = 100m, Amount = 2000m }
            }
        };
        await purchaseService.SavePurchaseOrderAsync(order);

        // Convert to GRN (stock 100 -> 120)
        var grn = await purchaseService.ConvertOrderToGRNAsync(order.Id);
        var prodAfterGRN = await context.Products.FindAsync(1);
        Assert.Equal(120m, prodAfterGRN!.CurrentStock);

        // Delete GRN
        var (success, msg) = await purchaseService.DeleteGRNAsync(grn.Id);
        Assert.True(success);

        // Stock reduced back to 100
        var prodAfterDelete = await context.Products.FindAsync(1);
        Assert.Equal(100m, prodAfterDelete!.CurrentStock);

        // ReceivedQuantity reset back to 0, status reset to Pending
        var updatedOrder = await purchaseService.GetPurchaseOrderByIdAsync(order.Id);
        Assert.Equal(0m, updatedOrder!.Items.First().ReceivedQuantity);
        Assert.Equal("Pending", updatedOrder.Status);
    }

    // ==========================================
    // 3. MULTI-TENANT ISOLATION TESTS
    // Cross-company document conversion protection
    // ==========================================

    [Fact]
    public async Task MultiTenant_SalesQuotationAndOrder_CannotBeConvertedByOtherCompany()
    {
        var (context, companyContext) = CreateSeededDatabase();

        // 1. In Company 2, create a Quotation
        companyContext.CurrentCompanyId = 2;
        var salesServiceComp2 = new SalesService(context);
        var quotationComp2 = new SalesQuotation
        {
            CompanyId = 2,
            QuotationNumber = "SQ-COMP2-001",
            QuotationDate = DateTime.Today,
            CustomerId = 2,
            Status = "Sent",
            SubTotal = 1200m,
            GrandTotal = 1200m,
            IsActive = true,
            Items = new List<SalesQuotationItem>
            {
                new SalesQuotationItem { ProductId = 2, ProductName = "Beta Valve", Quantity = 10m, Rate = 120m, Amount = 1200m }
            }
        };
        await salesServiceComp2.SaveQuotationAsync(quotationComp2);

        // 2. Switch context to Company 1
        companyContext.CurrentCompanyId = 1;
        var salesServiceComp1 = new SalesService(context);

        // Company 1 trying to convert Company 2's quotation MUST fail (not found due to global tenant filter)
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => salesServiceComp1.ConvertQuotationToOrderAsync(quotationComp2.Id));
        Assert.Contains("not found", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MultiTenant_PurchaseOrder_CannotBeConvertedByOtherCompany()
    {
        var (context, companyContext) = CreateSeededDatabase();

        // 1. In Company 2, create a Purchase Order
        companyContext.CurrentCompanyId = 2;
        var purchaseServiceComp2 = new PurchaseService(context);
        var poComp2 = new PurchaseOrder
        {
            CompanyId = 2,
            OrderNumber = "PO-COMP2-001",
            OrderDate = DateTime.Today,
            SupplierId = 2,
            Status = "Pending",
            SubTotal = 800m,
            GrandTotal = 800m,
            IsActive = true,
            Items = new List<PurchaseOrderItem>
            {
                new PurchaseOrderItem { ProductId = 2, ProductName = "Beta Valve", Quantity = 10m, Rate = 80m, Amount = 800m }
            }
        };
        await purchaseServiceComp2.SavePurchaseOrderAsync(poComp2);

        // 2. Switch context to Company 1
        companyContext.CurrentCompanyId = 1;
        var purchaseServiceComp1 = new PurchaseService(context);

        // Company 1 trying to convert Company 2's PO to GRN MUST fail
        var exGRN = await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseServiceComp1.ConvertOrderToGRNAsync(poComp2.Id));
        Assert.Contains("not found", exGRN.Message, StringComparison.OrdinalIgnoreCase);

        // Company 1 trying to convert Company 2's PO to Invoice MUST fail
        var exInv = await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseServiceComp1.ConvertOrderToInvoiceAsync(poComp2.Id));
        Assert.Contains("not found", exInv.Message, StringComparison.OrdinalIgnoreCase);
    }
}
