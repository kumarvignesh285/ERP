using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using ERP.Controllers;
using ERP.Data;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;

namespace ERP.Tests;

public class MasterSettingsModuleTests
{
    private class TestCompanyContext : ICompanyContext
    {
        public int? CurrentCompanyId { get; set; } = 1;
        public string? CurrentCompanyCode { get; set; } = "TEST_A";
        public string? CurrentCompanyName { get; set; } = "Test Company A";
        public int? CompanyId => CurrentCompanyId;
        public string? CompanyCode => CurrentCompanyCode;
        public string? CompanyName => CurrentCompanyName;
        public bool HasActiveCompany => CurrentCompanyId.HasValue && CurrentCompanyId.Value > 0;
        public bool HasCompanyContext => HasActiveCompany;
        public bool IsSuperAdmin { get; set; } = true;
        public bool IsAuthenticated => true;

        public void SetCompanyOverride(int? companyId, string? companyCode, string? companyName)
        {
            CurrentCompanyId = companyId;
            CurrentCompanyCode = companyCode;
            CurrentCompanyName = companyName;
        }
    }

    private (AppDbContext Context, TestCompanyContext CompanyContext, SettingsService Service) CreateTestEnvironment()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var companyContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 1 };
        var context = new AppDbContext(options, companyContext);

        // Seed Companies
        context.Companies.Add(new Company
        {
            Id = 1,
            CompanyName = "VMR Qubrix Main Ltd",
            CompanyCode = "VMR_MAIN",
            GSTNumber = "33ABCDE1234F1Z5",
            State = "Tamil Nadu",
            City = "Chennai",
            SalesBillPrefix = "INV-",
            SalesBillStartNumber = 1,
            SalesBillNextNumber = 1,
            PurchaseBillPrefix = "PINV-",
            PurchaseBillStartNumber = 1,
            PurchaseBillNextNumber = 1,
            Currency = "INR",
            BillType = "TAX INVOICE",
            IsActive = true
        });

        context.Companies.Add(new Company
        {
            Id = 2,
            CompanyName = "VMR Secondary Branch Ltd",
            CompanyCode = "VMR_SEC",
            GSTNumber = "29ABCDE1234F1Z6",
            State = "Karnataka",
            City = "Bangalore",
            SalesBillPrefix = "SINV-",
            SalesBillStartNumber = 1,
            SalesBillNextNumber = 1,
            Currency = "INR",
            IsActive = true
        });

        // Seed Warehouse
        context.Warehouses.Add(new Warehouse
        {
            Id = 1,
            CompanyId = 1,
            WarehouseCode = "WH-HQ",
            WarehouseName = "HQ Central Warehouse",
            City = "Chennai",
            IsActive = true
        });

        context.SaveChanges();

        var service = new SettingsService(context, NullLogger<SettingsService>.Instance);
        return (context, companyContext, service);
    }

    [Fact]
    public async Task Settings_Initialization_CreatesDefaultSettings_ForAll14Categories()
    {
        var (context, _, service) = CreateTestEnvironment();

        await service.EnsureDefaultSettingsForCompanyAsync(1);

        var settings = await context.CompanySettings.IgnoreQueryFilters().Where(cs => cs.CompanyId == 1).ToListAsync();
        Assert.NotEmpty(settings);

        // Verify distinct categories
        var categories = settings.Select(s => s.Category).Distinct().ToList();
        Assert.True(categories.Count >= 14, $"Expected at least 14 categories, found: {categories.Count}");

        Assert.Contains("CompanyBranch", categories);
        Assert.Contains("GstTax", categories);
        Assert.Contains("DocumentNumbering", categories);
        Assert.Contains("Inventory", categories);
        Assert.Contains("PricingDiscount", categories);
        Assert.Contains("Payment", categories);
        Assert.Contains("CustomerSupplier", categories);
        Assert.Contains("InvoicePrinting", categories);
        Assert.Contains("Notification", categories);
        Assert.Contains("SecurityApproval", categories);
        Assert.Contains("BarcodeProduct", categories);
        Assert.Contains("LoyaltyRewards", categories);
        Assert.Contains("ShiftCash", categories);
        Assert.Contains("SystemPreferences", categories);

        // Verify sensible defaults
        var gstRate = await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1);
        Assert.Equal(18.00m, gstRate);

        var allowNegative = await service.GetSettingValueAsync<bool>("AllowNegativeStock", 1);
        Assert.False(allowNegative);

        var invPrefix = await service.GetSettingValueAsync("SalesInvoicePrefix", 1);
        Assert.Equal("INV-", invPrefix);
    }

    [Fact]
    public async Task CompanySetting_FallbackAndHierarchy_BranchOverridesCompany_CompanyOverridesSystem()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        // Create a Branch
        var branch = new Branch
        {
            CompanyId = 1,
            BranchCode = "BR-NORTH",
            BranchName = "North Outlet",
            IsActive = true
        };
        context.Branches.Add(branch);
        await context.SaveChangesAsync();

        // 1. Verify company level returns company setting
        var companyPrefix = await service.GetSettingValueAsync("SalesInvoicePrefix", 1, null);
        Assert.Equal("INV-", companyPrefix);

        // Branch with no override yet returns company level
        var branchPrefixInitial = await service.GetSettingValueAsync("SalesInvoicePrefix", 1, branch.Id);
        Assert.Equal("INV-", branchPrefixInitial);

        // 2. Set branch-specific override
        context.BranchSettings.Add(new BranchSetting
        {
            CompanyId = 1,
            BranchId = branch.Id,
            Category = "DocumentNumbering",
            SettingKey = "SalesInvoicePrefix",
            SettingValue = "NORTH-INV-",
            IsActive = true
        });
        await context.SaveChangesAsync();

        // Querying with branchId returns the branch override
        var branchPrefixOverridden = await service.GetSettingValueAsync("SalesInvoicePrefix", 1, branch.Id);
        Assert.Equal("NORTH-INV-", branchPrefixOverridden);

        // Querying without branchId still returns Company level default
        var companyPrefixUnchanged = await service.GetSettingValueAsync("SalesInvoicePrefix", 1, null);
        Assert.Equal("INV-", companyPrefixUnchanged);
    }

    [Fact]
    public async Task SettingsAuditLog_RecordsChangesWithOldAndNewValues()
    {
        var (context, _, service) = CreateTestEnvironment();
        var model = await service.GetMasterSettingsAsync(1);

        // Modify GstRate from 18 to 12
        model.GstTax.DefaultGstRate = 12.00m;
        model.Inventory.AllowNegativeStock = true;

        var saved = await service.SaveMasterSettingsAsync(model, "user-101", "Alice Auditor", "127.0.0.1", "TestAgent");
        Assert.True(saved);

        var auditLogs = await service.GetAuditLogsAsync(1);
        Assert.NotEmpty(auditLogs);

        var gstRateLog = auditLogs.FirstOrDefault(l => l.SettingKey == "DefaultGstRate");
        Assert.NotNull(gstRateLog);
        Assert.Equal("18.00", gstRateLog.OldValue);
        Assert.Equal("12.00", gstRateLog.NewValue);
        Assert.Equal("Alice Auditor", gstRateLog.ChangedByUserName);
        Assert.Equal("Updated", gstRateLog.Action);

        var negativeStockLog = auditLogs.FirstOrDefault(l => l.SettingKey == "AllowNegativeStock");
        Assert.NotNull(negativeStockLog);
        Assert.Equal("false", negativeStockLog.OldValue);
        Assert.Equal("true", negativeStockLog.NewValue);
    }

    [Fact]
    public async Task ResetCategoryToDefaults_RevertsSettingsAndLogsAudit()
    {
        var (context, _, service) = CreateTestEnvironment();
        var model = await service.GetMasterSettingsAsync(1);

        // Change Gst settings
        model.GstTax.DefaultGstRate = 28.00m;
        model.GstTax.CompositionScheme = true;
        await service.SaveMasterSettingsAsync(model, "user-101", "Alice", "127.0.0.1", null);

        var modifiedRate = await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1);
        Assert.Equal(28.00m, modifiedRate);

        // Reset category to defaults
        var reset = await service.ResetCategoryToDefaultsAsync(1, null, "GstTax", "user-admin", "SuperAdmin", "127.0.0.1");
        Assert.True(reset);

        // Verify values reverted
        var revertedRate = await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1);
        Assert.Equal(18.00m, revertedRate);

        var revertedComp = await service.GetSettingValueAsync<bool>("CompositionScheme", 1);
        Assert.False(revertedComp);

        // Verify audit log recorded reset action
        var auditLogs = await service.GetAuditLogsAsync(1, "GstTax");
        var resetLog = auditLogs.FirstOrDefault(l => l.Action == "ResetToDefault" && l.SettingKey == "DefaultGstRate");
        Assert.NotNull(resetLog);
        Assert.Equal("28.00", resetLog.OldValue);
        Assert.Equal("18.00", resetLog.NewValue);
    }

    [Fact]
    public async Task DocumentNumbering_ReserveNextDocumentNumber_IsSafeAndFormatsCorrectly()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        var preview = await service.PreviewNextDocumentNumberAsync(1, null, "SalesInvoice");
        Assert.Equal("INV-000001", preview);

        var num1 = await service.ReserveNextDocumentNumberAsync(1, null, "SalesInvoice");
        Assert.Equal("INV-000001", num1);

        var num2 = await service.ReserveNextDocumentNumberAsync(1, null, "SalesInvoice");
        Assert.Equal("INV-000002", num2);

        var num3 = await service.ReserveNextDocumentNumberAsync(1, null, "SalesInvoice");
        Assert.Equal("INV-000003", num3);

        // Verify company table was kept in sync
        var company = await context.Companies.IgnoreQueryFilters().FirstAsync(c => c.Id == 1);
        Assert.Equal(4, company.SalesBillNextNumber);
    }

    [Fact]
    public async Task DocumentNumbering_SequentialReservations_YieldUniqueNumbers()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        var generatedNumbers = new List<string>();
        for (int i = 0; i < 20; i++)
        {
            var docNum = await service.ReserveNextDocumentNumberAsync(1, null, "SalesInvoice");
            generatedNumbers.Add(docNum);
        }

        // Check for duplicates
        var distinctCount = generatedNumbers.Distinct().Count();
        Assert.Equal(20, distinctCount);
        Assert.Equal("INV-000001", generatedNumbers[0]);
        Assert.Equal("INV-000020", generatedNumbers[19]);
    }

    [Fact]
    public async Task BranchManagement_CreateUpdateAndDeactivate_FunctionsCorrectly()
    {
        var (context, _, service) = CreateTestEnvironment();

        var newBranch = new Branch
        {
            CompanyId = 1,
            BranchCode = "BR-MUMBAI",
            BranchName = "Mumbai Regional Office",
            City = "Mumbai",
            State = "Maharashtra",
            Phone = "022-12345678",
            Email = "mumbai@vmrqubrix.com",
            WarehouseId = 1
        };

        var savedBranch = await service.SaveBranchAsync(newBranch, "AdminUser");
        Assert.True(savedBranch.Id > 0);

        // Fetch
        var branches = await service.GetBranchesAsync(1);
        Assert.Contains(branches, b => b.BranchCode == "BR-MUMBAI");

        // Update
        savedBranch.BranchName = "Mumbai Financial Hub";
        await service.SaveBranchAsync(savedBranch, "AdminUser");

        var updated = await service.GetBranchByIdAsync(savedBranch.Id, 1);
        Assert.NotNull(updated);
        Assert.Equal("Mumbai Financial Hub", updated.BranchName);

        // Deactivate
        var deactivated = await service.DeleteBranchAsync(savedBranch.Id, 1);
        Assert.True(deactivated);

        var activeBranches = await service.GetBranchesAsync(1);
        Assert.DoesNotContain(activeBranches, b => b.Id == savedBranch.Id);
    }

    [Fact]
    public async Task MultiCompany_Isolation_CompanySettingsSeparated()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);
        await service.EnsureDefaultSettingsForCompanyAsync(2);

        // Set Company 1 prefix to "A-INV-"
        var model1 = await service.GetMasterSettingsAsync(1);
        model1.DocumentNumbering.SalesInvoicePrefix = "A-INV-";
        await service.SaveMasterSettingsAsync(model1, "user-1", "Admin A", null, null);

        // Set Company 2 prefix to "B-INV-"
        var model2 = await service.GetMasterSettingsAsync(2);
        model2.DocumentNumbering.SalesInvoicePrefix = "B-INV-";
        await service.SaveMasterSettingsAsync(model2, "user-2", "Admin B", null, null);

        var prefix1 = await service.GetSettingValueAsync("SalesInvoicePrefix", 1);
        var prefix2 = await service.GetSettingValueAsync("SalesInvoicePrefix", 2);

        Assert.Equal("A-INV-", prefix1);
        Assert.Equal("B-INV-", prefix2);
    }

    [Fact]
    public async Task ExistingInvoices_RemainUnaffected_WhenTaxAndPricingSettingsChange()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        // Seed an existing invoice with locked amounts
        var invoice = new SalesInvoice
        {
            Id = 1,
            CompanyId = 1,
            InvoiceNumber = "INV-000001",
            InvoiceDate = DateTime.Today.AddDays(-10),
            SubTotal = 1000.00m,
            TaxAmount = 180.00m,
            GrandTotal = 1180.00m,
            DiscountAmount = 0,
            Status = "Completed",
            CreatedAt = DateTime.UtcNow
        };
        context.SalesInvoices.Add(invoice);
        await context.SaveChangesAsync();

        // Now modify settings: change default tax to 28% and enable high discount
        var model = await service.GetMasterSettingsAsync(1);
        model.GstTax.DefaultGstRate = 28.00m;
        model.PricingDiscount.MaxDiscountWithoutApproval = 50.00m;
        await service.SaveMasterSettingsAsync(model, "user-1", "Admin", null, null);

        // Verify the existing invoice values are completely preserved and untouched
        var loadedInvoice = await context.SalesInvoices.IgnoreQueryFilters().FirstAsync(i => i.Id == 1);
        Assert.Equal(180.00m, loadedInvoice.TaxAmount);
        Assert.Equal(1180.00m, loadedInvoice.GrandTotal);
        Assert.Equal("INV-000001", loadedInvoice.InvoiceNumber);
    }

    [Fact]
    public async Task SystemSettings_Inheritance_And_NoSilentOverwrite_OnCompanyProvision()
    {
        var (context, _, service) = CreateTestEnvironment();

        // Customize global System default GST rate to 12%
        var sysModel = await service.GetMasterSettingsAsync(1, null, "System");
        sysModel.GstTax.DefaultGstRate = 12.00m;
        var sysSave = await service.SaveMasterSettingsWithValidationAsync(sysModel, "super", "SuperAdmin", "127.0.0.1", null);
        Assert.True(sysSave.Success);

        // Initialize Company 1 -> should inherit 12% from SystemSettings
        await service.EnsureDefaultSettingsForCompanyAsync(1);
        var comp1Rate = await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1);
        Assert.Equal(12.00m, comp1Rate);

        // Customize Company 1 to 28%
        var c1Model = await service.GetMasterSettingsAsync(1);
        c1Model.GstTax.DefaultGstRate = 28.00m;
        await service.SaveMasterSettingsAsync(c1Model, "admin1", "Admin1", null, null);

        // Re-running initialization must NEVER silently overwrite existing Company 1 setting
        await service.EnsureDefaultSettingsForCompanyAsync(1);
        var comp1RateAfter = await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1);
        Assert.Equal(28.00m, comp1RateAfter);
    }

    [Fact]
    public async Task BranchOverrides_AvoidDuplicateRecords_AndSupportRevertToCompanyDefault()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        var branch = await service.SaveBranchAsync(new Branch
        {
            CompanyId = 1,
            BranchCode = "BR-WEST",
            BranchName = "West Branch"
        }, "Admin");

        // Load branch model and change ONLY DefaultGstRate to 5%
        var branchModel = await service.GetMasterSettingsAsync(1, branch.Id, "Branch");
        branchModel.GstTax.DefaultGstRate = 5.00m;
        var saveResult = await service.SaveMasterSettingsWithValidationAsync(branchModel, "u1", "Admin", null, null);
        Assert.True(saveResult.Success);

        // Verify ONLY DefaultGstRate was inserted into BranchSettings (no 152 duplicate rows!)
        var branchRows = await context.BranchSettings.IgnoreQueryFilters()
            .Where(bs => bs.BranchId == branch.Id)
            .ToListAsync();
        Assert.Single(branchRows);
        Assert.Equal("DefaultGstRate", branchRows[0].SettingKey);
        Assert.Equal("5.00", branchRows[0].SettingValue);

        // Verify effective values
        Assert.Equal(5.00m, await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1, branch.Id));
        Assert.Equal(18.00m, await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1, null));

        // Revert override back to Company Default
        var reverted = await service.RevertBranchOverrideAsync(1, branch.Id, "DefaultGstRate", "u1", "Admin", null);
        Assert.True(reverted);

        Assert.Empty(await context.BranchSettings.IgnoreQueryFilters().Where(bs => bs.BranchId == branch.Id).ToListAsync());
        Assert.Equal(18.00m, await service.GetSettingValueAsync<decimal>("DefaultGstRate", 1, branch.Id));
    }

    [Fact]
    public async Task OptimisticConcurrency_RejectsStaleOverwrite_UnlessForceConfirmed()
    {
        var (_, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        // Admin A and Admin B load settings concurrently
        var adminAModel = await service.GetMasterSettingsAsync(1);
        var adminBModel = await service.GetMasterSettingsAsync(1);

        // Admin A saves first
        adminAModel.Inventory.LowStockThreshold = 15m;
        var resA = await service.SaveMasterSettingsWithValidationAsync(adminAModel, "uA", "AdminA", null, null);
        Assert.True(resA.Success);

        // Admin B tries saving with stale ConcurrencyStamp
        adminBModel.Inventory.LowStockThreshold = 25m;
        var resB = await service.SaveMasterSettingsWithValidationAsync(adminBModel, "uB", "AdminB", null, null);
        Assert.False(resB.Success);
        Assert.True(resB.IsConcurrencyConflict);

        // Verify Admin A's setting was NOT silently overwritten
        Assert.Equal(15m, await service.GetSettingValueAsync<decimal>("LowStockThreshold", 1));

        // Force overwrite when explicitly confirmed
        adminBModel.ForceOverwrite = true;
        var resBForce = await service.SaveMasterSettingsWithValidationAsync(adminBModel, "uB", "AdminB", null, null);
        Assert.True(resBForce.Success);
        Assert.Equal(25m, await service.GetSettingValueAsync<decimal>("LowStockThreshold", 1));
    }

    [Fact]
    public async Task SensitiveSecrets_ArePreservedWhenEmpty_AndRedactedInAuditLogs()
    {
        var (_, _, service) = CreateTestEnvironment();
        var model = await service.GetMasterSettingsAsync(1);

        model.Notification.SmtpPassword = "SuperSecretPassword123!";
        await service.SaveMasterSettingsWithValidationAsync(model, "u1", "Admin", null, null);

        // Reload model (SmtpPassword field is not echoed, HasSavedSmtpPassword is true)
        var reloaded = await service.GetMasterSettingsAsync(1);
        Assert.True(reloaded.HasSavedSmtpPassword);
        Assert.Equal("", reloaded.Notification.SmtpPassword);

        // Save another setting with SmtpPassword left blank -> secret must NOT be wiped
        reloaded.Notification.SmtpPort = 465;
        await service.SaveMasterSettingsWithValidationAsync(reloaded, "u1", "Admin", null, null);

        var persistedPwd = await service.GetSettingValueAsync("SmtpPassword", 1);
        Assert.Equal("SuperSecretPassword123!", persistedPwd);

        // Audit log must redact the password value
        var logs = await service.GetAuditLogsAsync(1, "Notification");
        var pwdLog = logs.FirstOrDefault(l => l.SettingKey == "SmtpPassword");
        Assert.NotNull(pwdLog);
        Assert.Equal("********", pwdLog.NewValue);
    }

    [Fact]
    public async Task SettingsValidation_RejectsInvalidValuesAndExcessiveDocLength()
    {
        var (_, _, service) = CreateTestEnvironment();
        var model = await service.GetMasterSettingsAsync(1);

        // Prefix (16) + Padding (6) = 22 > 20 char database limit
        model.DocumentNumbering.SalesInvoicePrefix = "VERY-LONG-PREFIX";
        model.GstTax.DefaultGstRate = 150m; // > 100%
        model.Notification.SmtpPort = 99999; // invalid port

        var result = await service.SaveMasterSettingsWithValidationAsync(model, "u1", "Admin", null, null);
        Assert.False(result.Success);
        Assert.True(result.ValidationErrors.ContainsKey("SalesInvoiceLen"));
        Assert.True(result.ValidationErrors.ContainsKey("DefaultGstRate"));
        Assert.True(result.ValidationErrors.ContainsKey("SmtpPort"));
    }

    [Fact]
    public async Task ConcurrentDocumentNumbering_ProducesUniqueNumbers_AndSkipsExisting()
    {
        var (context, _, service) = CreateTestEnvironment();
        await service.EnsureDefaultSettingsForCompanyAsync(1);

        // Pre-seed INV-000003 as an existing invoice to test duplicate skipping
        context.SalesInvoices.Add(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-000003",
            CustomerId = 1,
            IsActive = true
        });
        await context.SaveChangesAsync();

        // Reserve 15 numbers concurrently across threads
        var tasks = Enumerable.Range(0, 15)
            .Select(_ => service.ReserveNextDocumentNumberAsync(1, null, "SalesInvoice"))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(15, results.Distinct().Count());
        Assert.DoesNotContain("INV-000003", results);
    }

    [Fact]
    public async Task SalesInvoice_EnforcesInventoryPricingGstAndCustomerSettings()
    {
        var (context, companyContext, settingsService) = CreateTestEnvironment();
        await settingsService.EnsureDefaultSettingsForCompanyAsync(1);

        context.Customers.Add(new Customer
        {
            Id = 1,
            CompanyId = 1,
            CustomerCode = "CUST-01",
            CustomerName = "Test Buyer",
            MobileNumber = "", // Missing phone
            State = "Tamil Nadu",
            CreditLimit = 1000m,
            IsActive = true
        });
        context.Products.Add(new Product
        {
            Id = 1,
            CompanyId = 1,
            ProductCode = "P-001",
            ProductName = "Power Drill",
            PurchasePrice = 500m,
            SalesPrice = 800m,
            MRP = 900m,
            CurrentStock = 5m,
            GSTPercentage = 18m,
            IsActive = true
        });
        context.AccountGroups.Add(new AccountGroup { Id = 1, CompanyId = 1, GroupName = "Sundry Debtors", GroupType = "Asset", IsActive = true });
        context.AccountGroups.Add(new AccountGroup { Id = 2, CompanyId = 1, GroupName = "Sales Accounts", GroupType = "Income", IsActive = true });
        await context.SaveChangesAsync();

        var salesService = new SalesService(context, settingsService, companyContext);

        // 1. Negative stock blocked (stock = 5, requesting 10)
        var exStock = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T1",
            CustomerId = 1,
            WithGST = false,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 10, Rate = 800m } }
        }));
        Assert.Contains("Insufficient stock", exStock.Message);

        // 2. MRP cap blocked (MRP = 900, Rate = 1000)
        var exMrp = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T2",
            CustomerId = 1,
            WithGST = false,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 1, Rate = 1000m } }
        }));
        Assert.Contains("exceeds MRP", exMrp.Message);

        // 3. Sell below cost blocked (PurchasePrice = 500, Rate = 400)
        var exCost = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T3",
            CustomerId = 1,
            WithGST = false,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 1, Rate = 400m } }
        }));
        Assert.Contains("below purchase cost", exCost.Message);

        // 4. Credit Limit Strict Block & RequireCustomerPhone
        var sModel = await settingsService.GetMasterSettingsAsync(1);
        sModel.CustomerSupplier.CreditLimitEnforcement = "Strict Block";
        sModel.CustomerSupplier.RequireCustomerPhone = true;
        await settingsService.SaveMasterSettingsAsync(sModel, "u1", "Admin", null, null);

        var exPhone = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T4",
            CustomerId = 1,
            WithGST = false,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 2, Rate = 800m } }
        }));
        Assert.Contains("phone number", exPhone.Message);

        // Fix customer phone, now Credit Limit (1000) blocks 1600 invoice
        var cust = await context.Customers.FindAsync(1);
        cust!.MobileNumber = "9876543210";
        await context.SaveChangesAsync();

        var exCredit = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T5",
            CustomerId = 1,
            WithGST = false,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 2, Rate = 800m } }
        }));
        Assert.Contains("credit limit", exCredit.Message);

        // 5. Valid invoice saves, and duplicate InvoiceNumber is rejected
        var validInv = await salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T6",
            CustomerId = 1,
            WithGST = true,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 1, Rate = 800m } }
        });
        Assert.Equal("INV-T6", validInv.InvoiceNumber);

        var exDup = await Assert.ThrowsAsync<InvalidOperationException>(() => salesService.SaveInvoiceAsync(new SalesInvoice
        {
            CompanyId = 1,
            InvoiceNumber = "INV-T6",
            CustomerId = 1,
            WithGST = false,
            Items = new List<SalesInvoiceItem> { new() { ProductId = 1, Quantity = 1, Rate = 800m } }
        }));
        Assert.Contains("Duplicate document numbers", exDup.Message);
    }

    [Fact]
    public async Task MasterService_EnforcesBarcodeAndMobileSettings()
    {
        var (context, companyContext, settingsService) = CreateTestEnvironment();
        await settingsService.EnsureDefaultSettingsForCompanyAsync(1);

        var masterService = new MasterService(
            context,
            Mock.Of<IPdfProductParserService>(),
            companyContext,
            Mock.Of<IAuditService>(),
            settingsService);

        // Auto-generates barcode when blank using BarcodePrefix ("PRD")
        var prod1 = await masterService.SaveProductAsync(new Product
        {
            CompanyId = 1,
            ProductCode = "DRILL-1",
            ProductName = "Drill One",
            SalesPrice = 100m
        });
        Assert.Equal("PRDDRILL1", prod1.Barcode);

        // Rejects duplicate barcode when AllowDuplicateBarcodes = false
        var exBarcode = await Assert.ThrowsAsync<InvalidOperationException>(() => masterService.SaveProductAsync(new Product
        {
            CompanyId = 1,
            ProductCode = "DRILL-2",
            ProductName = "Drill Two",
            Barcode = "PRDDRILL1",
            SalesPrice = 100m
        }));
        Assert.Contains("Duplicate Barcodes are disabled", exBarcode.Message);

        // Rejects duplicate customer mobile when AllowDuplicateCustomerMobile = false
        await masterService.SaveCustomerAsync(new Customer
        {
            CompanyId = 1,
            CustomerCode = "C-001",
            CustomerName = "Customer One",
            MobileNumber = "9998887776"
        });
        var exMobile = await Assert.ThrowsAsync<InvalidOperationException>(() => masterService.SaveCustomerAsync(new Customer
        {
            CompanyId = 1,
            CustomerCode = "C-002",
            CustomerName = "Customer Two",
            MobileNumber = "9998887776"
        }));
        Assert.Contains("already assigned to another customer", exMobile.Message);
    }

    [Fact]
    public async Task SettingsController_EnforcesRoleBasedAccessAndTenantIsolation()
    {
        var (context, companyContext, settingsService) = CreateTestEnvironment();
        await settingsService.EnsureDefaultSettingsForCompanyAsync(1);
        await settingsService.EnsureDefaultSettingsForCompanyAsync(2);

        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        var userStore = new Mock<IUserStore<AppUser>>();
        var userMgr = new Mock<UserManager<AppUser>>(userStore.Object, null!, null!, null!, null!, null!, null!, null!, null!);
        var roleStore = new Mock<IRoleStore<IdentityRole>>();
        var roleMgr = new Mock<RoleManager<IdentityRole>>(roleStore.Object, null!, null!, null!, null!);

        var controller = new SettingsController(
            userMgr.Object,
            roleMgr.Object,
            Mock.Of<IMasterService>(),
            Mock.Of<IWebHostEnvironment>(),
            context,
            companyContext,
            Mock.Of<ILoginHistoryService>(),
            settingsService,
            Mock.Of<IAuditService>());

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "comp1admin"),
            new Claim(ClaimTypes.Role, "Company Admin")
        }, "TestAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        // 1. Company Admin cannot open System Scope
        var sysResult = await controller.MasterSettings(scopeMode: "System");
        Assert.IsType<ForbidResult>(sysResult);

        // 2. Company Admin cannot save settings for Company 2
        var modelComp2 = await settingsService.GetMasterSettingsAsync(2);
        var saveComp2Result = await controller.SaveMasterSettings(modelComp2) as ObjectResult;
        Assert.NotNull(saveComp2Result);
        Assert.Equal(403, saveComp2Result.StatusCode);
    }

    [Fact]
    public async Task SalesController_DeleteInvoice_RespectsInvoiceDeletionPermissionSetting()
    {
        var (_, companyContext, settingsService) = CreateTestEnvironment();
        await settingsService.EnsureDefaultSettingsForCompanyAsync(1);
        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        var salesMock = new Mock<ISalesService>();
        salesMock.Setup(s => s.DeleteInvoiceAsync(It.IsAny<int>())).ReturnsAsync((true, "Deleted"));

        var controller = new SalesController(salesMock.Object, Mock.Of<IMasterService>(), settingsService, companyContext);
        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "comp1admin"),
            new Claim(ClaimTypes.Role, "Company Admin")
        }, "TestAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        // Default is "Only Super Admin" -> Company Admin should be blocked
        var res1 = await controller.DeleteInvoice(1) as JsonResult;
        Assert.NotNull(res1);
        var api1 = res1.Value as ApiResponse;
        Assert.NotNull(api1);
        Assert.False(api1.Success);
        Assert.Contains("Only Super Admin", api1.Message);

        // Update setting to "Admin and Manager" -> Company Admin should be permitted
        var sModel = await settingsService.GetMasterSettingsAsync(1);
        sModel.SecurityApproval.InvoiceDeletionPermission = "Admin and Manager";
        await settingsService.SaveMasterSettingsAsync(sModel, "super", "SuperAdmin", null, null);

        var res2 = await controller.DeleteInvoice(1) as JsonResult;
        Assert.NotNull(res2);
        var api2 = res2.Value as ApiResponse;
        Assert.NotNull(api2);
        Assert.True(api2.Success);
    }

    [Fact]
    public async Task MultilineTextareas_WithCrLfLineEndings_DoNotCreateSpuriousAuditLogs()
    {
        var (context, _, settingsService) = CreateTestEnvironment();
        await settingsService.EnsureDefaultSettingsForCompanyAsync(1);

        var model = await settingsService.GetMasterSettingsAsync(1);
        model.InvoicePrinting.TermsAndConditions = (model.InvoicePrinting.TermsAndConditions ?? "").Replace("\n", "\r\n");
        model.InvoicePrinting.BillFooterNote = "Line1\nLine2";
        var firstSave = await settingsService.SaveMasterSettingsWithValidationAsync(model, "u1", "Admin", null, null);
        Assert.True(firstSave.Success);
        // Only BillFooterNote changed; TermsAndConditions with \r\n should NOT emit a diff
        Assert.Equal(1, firstSave.ChangedCount);

        var secondModel = await settingsService.GetMasterSettingsAsync(1);
        secondModel.InvoicePrinting.TermsAndConditions = (secondModel.InvoicePrinting.TermsAndConditions ?? "").Replace("\n", "\r\n");
        secondModel.InvoicePrinting.BillFooterNote = "Line1\r\nLine2";
        var secondSave = await settingsService.SaveMasterSettingsWithValidationAsync(secondModel, "u1", "Admin", null, null);
        Assert.True(secondSave.Success);
        Assert.Equal(0, secondSave.ChangedCount);
    }
}
