using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ERP.Data;
using ERP.Filters;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;

namespace ERP.Tests;

public class GSTAndAccountingCorrectionTests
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

        // Seed Company Alpha (Tamil Nadu - State code 33)
        context.Companies.Add(new Company
        {
            Id = 1,
            CompanyName = "VMR Alpha Tech",
            CompanyCode = "COMP_A",
            State = "Tamil Nadu",
            GSTNumber = "33AAAAA0000A1Z5",
            SalesBillNextNumber = 1,
            PurchaseBillNextNumber = 1,
            SalesBillPrefix = "SINV-",
            PurchaseBillPrefix = "PINV-",
            FinancialYearStart = new DateTime(DateTime.Today.Year, 4, 1),
            IsActive = true
        });

        // Seed Warehouse
        context.Warehouses.Add(new Warehouse
        {
            Id = 1,
            CompanyId = 1,
            WarehouseName = "Central Hub Chennai",
            WarehouseCode = "WH-CHE-01",
            IsActive = true
        });

        // Seed Customers: One Intra-state (TN - 33), One Inter-state (KA - 29)
        context.Customers.Add(new Customer
        {
            Id = 1,
            CompanyId = 1,
            CustomerName = "Chennai Motors Ltd",
            CustomerCode = "CUST-CHE",
            State = "Tamil Nadu",
            GSTNumber = "33BBBBB1111B1Z6",
            IsActive = true
        });

        context.Customers.Add(new Customer
        {
            Id = 2,
            CompanyId = 1,
            CustomerName = "Bengaluru Avionics",
            CustomerCode = "CUST-BLR",
            State = "Karnataka",
            GSTNumber = "29CCCCC2222C1Z7",
            IsActive = true
        });

        // Seed Suppliers: One Intra-state (TN - 33), One Inter-state (MH - 27)
        context.Suppliers.Add(new Supplier
        {
            Id = 1,
            CompanyId = 1,
            SupplierName = "Coimbatore Castings",
            SupplierCode = "SUPP-CBE",
            State = "Tamil Nadu",
            GSTNumber = "33DDDDD3333D1Z8",
            IsActive = true
        });

        context.Suppliers.Add(new Supplier
        {
            Id = 2,
            CompanyId = 1,
            SupplierName = "Mumbai Steel Works",
            SupplierCode = "SUPP-BOM",
            State = "Maharashtra",
            GSTNumber = "27EEEEE4444E1Z9",
            IsActive = true
        });

        // Seed Standard Account Groups
        context.AccountGroups.Add(new AccountGroup { Id = 1, CompanyId = 1, GroupName = "Sales Accounts", GroupType = "Income", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 2, CompanyId = 1, GroupName = "Sundry Debtors", GroupType = "Asset", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 3, CompanyId = 1, GroupName = "Purchase Accounts", GroupType = "Expense", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 4, CompanyId = 1, GroupName = "Sundry Creditors", GroupType = "Liability", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 5, CompanyId = 1, GroupName = "Duties & Taxes", GroupType = "Liability", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 6, CompanyId = 1, GroupName = "Cash-in-Hand", GroupType = "Asset", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 7, CompanyId = 1, GroupName = "Bank Accounts", GroupType = "Asset", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 8, CompanyId = 1, GroupName = "Capital Account", GroupType = "Equity", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 9, CompanyId = 1, GroupName = "Indirect Expenses", GroupType = "Expense", IsActive = true });

        // Seed Products
        context.Products.Add(new Product
        {
            Id = 1,
            CompanyId = 1,
            ProductName = "Standard Hydraulic Valve 18%",
            ProductCode = "VLV-18",
            PurchasePrice = 800m,
            SalesPrice = 1000m,
            CurrentStock = 100m,
            GSTPercentage = 18m,
            WarehouseId = 1,
            IsActive = true
        });

        context.Products.Add(new Product
        {
            Id = 2,
            CompanyId = 1,
            ProductName = "Precision Sensor 12%",
            ProductCode = "SNR-12",
            PurchasePrice = 400m,
            SalesPrice = 500m,
            CurrentStock = 100m,
            GSTPercentage = 12m,
            WarehouseId = 1,
            IsActive = true
        });

        context.Products.Add(new Product
        {
            Id = 3,
            CompanyId = 1,
            ProductName = "Raw Fasteners 5%",
            ProductCode = "FAS-05",
            PurchasePrice = 40m,
            SalesPrice = 50.33m,
            CurrentStock = 200m,
            GSTPercentage = 5m,
            WarehouseId = 1,
            IsActive = true
        });

        context.SaveChanges();

        // Switch to company 1 regular context
        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        return (context, companyContext);
    }

    [Fact]
    public async Task SalesInvoice_IntraState_SplitsCGSTAndSGST_AndCreatesDoubleEntryPostings()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // Customer 1 is in Tamil Nadu (Same state as Company 1 -> Intra-State)
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            CustomerId = 1,
            InvoiceDate = DateTime.Today,
            WithGST = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Standard Hydraulic Valve 18%",
                    Quantity = 10,
                    Rate = 1000m, // Taxable = 10,000, 18% GST = 1,800 total
                    TaxPercentage = 18m
                }
            }
        };

        var saved = await salesService.SaveInvoiceAsync(invoice);

        // Verify Line-Level Tax Segregation
        Assert.Single(saved.Items);
        var item = saved.Items.First();
        Assert.Equal(10000m, item.Quantity * item.Rate - item.DiscountAmount);
        Assert.Equal(11800m, item.Amount);
        Assert.Equal(1800m, item.TaxAmount);
        Assert.Equal(900m, item.CGSTAmount);
        Assert.Equal(900m, item.SGSTAmount);
        Assert.Equal(0m, item.IGSTAmount);

        // Verify Invoice-Level Totals
        Assert.Equal(10000m, saved.SubTotal);
        Assert.Equal(1800m, saved.TaxAmount);
        Assert.Equal(11800m, saved.GrandTotal);

        // Verify Double-Entry GL Voucher Postings
        var voucher = await context.Vouchers
            .Include(v => v.Items)
                .ThenInclude(i => i.Ledger)
            .FirstOrDefaultAsync(v => v.ReferenceNumber == saved.InvoiceNumber);

        Assert.NotNull(voucher);
        Assert.Equal("Journal", voucher.VoucherType);

        var totalDebit = voucher.Items.Sum(i => i.DebitAmount);
        var totalCredit = voucher.Items.Sum(i => i.CreditAmount);
        Assert.Equal(11800m, totalDebit);
        Assert.Equal(11800m, totalCredit);

        // Check Individual GL Ledger Postings
        var custItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName.Contains("Chennai Motors Ltd"));
        Assert.NotNull(custItem);
        Assert.Equal(11800m, custItem.DebitAmount);

        var salesItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Sales Account");
        Assert.NotNull(salesItem);
        Assert.Equal(10000m, salesItem.CreditAmount);

        var cgstItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Output CGST");
        Assert.NotNull(cgstItem);
        Assert.Equal(900m, cgstItem.CreditAmount);

        var sgstItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Output SGST");
        Assert.NotNull(sgstItem);
        Assert.Equal(900m, sgstItem.CreditAmount);

        var igstItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Output IGST");
        Assert.Null(igstItem); // No IGST for intra-state
    }

    [Fact]
    public async Task SalesInvoice_InterState_AppliesIGST_AndCreatesDoubleEntryPostings()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // Customer 2 is in Karnataka (Company is in Tamil Nadu -> Inter-State)
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            CustomerId = 2,
            InvoiceDate = DateTime.Today,
            WithGST = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Standard Hydraulic Valve 18%",
                    Quantity = 5,
                    Rate = 2000m, // Taxable = 10,000, 18% IGST = 1,800
                    TaxPercentage = 18m
                }
            }
        };

        var saved = await salesService.SaveInvoiceAsync(invoice);

        // Verify Line-Level Tax Segregation
        var item = saved.Items.First();
        Assert.Equal(10000m, item.Quantity * item.Rate - item.DiscountAmount);
        Assert.Equal(11800m, item.Amount);
        Assert.Equal(1800m, item.TaxAmount);
        Assert.Equal(0m, item.CGSTAmount);
        Assert.Equal(0m, item.SGSTAmount);
        Assert.Equal(1800m, item.IGSTAmount);

        // Verify Double-Entry GL Voucher Postings
        var voucher = await context.Vouchers
            .Include(v => v.Items)
                .ThenInclude(i => i.Ledger)
            .FirstOrDefaultAsync(v => v.ReferenceNumber == saved.InvoiceNumber);

        Assert.NotNull(voucher);
        Assert.Equal(11800m, voucher.Items.Sum(i => i.DebitAmount));
        Assert.Equal(11800m, voucher.Items.Sum(i => i.CreditAmount));

        var igstItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Output IGST");
        Assert.NotNull(igstItem);
        Assert.Equal(1800m, igstItem.CreditAmount);

        var cgstItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Output CGST");
        Assert.Null(cgstItem);
    }

    [Fact]
    public async Task PurchaseInvoice_IntraState_SplitsInputCGSTAndSGST_AndBalances()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // Supplier 1 is in Tamil Nadu -> Intra-State
        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            SupplierId = 1,
            InvoiceDate = DateTime.Today,
            WithGST = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem
                {
                    ProductId = 2,
                    ProductName = "Precision Sensor 12%",
                    Quantity = 4,
                    Rate = 500m, // Taxable = 2,000, 12% GST = 240
                    TaxPercentage = 12m
                }
            }
        };

        var saved = await purchaseService.SaveInvoiceAsync(invoice);

        // Verify Line-Level Tax Segregation
        var item = saved.Items.First();
        Assert.Equal(2000m, item.Quantity * item.Rate - item.DiscountAmount);
        Assert.Equal(2240m, item.Amount);
        Assert.Equal(240m, item.TaxAmount);
        Assert.Equal(120m, item.CGSTAmount);
        Assert.Equal(120m, item.SGSTAmount);
        Assert.Equal(0m, item.IGSTAmount);

        // Verify Double-Entry GL Postings
        var voucher = await context.Vouchers
            .Include(v => v.Items)
                .ThenInclude(i => i.Ledger)
            .FirstOrDefaultAsync(v => v.ReferenceNumber == saved.InvoiceNumber);

        Assert.NotNull(voucher);
        Assert.Equal("Journal", voucher.VoucherType);

        var totalDebit = voucher.Items.Sum(i => i.DebitAmount);
        var totalCredit = voucher.Items.Sum(i => i.CreditAmount);
        Assert.Equal(2240m, totalDebit);
        Assert.Equal(2240m, totalCredit);

        var purchaseItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Purchase Account");
        Assert.NotNull(purchaseItem);
        Assert.Equal(2000m, purchaseItem.DebitAmount);

        var inputCgst = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Input CGST");
        Assert.NotNull(inputCgst);
        Assert.Equal(120m, inputCgst.DebitAmount);

        var inputSgst = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Input SGST");
        Assert.NotNull(inputSgst);
        Assert.Equal(120m, inputSgst.DebitAmount);

        var suppItem = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName.Contains("Coimbatore Castings"));
        Assert.NotNull(suppItem);
        Assert.Equal(2240m, suppItem.CreditAmount);
    }

    [Fact]
    public async Task PurchaseInvoice_InterState_AppliesInputIGST_AndBalances()
    {
        var (context, _) = CreateSeededDatabase();
        var purchaseService = new PurchaseService(context);

        // Supplier 2 is in Maharashtra -> Inter-State
        var invoice = new PurchaseInvoice
        {
            CompanyId = 1,
            SupplierId = 2,
            InvoiceDate = DateTime.Today,
            WithGST = true,
            Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Standard Hydraulic Valve 18%",
                    Quantity = 10,
                    Rate = 1000m, // Taxable = 10,000, 18% IGST = 1,800
                    TaxPercentage = 18m
                }
            }
        };

        var saved = await purchaseService.SaveInvoiceAsync(invoice);

        var item = saved.Items.First();
        Assert.Equal(10000m, item.Quantity * item.Rate - item.DiscountAmount);
        Assert.Equal(11800m, item.Amount);
        Assert.Equal(1800m, item.TaxAmount);
        Assert.Equal(0m, item.CGSTAmount);
        Assert.Equal(0m, item.SGSTAmount);
        Assert.Equal(1800m, item.IGSTAmount);

        // Verify Double-Entry GL Postings
        var voucher = await context.Vouchers
            .Include(v => v.Items)
                .ThenInclude(i => i.Ledger)
            .FirstOrDefaultAsync(v => v.ReferenceNumber == saved.InvoiceNumber);

        Assert.NotNull(voucher);
        Assert.Equal(11800m, voucher.Items.Sum(i => i.DebitAmount));
        Assert.Equal(11800m, voucher.Items.Sum(i => i.CreditAmount));

        var inputIgst = voucher.Items.FirstOrDefault(i => i.Ledger != null && i.Ledger.LedgerName == "Input IGST");
        Assert.NotNull(inputIgst);
        Assert.Equal(1800m, inputIgst.DebitAmount);
    }

    [Fact]
    public async Task SalesInvoice_MultipleTaxRates_NoRoundingDrift()
    {
        var (context, _) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // Multiple line items with fractional rates and odd amounts
        var invoice = new SalesInvoice
        {
            CompanyId = 1,
            CustomerId = 1, // Intra-state
            InvoiceDate = DateTime.Today,
            WithGST = true,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem
                {
                    ProductId = 1,
                    ProductName = "Standard Hydraulic Valve 18%",
                    Quantity = 1,
                    Rate = 101.55m, // Taxable 101.55, 18% = 18.279 -> 18.28; CGST 9.14, SGST 9.14
                    TaxPercentage = 18m
                },
                new SalesInvoiceItem
                {
                    ProductId = 3,
                    ProductName = "Raw Fasteners 5%",
                    Quantity = 1,
                    Rate = 50.33m, // Taxable 50.33, 5% = 2.5165 -> 2.52; CGST 1.26, SGST 1.26
                    TaxPercentage = 5m
                }
            }
        };

        var saved = await salesService.SaveInvoiceAsync(invoice);

        var item1 = saved.Items.First(i => i.ProductId == 1);
        Assert.Equal(18.28m, item1.TaxAmount);
        Assert.Equal(9.14m, item1.CGSTAmount);
        Assert.Equal(9.14m, item1.SGSTAmount);
        Assert.Equal(item1.TaxAmount, item1.CGSTAmount + item1.SGSTAmount); // Zero rounding drift

        var item2 = saved.Items.First(i => i.ProductId == 3);
        Assert.Equal(2.52m, item2.TaxAmount);
        Assert.Equal(1.26m, item2.CGSTAmount);
        Assert.Equal(1.26m, item2.SGSTAmount);
        Assert.Equal(item2.TaxAmount, item2.CGSTAmount + item2.SGSTAmount);

        // Total Debit == Total Credit
        var voucher = await context.Vouchers.Include(v => v.Items).FirstOrDefaultAsync(v => v.ReferenceNumber == saved.InvoiceNumber);
        Assert.NotNull(voucher);
        Assert.Equal(voucher.Items.Sum(i => i.DebitAmount), voucher.Items.Sum(i => i.CreditAmount));
    }

    [Fact]
    public async Task SaveVoucher_OutOfBalance_ThrowsInvalidOperationException()
    {
        var (context, _) = CreateSeededDatabase();
        var accountingService = new AccountingService(context);

        var voucher = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-UNBAL-01",
            VoucherType = "Journal",
            VoucherDate = DateTime.Today,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = 1, DebitAmount = 1000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = 2, DebitAmount = 0m, CreditAmount = 800m } // Out of balance by 200
            }
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => accountingService.SaveVoucherAsync(voucher));
        Assert.Contains("out of balance", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveVoucher_Balanced_Succeeds()
    {
        var (context, _) = CreateSeededDatabase();
        var accountingService = new AccountingService(context);

        var voucher = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-BAL-01",
            VoucherType = "Journal",
            VoucherDate = DateTime.Today,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = 1, DebitAmount = 1500m, CreditAmount = 0m },
                new VoucherItem { LedgerId = 2, DebitAmount = 0m, CreditAmount = 1500m }
            }
        };

        var saved = await accountingService.SaveVoucherAsync(voucher);
        Assert.True(saved.Id > 0);
        Assert.Equal(1500m, saved.TotalAmount);
    }

    [Fact]
    public async Task CashBook_OpeningBalance_CounterLedger_AndRunningBalance()
    {
        var (context, _) = CreateSeededDatabase();
        var accountingService = new AccountingService(context);

        // Create Cash Ledger with initial opening balance
        var cashGroup = await context.AccountGroups.FirstAsync(g => g.GroupName == "Cash-in-Hand");
        var cashLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "LED-CASH-01",
            LedgerName = "Cash in Hand",
            AccountGroupId = cashGroup.Id,
            OpeningBalance = 10000m,
            BalanceType = "Dr",
            IsActive = true
        };
        context.Ledgers.Add(cashLedger);

        // Counter Ledgers
        var customerLedger = new Ledger { CompanyId = 1, LedgerCode = "LED-CUST-X", LedgerName = "Customer Apex", AccountGroupId = 2, IsActive = true };
        var supplierLedger = new Ledger { CompanyId = 1, LedgerCode = "LED-SUPP-Y", LedgerName = "Supplier Omega", AccountGroupId = 4, IsActive = true };
        context.Ledgers.AddRange(customerLedger, supplierLedger);
        await context.SaveChangesAsync();

        var baseDate = DateTime.Today.AddDays(-10);

        // Transaction 1: Prior to statement start date (e.g. Day -5) -> Receipt of 2,000
        var vPrior = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-PRIOR-01",
            VoucherType = "Receipt",
            VoucherDate = baseDate.AddDays(-5),
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = cashLedger.Id, DebitAmount = 2000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = customerLedger.Id, DebitAmount = 0m, CreditAmount = 2000m }
            }
        };
        await accountingService.SaveVoucherAsync(vPrior);

        // Transaction 2: Within statement range -> Payment of 3,000 to Supplier Omega
        var vRange1 = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-RANGE-01",
            VoucherType = "Payment",
            VoucherDate = baseDate.AddDays(1),
            Narration = "Payment for hardware goods",
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = supplierLedger.Id, DebitAmount = 3000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = cashLedger.Id, DebitAmount = 0m, CreditAmount = 3000m }
            }
        };
        await accountingService.SaveVoucherAsync(vRange1);

        // Transaction 3: Within statement range -> Receipt of 5,000 from Customer Apex
        var vRange2 = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-RANGE-02",
            VoucherType = "Receipt",
            VoucherDate = baseDate.AddDays(3),
            Narration = "Advance collection",
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = cashLedger.Id, DebitAmount = 5000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = customerLedger.Id, DebitAmount = 0m, CreditAmount = 5000m }
            }
        };
        await accountingService.SaveVoucherAsync(vRange2);

        // Query Cash Book from baseDate to baseDate + 5 days
        var stmt = await accountingService.GetCashBookStatementAsync(baseDate, baseDate.AddDays(5));

        // 1. Opening balance must be 12,000 (10,000 initial + 2,000 prior receipt)
        Assert.Equal(12000m, stmt.OpeningBalance);

        // 2. Entries must be 2 within range
        Assert.Equal(2, stmt.Entries.Count);

        // Entry 1: Payment to Supplier Omega
        var e1 = stmt.Entries[0];
        Assert.Equal("VCH-RANGE-01", e1.VoucherNumber);
        Assert.Equal("Payment", e1.VoucherType);
        Assert.Equal("Supplier Omega", e1.CounterLedgerName); // Displays opposing party!
        Assert.Equal(0m, e1.Debit);
        Assert.Equal(3000m, e1.Credit);
        Assert.Equal(9000m, e1.RunningBalance); // 12,000 - 3,000 = 9,000

        // Entry 2: Receipt from Customer Apex
        var e2 = stmt.Entries[1];
        Assert.Equal("VCH-RANGE-02", e2.VoucherNumber);
        Assert.Equal("Receipt", e2.VoucherType);
        Assert.Equal("Customer Apex", e2.CounterLedgerName); // Displays opposing party!
        Assert.Equal(5000m, e2.Debit);
        Assert.Equal(0m, e2.Credit);
        Assert.Equal(14000m, e2.RunningBalance); // 9,000 + 5,000 = 14,000

        // Totals and Closing Balance
        Assert.Equal(5000m, stmt.TotalDebit);
        Assert.Equal(3000m, stmt.TotalCredit);
        Assert.Equal(14000m, stmt.ClosingBalance);
    }

    [Fact]
    public async Task BankBook_BankSpecificFiltering_AndRunningBalance()
    {
        var (context, _) = CreateSeededDatabase();
        var accountingService = new AccountingService(context);

        var bankGroup = await context.AccountGroups.FirstAsync(g => g.GroupName == "Bank Accounts");
        var hdfcLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "BANK-HDFC",
            LedgerName = "HDFC Current Account",
            AccountGroupId = bankGroup.Id,
            OpeningBalance = 25000m,
            BalanceType = "Dr",
            IsActive = true
        };
        var iciciLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "BANK-ICICI",
            LedgerName = "ICICI Current Account",
            AccountGroupId = bankGroup.Id,
            OpeningBalance = 50000m,
            BalanceType = "Dr",
            IsActive = true
        };
        var partyLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "LED-PARTY-01",
            LedgerName = "Client Syndicate",
            AccountGroupId = 2,
            IsActive = true
        };
        context.Ledgers.AddRange(hdfcLedger, iciciLedger, partyLedger);
        await context.SaveChangesAsync();

        var date = DateTime.Today;

        // Transaction 1 in HDFC: Deposit 15,000
        var vHdfc = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-HDFC-01",
            VoucherType = "Receipt",
            VoucherDate = date,
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = hdfcLedger.Id, DebitAmount = 15000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = partyLedger.Id, DebitAmount = 0m, CreditAmount = 15000m }
            }
        };
        await accountingService.SaveVoucherAsync(vHdfc);

        // Transaction 2 in ICICI: Deposit 30,000
        var vIcici = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-ICICI-01",
            VoucherType = "Receipt",
            VoucherDate = date,
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = iciciLedger.Id, DebitAmount = 30000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = partyLedger.Id, DebitAmount = 0m, CreditAmount = 30000m }
            }
        };
        await accountingService.SaveVoucherAsync(vIcici);

        // Filter specifically for HDFC
        var hdfcStmt = await accountingService.GetBankBookStatementAsync(date.AddDays(-1), date.AddDays(1), hdfcLedger.Id);
        Assert.Equal(25000m, hdfcStmt.OpeningBalance);
        Assert.Single(hdfcStmt.Entries);
        Assert.Equal("VCH-HDFC-01", hdfcStmt.Entries[0].VoucherNumber);
        Assert.Equal("Client Syndicate", hdfcStmt.Entries[0].CounterLedgerName);
        Assert.Equal(40000m, hdfcStmt.ClosingBalance);

        // Filter specifically for ICICI
        var iciciStmt = await accountingService.GetBankBookStatementAsync(date.AddDays(-1), date.AddDays(1), iciciLedger.Id);
        Assert.Equal(50000m, iciciStmt.OpeningBalance);
        Assert.Single(iciciStmt.Entries);
        Assert.Equal("VCH-ICICI-01", iciciStmt.Entries[0].VoucherNumber);
        Assert.Equal(80000m, iciciStmt.ClosingBalance);
    }

    [Fact]
    public async Task BalanceSheet_Equation_AssetsEqualsLiabilitiesPlusEquity_WithNetProfit()
    {
        var (context, _) = CreateSeededDatabase();
        var accountingService = new AccountingService(context);

        // Setup Capital: 100,000 Cr, Cash: 100,000 Dr
        var capGroup = await context.AccountGroups.FirstAsync(g => g.GroupName == "Capital Account");
        var cashGroup = await context.AccountGroups.FirstAsync(g => g.GroupName == "Cash-in-Hand");
        var capitalLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "CAP-01",
            LedgerName = "Share Capital",
            AccountGroupId = capGroup.Id,
            OpeningBalance = 100000m,
            BalanceType = "Cr",
            IsActive = true
        };
        var cashLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "CASH-MAIN",
            LedgerName = "Main Cash",
            AccountGroupId = cashGroup.Id,
            OpeningBalance = 10000m,
            BalanceType = "Dr",
            IsActive = true
        };

        // Seed Sales Account (Revenue) & Indirect Expense
        var salesGroup = await context.AccountGroups.FirstAsync(g => g.GroupName == "Sales Accounts");
        var salesLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "SALES-01",
            LedgerName = "General Sales",
            AccountGroupId = salesGroup.Id,
            OpeningBalance = 0m,
            BalanceType = "Cr",
            IsActive = true
        };

        var expGroup = await context.AccountGroups.FirstAsync(g => g.GroupName == "Indirect Expenses");
        var rentLedger = new Ledger
        {
            CompanyId = 1,
            LedgerCode = "EXP-RENT",
            LedgerName = "Office Rent Expense",
            AccountGroupId = expGroup.Id,
            OpeningBalance = 0m,
            BalanceType = "Dr",
            IsActive = true
        };

        context.Ledgers.AddRange(capitalLedger, cashLedger, salesLedger, rentLedger);
        await context.SaveChangesAsync();

        // Transaction 1: Initial capital deposit into Cash -> Cash Dr 100,000, Capital Cr 100,000
        // (Wait, opening balance of Capital is already 100,000 Cr and Cash is 100,000 Dr if we set opening balance!)
        cashLedger.OpeningBalance = 100000m;
        await context.SaveChangesAsync();

        // Transaction 1: Sale of goods for Cash -> Cash Dr 30,000, Sales Cr 30,000
        var vSale = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-SALE-01",
            VoucherType = "Receipt",
            VoucherDate = DateTime.Today,
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = cashLedger.Id, DebitAmount = 30000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = salesLedger.Id, DebitAmount = 0m, CreditAmount = 30000m }
            }
        };
        await accountingService.SaveVoucherAsync(vSale);

        // Transaction 2: Rent payment via Cash -> Rent Dr 10,000, Cash Cr 10,000
        var vRent = new Voucher
        {
            CompanyId = 1,
            VoucherNumber = "VCH-RENT-01",
            VoucherType = "Payment",
            VoucherDate = DateTime.Today,
            IsActive = true,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = rentLedger.Id, DebitAmount = 10000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = cashLedger.Id, DebitAmount = 0m, CreditAmount = 10000m }
            }
        };
        await accountingService.SaveVoucherAsync(vRent);

        // Now calculate Balance Sheet
        var bs = await accountingService.GetBalanceSheetAsync(DateTime.Today);

        // Net Profit = GrossSales (30,000) - IndirectExpense (10,000) = 20,000
        // Cash Balance = 100,000 (initial) + 30,000 (sale) - 10,000 (rent) = 120,000
        // Total Assets = 120,000
        // Capital = 100,000
        // Reserves & Surplus (Current P&L Net Profit) = 20,000
        // Total Equities = 120,000
        // Total Liabilities = 0
        // Assets == Liabilities + Equity!

        Assert.Equal(120000m, bs.TotalAssets);
        Assert.Equal(0m, bs.TotalLiabilities);
        Assert.Equal(120000m, bs.TotalEquities);

        // Fundamental Double-Entry Accounting Equation: Assets = Liabilities + Equity
        Assert.Equal(bs.TotalAssets, bs.TotalLiabilities + bs.TotalEquities);

        // Verify that current period profit line item is present in Equities
        var plItem = bs.Equities.FirstOrDefault(e => e.LedgerCode == "PL-CURRENT");
        Assert.NotNull(plItem);
        Assert.Equal(20000m, plItem.Balance);
        Assert.Equal("Cr", plItem.BalanceType);
    }

    [Fact]
    public void PermissionFilter_ResolvePageName_MapsGenericVouchersProperly()
    {
        // 1. Test SaveVoucher with Payment Voucher object
        var actionExecutingContext = new ActionExecutingContext(
            new ActionContext(
                new DefaultHttpContext(),
                new RouteData(),
                new ActionDescriptor()
            ),
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>
            {
                { "voucher", new Voucher { VoucherType = "Payment" } }
            },
            new object()
        );

        var pageName = PermissionFilter.ResolvePageName("accounts", "SaveVoucher", actionExecutingContext);
        Assert.Equal("Payment Voucher", pageName);

        // 2. Test SaveVoucher with Receipt Voucher object
        actionExecutingContext.ActionArguments["voucher"] = new Voucher { VoucherType = "Receipt" };
        Assert.Equal("Receipt Voucher", PermissionFilter.ResolvePageName("accounts", "SaveVoucher", actionExecutingContext));

        // 3. Test SaveVoucher with Contra Voucher object
        actionExecutingContext.ActionArguments["voucher"] = new Voucher { VoucherType = "Contra" };
        Assert.Equal("Contra Voucher", PermissionFilter.ResolvePageName("accounts", "SaveVoucher", actionExecutingContext));

        // 4. Test SaveVoucher with DebitNote object
        actionExecutingContext.ActionArguments["voucher"] = new Voucher { VoucherType = "DebitNote" };
        Assert.Equal("Debit Note", PermissionFilter.ResolvePageName("accounts", "SaveVoucher", actionExecutingContext));

        // 5. Test SaveVoucher with CreditNote object
        actionExecutingContext.ActionArguments["voucher"] = new Voucher { VoucherType = "CreditNote" };
        Assert.Equal("Credit Note", PermissionFilter.ResolvePageName("accounts", "SaveVoucher", actionExecutingContext));

        // 6. Test direct action name routing
        Assert.Equal("Cash Book", PermissionFilter.ResolvePageName("accounts", "CashBook", actionExecutingContext));
        Assert.Equal("Bank Book", PermissionFilter.ResolvePageName("accounts", "BankBook", actionExecutingContext));
    }
}
