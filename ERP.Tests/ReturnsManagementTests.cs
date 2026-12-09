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

public class ReturnsManagementTests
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

        // Seed Warehouse
        context.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseName = "Main Store", WarehouseCode = "WH-MAIN", IsActive = true });

        // Seed Customer & Supplier
        context.Customers.Add(new Customer { Id = 1, CompanyId = 1, CustomerName = "Apex Industrial", CustomerCode = "CUST-APEX", IsActive = true });
        context.Suppliers.Add(new Supplier { Id = 1, CompanyId = 1, SupplierName = "Prime Metallurgy", SupplierCode = "SUPP-PRIME", IsActive = true });

        // Seed Account Groups
        context.AccountGroups.Add(new AccountGroup { Id = 1, CompanyId = 1, GroupName = "Sales Accounts", GroupType = "Income", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 2, CompanyId = 1, GroupName = "Sundry Debtors", GroupType = "Asset", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 3, CompanyId = 1, GroupName = "Purchase Accounts", GroupType = "Expense", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 4, CompanyId = 1, GroupName = "Sundry Creditors", GroupType = "Liability", IsActive = true });

        // Seed Product with 100 units initial stock
        var product = new Product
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
        context.Products.Add(product);

        context.SaveChanges();

        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        return (context, companyContext);
    }

    [Fact]
    public async Task SalesReturn_FullReturn_RestoresStock_GeneratesCreditNote_ReducesInvoiceBalance()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Create a Sales Invoice for 10 units at ₹150
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-2026-001",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            SubTotal = 1500m,
            TaxAmount = 0m,
            GrandTotal = 1500m,
            PaidAmount = 0m,
            BalanceAmount = 1500m,
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 150m,
                    Amount = 1500m,
                    TaxPercentage = 0m
                }
            }
        };
        await salesService.SaveInvoiceAsync(invoice);

        // Verify stock deducted to 90
        var prodAfterSale = await context.Products.FindAsync(1);
        Assert.NotNull(prodAfterSale);
        Assert.Equal(90m, prodAfterSale.CurrentStock);

        // 2. Perform Full Sales Return (10 units)
        var salesReturn = new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-001",
            ReturnDate = DateTime.Today,
            CustomerId = 1,
            SalesInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            WithGST = false,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 150m
                }
            }
        };

        var savedReturn = await salesService.SaveReturnAsync(salesReturn);

        // Assertions
        Assert.NotNull(savedReturn);
        Assert.True(savedReturn.Id > 0);
        Assert.Equal(1500m, savedReturn.GrandTotal);

        // 1. Stock restored from 90 back to 100
        var prodAfterReturn = await context.Products.FindAsync(1);
        Assert.NotNull(prodAfterReturn);
        Assert.Equal(100m, prodAfterReturn.CurrentStock);

        // 2. Stock transaction recorded
        var stockTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Sales Return" && t.ReferenceNumber == "SRET-001");
        Assert.NotNull(stockTx);
        Assert.Equal(10m, stockTx.Quantity);
        Assert.Equal(1, stockTx.WarehouseId);

        // 3. Accounting Voucher (Credit Note) created
        var voucher = await context.Vouchers
            .Include(v => v.Items)
            .FirstOrDefaultAsync(v => v.ReferenceNumber == "SRET-001");
        Assert.NotNull(voucher);
        Assert.Equal("CreditNote", voucher.VoucherType);
        Assert.Equal(1500m, voucher.TotalAmount);
        Assert.Equal(2, voucher.Items.Count);

        var debitItem = voucher.Items.FirstOrDefault(i => i.DebitAmount == 1500m);
        var creditItem = voucher.Items.FirstOrDefault(i => i.CreditAmount == 1500m);
        Assert.NotNull(debitItem);
        Assert.NotNull(creditItem);

        // 4. Invoice balance updated to 0
        var updatedInvoice = await context.SalesInvoices.FindAsync(invoice.Id);
        Assert.NotNull(updatedInvoice);
        Assert.Equal(0m, updatedInvoice.BalanceAmount);
    }

    [Fact]
    public async Task SalesReturn_PartialReturn_RestoresPartialStock_AndCalculatesRemaining()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // Invoice for 10 units at ₹150 (Total ₹1500)
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-PARTIAL-01",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            SubTotal = 1500m,
            GrandTotal = 1500m,
            BalanceAmount = 1500m,
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 150m, Amount = 1500m }
            }
        };
        await salesService.SaveInvoiceAsync(invoice);

        // Return 4 units
        var returnObj = new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-PARTIAL-01",
            ReturnDate = DateTime.Today,
            CustomerId = 1,
            SalesInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 4m, Rate = 150m }
            }
        };
        await salesService.SaveReturnAsync(returnObj);

        // Stock increases from 90 by 4 = 94
        var prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(94m, prod.CurrentStock);

        // Invoice balance reduced by ₹600 (1500 - 600 = 900)
        var updatedInvoice = await context.SalesInvoices.FindAsync(invoice.Id);
        Assert.NotNull(updatedInvoice);
        Assert.Equal(900m, updatedInvoice.BalanceAmount);

        // Check remaining returnable quantity
        var returnableItems = await salesService.GetReturnableInvoiceItemsAsync(invoice.Id);
        Assert.Single(returnableItems);
        var itemDto = returnableItems[0];
        Assert.Equal(10m, itemDto.InvoicedQuantity);
        Assert.Equal(4m, itemDto.PreviouslyReturnedQuantity);
        Assert.Equal(6m, itemDto.AvailableReturnQuantity);
    }

    [Fact]
    public async Task SalesReturn_MultiplePartialReturns_AllowedUpToInvoicedQuantity()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-MULTI-01",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            SubTotal = 1500m,
            GrandTotal = 1500m,
            BalanceAmount = 1500m,
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 150m, Amount = 1500m }
            }
        };
        await salesService.SaveInvoiceAsync(invoice);

        // First partial return: 4 units
        await salesService.SaveReturnAsync(new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-MULTI-01",
            CustomerId = 1,
            SalesInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 4m, Rate = 150m }
            }
        });

        // Second partial return: 6 units (total 10)
        await salesService.SaveReturnAsync(new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-MULTI-02",
            CustomerId = 1,
            SalesInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 6m, Rate = 150m }
            }
        });

        // Stock restored back to 100
        var prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(100m, prod.CurrentStock);

        // Invoice balance = 0
        var updatedInvoice = await context.SalesInvoices.FindAsync(invoice.Id);
        Assert.NotNull(updatedInvoice);
        Assert.Equal(0m, updatedInvoice.BalanceAmount);

        // Available return quantity = 0
        var returnable = await salesService.GetReturnableInvoiceItemsAsync(invoice.Id);
        Assert.Single(returnable);
        Assert.Equal(0m, returnable[0].AvailableReturnQuantity);
    }

    [Fact]
    public async Task SalesReturn_QuantityExceedingInvoicedQuantity_ThrowsInvalidOperationException()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-OVER-01",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            SubTotal = 1500m,
            GrandTotal = 1500m,
            BalanceAmount = 1500m,
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 150m, Amount = 1500m }
            }
        };
        await salesService.SaveInvoiceAsync(invoice);

        // Try to return 11 units when only 10 were invoiced
        var excessReturn = new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-EXCESS-01",
            CustomerId = 1,
            SalesInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 11m, Rate = 150m }
            }
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveReturnAsync(excessReturn));
        Assert.Contains("exceeds maximum returnable quantity", ex.Message);
    }

    [Fact]
    public async Task PurchaseReturn_FullReturn_DeductsStock_GeneratesDebitNote_ReducesInvoiceBalance()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // 1. Create Purchase Invoice for 20 units at ₹100
        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-2026-001",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            SubTotal = 2000m,
            TaxAmount = 0m,
            GrandTotal = 2000m,
            PaidAmount = 0m,
            BalanceAmount = 2000m,
            Status = "Posted",
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 20m,
                    Rate = 100m,
                    Amount = 2000m
                }
            }
        };
        await purchaseService.SaveInvoiceAsync(invoice);

        // Stock increased from 100 to 120
        var prodAfterPurchase = await context.Products.FindAsync(1);
        Assert.NotNull(prodAfterPurchase);
        Assert.Equal(120m, prodAfterPurchase.CurrentStock);

        // 2. Perform Full Purchase Return (20 units)
        var purchaseReturn = new PurchaseReturn
        {
            CompanyId = 1,
            ReturnNumber = "PRET-001",
            ReturnDate = DateTime.Today,
            SupplierId = 1,
            PurchaseInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            WithGST = false,
            Items = new List<PurchaseReturnItem>
            {
                new PurchaseReturnItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 20m,
                    Rate = 100m
                }
            }
        };

        var savedReturn = await purchaseService.SaveReturnAsync(purchaseReturn);

        // Assertions
        Assert.NotNull(savedReturn);
        Assert.True(savedReturn.Id > 0);
        Assert.Equal(2000m, savedReturn.GrandTotal);

        // 1. Stock deducted from 120 back to 100
        var prodAfterReturn = await context.Products.FindAsync(1);
        Assert.NotNull(prodAfterReturn);
        Assert.Equal(100m, prodAfterReturn.CurrentStock);

        // 2. Stock transaction recorded (-20)
        var stockTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Purchase Return" && t.ReferenceNumber == "PRET-001");
        Assert.NotNull(stockTx);
        Assert.Equal(-20m, stockTx.Quantity);
        Assert.Equal(1, stockTx.WarehouseId);

        // 3. Accounting Voucher (Debit Note) created
        var voucher = await context.Vouchers
            .Include(v => v.Items)
            .FirstOrDefaultAsync(v => v.ReferenceNumber == "PRET-001");
        Assert.NotNull(voucher);
        Assert.Equal("DebitNote", voucher.VoucherType);
        Assert.Equal(2000m, voucher.TotalAmount);
        Assert.Equal(2, voucher.Items.Count);

        var debitSupplierItem = voucher.Items.FirstOrDefault(i => i.DebitAmount == 2000m);
        var creditPurchaseReturnItem = voucher.Items.FirstOrDefault(i => i.CreditAmount == 2000m);
        Assert.NotNull(debitSupplierItem);
        Assert.NotNull(creditPurchaseReturnItem);

        // 4. Purchase invoice balance updated to 0
        var updatedInvoice = await context.PurchaseInvoices.FindAsync(invoice.Id);
        Assert.NotNull(updatedInvoice);
        Assert.Equal(0m, updatedInvoice.BalanceAmount);
    }

    [Fact]
    public async Task PurchaseReturn_PartialReturn_DeductsPartialStock_AndCalculatesRemaining()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-PARTIAL-01",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            SubTotal = 2000m,
            GrandTotal = 2000m,
            BalanceAmount = 2000m,
            Status = "Posted",
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 20m, Rate = 100m, Amount = 2000m }
            }
        };
        await purchaseService.SaveInvoiceAsync(invoice);

        // Partial return of 8 units
        var returnObj = new PurchaseReturn
        {
            CompanyId = 1,
            ReturnNumber = "PRET-PARTIAL-01",
            ReturnDate = DateTime.Today,
            SupplierId = 1,
            PurchaseInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<PurchaseReturnItem>
            {
                new PurchaseReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 8m, Rate = 100m }
            }
        };
        await purchaseService.SaveReturnAsync(returnObj);

        // Stock was 120, now 112
        var prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(112m, prod.CurrentStock);

        // Balance reduced by 800 (2000 - 800 = 1200)
        var updatedInvoice = await context.PurchaseInvoices.FindAsync(invoice.Id);
        Assert.NotNull(updatedInvoice);
        Assert.Equal(1200m, updatedInvoice.BalanceAmount);

        // Remaining available return quantity = 12
        var returnable = await purchaseService.GetReturnableInvoiceItemsAsync(invoice.Id);
        Assert.Single(returnable);
        Assert.Equal(20m, returnable[0].InvoicedQuantity);
        Assert.Equal(8m, returnable[0].PreviouslyReturnedQuantity);
        Assert.Equal(12m, returnable[0].AvailableReturnQuantity);
    }

    [Fact]
    public async Task PurchaseReturn_QuantityExceedingInvoicedQuantity_ThrowsInvalidOperationException()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-OVER-01",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            SubTotal = 2000m,
            GrandTotal = 2000m,
            BalanceAmount = 2000m,
            Status = "Posted",
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 20m, Rate = 100m, Amount = 2000m }
            }
        };
        await purchaseService.SaveInvoiceAsync(invoice);

        // Try to return 25 units
        var excessReturn = new PurchaseReturn
        {
            CompanyId = 1,
            ReturnNumber = "PRET-EXCESS-01",
            SupplierId = 1,
            PurchaseInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<PurchaseReturnItem>
            {
                new PurchaseReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 25m, Rate = 100m }
            }
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseService.SaveReturnAsync(excessReturn));
        Assert.Contains("exceeds maximum returnable quantity", ex.Message);
    }

    [Fact]
    public async Task DuplicateReturnNumber_ThrowsInvalidOperationException()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);
        var purchaseService = new PurchaseService(context);

        // Save Sales Return
        await salesService.SaveReturnAsync(new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SR-DUP-01",
            CustomerId = 1,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 2m, Rate = 150m }
            }
        });

        // Try saving duplicate sales return number
        var dupSales = new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SR-DUP-01",
            CustomerId = 1,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 1m, Rate = 150m }
            }
        };
        var exSales = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveReturnAsync(dupSales));
        Assert.Contains("already exists", exSales.Message);

        // Save Purchase Return
        await purchaseService.SaveReturnAsync(new PurchaseReturn
        {
            CompanyId = 1,
            ReturnNumber = "PR-DUP-01",
            SupplierId = 1,
            Status = "Completed",
            IsActive = true,
            Items = new List<PurchaseReturnItem>
            {
                new PurchaseReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 2m, Rate = 100m }
            }
        });

        // Try saving duplicate purchase return number
        var dupPurchase = new PurchaseReturn
        {
            CompanyId = 1,
            ReturnNumber = "PR-DUP-01",
            SupplierId = 1,
            Status = "Completed",
            IsActive = true,
            Items = new List<PurchaseReturnItem>
            {
                new PurchaseReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 1m, Rate = 100m }
            }
        };
        var exPurchase = await Assert.ThrowsAsync<InvalidOperationException>(() => purchaseService.SaveReturnAsync(dupPurchase));
        Assert.Contains("already exists", exPurchase.Message);
    }

    [Fact]
    public async Task DeleteSalesReturn_RevertsStockRestoration_RemovesVoucher_AndRestoresInvoiceBalance()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "SINV-DEL-01",
            InvoiceDate = DateTime.Today,
            CustomerId = 1,
            SubTotal = 1500m,
            GrandTotal = 1500m,
            BalanceAmount = 1500m,
            Status = "Posted",
            IsActive = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 10m, Rate = 150m, Amount = 1500m }
            }
        };
        await salesService.SaveInvoiceAsync(invoice);

        // Stock is now 90
        var prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(90m, prod.CurrentStock);

        // Save Sales Return of 5 units (GrandTotal = 750)
        var sReturn = await salesService.SaveReturnAsync(new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-DEL-01",
            CustomerId = 1,
            SalesInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 5m, Rate = 150m }
            }
        });

        // Stock restored to 95, invoice balance reduced to 750
        prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(95m, prod.CurrentStock);

        var inv = await context.SalesInvoices.FindAsync(invoice.Id);
        Assert.NotNull(inv);
        Assert.Equal(750m, inv.BalanceAmount);

        // Delete the return
        var (success, _) = await salesService.DeleteReturnAsync(sReturn.Id);
        Assert.True(success);

        // Assertions after deletion
        // 1. Stock reverted back to 90
        prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(90m, prod.CurrentStock);

        // 2. Stock transaction removed
        var stockTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Sales Return" && t.ReferenceNumber == "SRET-DEL-01");
        Assert.Null(stockTx);

        // 3. Voucher removed
        var voucher = await context.Vouchers
            .FirstOrDefaultAsync(v => v.ReferenceNumber == "SRET-DEL-01");
        Assert.Null(voucher);

        // 4. Invoice balance restored to 1500
        inv = await context.SalesInvoices.FindAsync(invoice.Id);
        Assert.NotNull(inv);
        Assert.Equal(1500m, inv.BalanceAmount);
    }

    [Fact]
    public async Task DeletePurchaseReturn_RevertsStockDeduction_RemovesVoucher_AndRestoresInvoiceBalance()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "PINV-DEL-01",
            InvoiceDate = DateTime.Today,
            SupplierId = 1,
            SubTotal = 2000m,
            GrandTotal = 2000m,
            BalanceAmount = 2000m,
            Status = "Posted",
            IsActive = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 20m, Rate = 100m, Amount = 2000m }
            }
        };
        await purchaseService.SaveInvoiceAsync(invoice);

        // Stock is now 120
        var prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(120m, prod.CurrentStock);

        // Save Purchase Return of 6 units (GrandTotal = 600)
        var pReturn = await purchaseService.SaveReturnAsync(new PurchaseReturn
        {
            CompanyId = 1,
            ReturnNumber = "PRET-DEL-01",
            SupplierId = 1,
            PurchaseInvoiceId = invoice.Id,
            Status = "Completed",
            IsActive = true,
            Items = new List<PurchaseReturnItem>
            {
                new PurchaseReturnItem { ProductId = 1, ProductName = "Steel Turbine Valve", Quantity = 6m, Rate = 100m }
            }
        });

        // Stock deducted to 114, invoice balance reduced to 1400
        prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(114m, prod.CurrentStock);

        var inv = await context.PurchaseInvoices.FindAsync(invoice.Id);
        Assert.NotNull(inv);
        Assert.Equal(1400m, inv.BalanceAmount);

        // Delete the return
        var (success, _) = await purchaseService.DeleteReturnAsync(pReturn.Id);
        Assert.True(success);

        // Assertions after deletion
        // 1. Stock reverted (+6 back to 120)
        prod = await context.Products.FindAsync(1);
        Assert.NotNull(prod);
        Assert.Equal(120m, prod.CurrentStock);

        // 2. Stock transaction removed
        var stockTx = await context.StockTransactions
            .FirstOrDefaultAsync(t => t.TransactionType == "Purchase Return" && t.ReferenceNumber == "PRET-DEL-01");
        Assert.Null(stockTx);

        // 3. Voucher removed
        var voucher = await context.Vouchers
            .FirstOrDefaultAsync(v => v.ReferenceNumber == "PRET-DEL-01");
        Assert.Null(voucher);

        // 4. Invoice balance restored to 2000
        inv = await context.PurchaseInvoices.FindAsync(invoice.Id);
        Assert.NotNull(inv);
        Assert.Equal(2000m, inv.BalanceAmount);
    }

    [Fact]
    public async Task ReturnsWithGST_CalculatesTaxAndTotalCorrectly()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // Return with 18% GST: 10 units at ₹100 = SubTotal ₹1000, Tax ₹180, GrandTotal ₹1180
        var sReturn = new SalesReturn
        {
            CompanyId = 1,
            ReturnNumber = "SRET-GST-01",
            CustomerId = 1,
            Status = "Completed",
            IsActive = true,
            WithGST = true,
            Items = new List<SalesReturnItem>
            {
                new SalesReturnItem
                {
                    ProductId = 1,
                    ProductName = "Steel Turbine Valve",
                    Quantity = 10m,
                    Rate = 100m,
                    TaxPercentage = 18m
                }
            }
        };

        var saved = await salesService.SaveReturnAsync(sReturn);

        Assert.Equal(1000m, saved.SubTotal);
        Assert.Equal(180m, saved.TaxAmount);
        Assert.Equal(1180m, saved.GrandTotal);

        var voucher = await context.Vouchers
            .FirstOrDefaultAsync(v => v.ReferenceNumber == "SRET-GST-01");
        Assert.NotNull(voucher);
        Assert.Equal(1180m, voucher.TotalAmount);
    }
}
