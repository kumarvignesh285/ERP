using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using ERP.Controllers;
using ERP.Data;
using ERP.Filters;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;

namespace ERP.Tests;

public class MultiTenantDataIsolationTests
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

    private (AppDbContext Context, DbContextOptions<AppDbContext> Options) CreateSeededDatabase(ICompanyContext companyContext)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        // Seed with Super Admin context (bypasses tenant filter during seed)
        var superAdminContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 0 };
        using (var seedContext = new AppDbContext(options, superAdminContext))
        {
            // Companies
            seedContext.Companies.Add(new Company { Id = 1, CompanyName = "Company Alpha", CompanyCode = "COMP_A", IsActive = true });
            seedContext.Companies.Add(new Company { Id = 2, CompanyName = "Company Beta", CompanyCode = "COMP_B", IsActive = true });

            // Products
            seedContext.Products.Add(new Product { Id = 1, CompanyId = 1, ProductName = "Product A1", ProductCode = "PRD-A1", SalesPrice = 100, CurrentStock = 50, IsActive = true });
            seedContext.Products.Add(new Product { Id = 2, CompanyId = 2, ProductName = "Product B1", ProductCode = "PRD-B1", SalesPrice = 200, CurrentStock = 30, IsActive = true });

            // Customers
            seedContext.Customers.Add(new Customer { Id = 1, CompanyId = 1, CustomerName = "Customer Alpha", CustomerCode = "CUST-A", IsActive = true });
            seedContext.Customers.Add(new Customer { Id = 2, CompanyId = 2, CustomerName = "Customer Beta", CustomerCode = "CUST-B", IsActive = true });

            // Invoices & Items
            var inv1 = new SalesInvoice { Id = 1, CompanyId = 1, InvoiceNumber = "INV-A-001", InvoiceDate = DateTime.UtcNow, GrandTotal = 500, IsActive = true };
            inv1.Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { Id = 1, SalesInvoiceId = 1, ProductId = 1, Quantity = 5, Rate = 100, Amount = 500, SalesInvoice = inv1 }
            };
            seedContext.SalesInvoices.Add(inv1);

            var inv2 = new SalesInvoice { Id = 2, CompanyId = 2, InvoiceNumber = "INV-B-001", InvoiceDate = DateTime.UtcNow, GrandTotal = 600, IsActive = true };
            inv2.Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { Id = 2, SalesInvoiceId = 2, ProductId = 2, Quantity = 3, Rate = 200, Amount = 600, SalesInvoice = inv2 }
            };
            seedContext.SalesInvoices.Add(inv2);

            // Vouchers
            var v1 = new Voucher { Id = 1, CompanyId = 1, VoucherNumber = "V-A-001", VoucherType = "Receipt", TotalAmount = 500, IsActive = true };
            seedContext.Vouchers.Add(v1);

            var v2 = new Voucher { Id = 2, CompanyId = 2, VoucherNumber = "V-B-001", VoucherType = "Receipt", TotalAmount = 600, IsActive = true };
            seedContext.Vouchers.Add(v2);

            // Audit Logs
            seedContext.AuditLogs.Add(new AuditLog { Id = 1, CompanyId = 1, Action = "CREATE", Module = "Products", EntityName = "Product", Description = "Product A1 created", Timestamp = DateTime.UtcNow });
            seedContext.AuditLogs.Add(new AuditLog { Id = 2, CompanyId = 2, Action = "CREATE", Module = "Products", EntityName = "Product", Description = "Product B1 created", Timestamp = DateTime.UtcNow });

            seedContext.SaveChanges();
        }

        return (new AppDbContext(options, companyContext), options);
    }

    private ClaimsPrincipal CreateClaimsPrincipal(string username, string role, int companyId)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.NameIdentifier, username),
            new Claim(ClaimTypes.Role, role),
            new Claim("CompanyId", companyId.ToString()),
            new Claim("CompanyCode", companyId == 1 ? "COMP_A" : "COMP_B")
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    [Fact]
    public async Task CompanyA_Accessing_CompanyB_Records_IsBlockedByGlobalQueryFilter()
    {
        // Arrange: Company A context (CompanyId = 1)
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (db, _) = CreateSeededDatabase(contextA);

        // Act
        var products = await db.Products.ToListAsync();
        var customers = await db.Customers.ToListAsync();
        var invoices = await db.SalesInvoices.ToListAsync();
        var companies = await db.Companies.ToListAsync();

        // Assert: Company A must ONLY see Company 1 records
        Assert.Single(products);
        Assert.Equal("Product A1", products[0].ProductName);

        Assert.Single(customers);
        Assert.Equal("Customer Alpha", customers[0].CustomerName);

        Assert.Single(invoices);
        Assert.Equal("INV-A-001", invoices[0].InvoiceNumber);

        Assert.Single(companies);
        Assert.Equal(1, companies[0].Id);
    }

    [Fact]
    public async Task CompanyA_ChildLineItems_AreFilteredByParentNavigation()
    {
        // Arrange: Company A context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (db, _) = CreateSeededDatabase(contextA);

        // Act: Query child table directly
        var invoiceItems = await db.SalesInvoiceItems.ToListAsync();

        // Assert: Line items belonging to Company B must be omitted
        Assert.Single(invoiceItems);
        Assert.Equal(1, invoiceItems[0].SalesInvoiceId);
    }

    [Fact]
    public async Task CompanyA_DirectIdLookup_ForCompanyBRecord_ReturnsNull()
    {
        // Arrange: Company A context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (db, _) = CreateSeededDatabase(contextA);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterService = new MasterService(db, mockParser.Object, contextA, mockAudit.Object);
        var salesService = new SalesService(db);
        var accountingService = new AccountingService(db);

        // Act: Try accessing Company B's records by ID (ID = 2)
        var productB = await masterService.GetProductByIdAsync(2);
        var customerB = await masterService.GetCustomerByIdAsync(2);
        var invoiceB = await salesService.GetInvoiceByIdAsync(2);
        var voucherB = await accountingService.GetVoucherByIdAsync(2);

        // Assert: All lookups must return null under Company A context
        Assert.Null(productB);
        Assert.Null(customerB);
        Assert.Null(invoiceB);
        Assert.Null(voucherB);
    }

    [Fact]
    public async Task CompanyA_Updating_CompanyB_Product_ThrowsUnauthorizedAccessException()
    {
        // Arrange: Company A context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (db, _) = CreateSeededDatabase(contextA);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterService = new MasterService(db, mockParser.Object, contextA, mockAudit.Object);

        // Act & Assert: Company A attempts to update Product 2 (belonging to Company B)
        var maliciousPayload = new Product
        {
            Id = 2,
            ProductCode = "PRD-B1",
            ProductName = "Hacked Product B",
            CompanyId = 1 // Attacker attempts to hijack or overwrite
        };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await masterService.SaveProductAsync(maliciousPayload);
        });
    }

    [Fact]
    public async Task CompanyA_Updating_CompanyB_Invoice_ThrowsUnauthorizedAccessException()
    {
        // Arrange: Company A context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (db, _) = CreateSeededDatabase(contextA);

        var salesService = new SalesService(db);

        // Act & Assert: Attempting to update Invoice 2 (belonging to Company B)
        var maliciousInvoice = new SalesInvoice
        {
            Id = 2,
            InvoiceNumber = "INV-B-001",
            CustomerId = 1,
            InvoiceDate = DateTime.UtcNow,
            GrandTotal = 9999,
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = 1, Quantity = 1, Rate = 9999, Amount = 9999 }
            }
        };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await salesService.SaveInvoiceAsync(maliciousInvoice);
        });
    }

    [Fact]
    public async Task CompanyA_Deleting_CompanyB_Record_FailsWithoutAffectingCompanyB()
    {
        // Arrange: Company A context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (dbA, options) = CreateSeededDatabase(contextA);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterServiceA = new MasterService(dbA, mockParser.Object, contextA, mockAudit.Object);
        var salesServiceA = new SalesService(dbA);

        // Act: Attempt to delete Company B records
        var (prodDelSuccess, _) = await masterServiceA.DeleteProductAsync(2);
        var (invDelSuccess, _) = await salesServiceA.DeleteInvoiceAsync(2);

        // Assert: Operations must return false
        Assert.False(prodDelSuccess);
        Assert.False(invDelSuccess);

        // Verify with Super Admin that Company B records are completely untouched
        var superAdminContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 0 };
        using var verifyDb = new AppDbContext(options, superAdminContext);
        var productB = await verifyDb.Products.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == 2);
        var invoiceB = await verifyDb.SalesInvoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == 2);

        Assert.NotNull(productB);
        Assert.True(productB.IsActive);
        Assert.NotNull(invoiceB);
        Assert.True(invoiceB.IsActive);
    }

    [Fact]
    public async Task CrossCompany_CompanyProfileUpdate_IsRejected()
    {
        // Arrange: Company A context (Id = 1)
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (dbA, _) = CreateSeededDatabase(contextA);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterServiceA = new MasterService(dbA, mockParser.Object, contextA, mockAudit.Object);

        // Act & Assert 1: Service-layer check
        var maliciousCompanyUpdate = new Company
        {
            Id = 2, // Trying to update Company B
            CompanyName = "Overwritten Beta Corp",
            CompanyCode = "COMP_B"
        };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await masterServiceA.SaveCompanyAsync(maliciousCompanyUpdate);
        });

        // Act & Assert 2: Controller-layer check in MastersController
        var mastersController = new MastersController(masterServiceA, contextA);
        var claimsUser = CreateClaimsPrincipal("user_a", "Admin", 1);
        var httpContext = new DefaultHttpContext { User = claimsUser };
        mastersController.ControllerContext = new ControllerContext { HttpContext = httpContext };
        mastersController.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(httpContext, Mock.Of<Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider>());

        var result = await mastersController.SaveCompany(maliciousCompanyUpdate);
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task NonSuperAdmin_CannotCreate_NewCompany()
    {
        // Arrange: Regular tenant context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (dbA, _) = CreateSeededDatabase(contextA);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterServiceA = new MasterService(dbA, mockParser.Object, contextA, mockAudit.Object);

        var newCompany = new Company
        {
            Id = 0,
            CompanyName = "Rogue Company",
            CompanyCode = "ROGUE"
        };

        // Act & Assert: Must throw UnauthorizedAccessException
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await masterServiceA.SaveCompanyAsync(newCompany);
        });
    }

    [Fact]
    public async Task ClearAllProductData_ByNonSuperAdmin_ThrowsUnauthorizedAccessException()
    {
        // Arrange: Company Admin (not Super Admin)
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (dbA, _) = CreateSeededDatabase(contextA);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterServiceA = new MasterService(dbA, mockParser.Object, contextA, mockAudit.Object);

        // Act & Assert: ClearAllProductDataAsync must throw
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await masterServiceA.ClearAllProductDataAsync();
        });
    }

    [Fact]
    public async Task ClearAllProductData_BySuperAdmin_OnlyClearsTargetCompany_PreservesOtherTenants()
    {
        // Arrange: Super Admin context targeting Company 1
        var superAdminContext = new TestCompanyContext { IsSuperAdmin = true, CurrentCompanyId = 1 };
        var (db, options) = CreateSeededDatabase(superAdminContext);

        var mockAudit = new Mock<IAuditService>();
        var mockParser = new Mock<IPdfProductParserService>();
        var masterService = new MasterService(db, mockParser.Object, superAdminContext, mockAudit.Object);

        // Act: Super Admin clears product data for Company 1
        await masterService.ClearAllProductDataAsync();

        // Assert: Verify Company 1 products & invoice lines are cleared
        var comp1Products = await db.Products.IgnoreQueryFilters().Where(p => p.CompanyId == 1).ToListAsync();
        Assert.Empty(comp1Products);

        // Assert: Verify Company 2 products & invoice lines are 100% PRESERVED
        var comp2Products = await db.Products.IgnoreQueryFilters().Where(p => p.CompanyId == 2).ToListAsync();
        Assert.Single(comp2Products);
        Assert.Equal("Product B1", comp2Products[0].ProductName);

        var comp2Invoices = await db.SalesInvoices.IgnoreQueryFilters().Include(i => i.Items).Where(i => i.CompanyId == 2).ToListAsync();
        Assert.Single(comp2Invoices);
        Assert.Single(comp2Invoices[0].Items);
        Assert.Equal(600, comp2Invoices[0].GrandTotal);
    }

    [Fact]
    public async Task AuditLog_GetAuditLogsAsync_StrictlyIsolates_ToCallerCompany()
    {
        // Arrange: Company A context
        var contextA = new TestCompanyContext { CurrentCompanyId = 1, IsSuperAdmin = false };
        var (dbA, _) = CreateSeededDatabase(contextA);

        var mockHttp = new Mock<IHttpContextAccessor>();
        var auditServiceA = new AuditService(dbA, mockHttp.Object, contextA, null!, NullLogger<AuditService>.Instance);

        var userA = CreateClaimsPrincipal("user_a", "CompanyAdmin", 1);

        // Act: Company A requests audit logs
        var (items, totalCount, _) = await auditServiceA.GetAuditLogsAsync(new AuditLogFilterViewModel(), userA);

        // Assert: Only Company A logs returned (Company B logs excluded)
        Assert.Single(items);
        Assert.Equal(1, items[0].CompanyId);
        Assert.Equal("Product A1 created", items[0].Description);
    }

    [Fact]
    public void PermissionFilter_ClassifiesClearAsDelete_AndBulkAsEdit()
    {
        // Test reflection on private ResolveAction method in PermissionFilter
        var mockPermService = new Mock<IPermissionService>();
        var filter = new PermissionFilter(mockPermService.Object, "TestScreen", "View");

        var method = typeof(PermissionFilter).GetMethod("ResolveAction", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        // Act & Assert
        Assert.Equal("delete", method.Invoke(filter, new object[] { "ClearAllProductData", "view" }));
        Assert.Equal("delete", method.Invoke(filter, new object[] { "PurgeHistoricalLogs", "view" }));
        Assert.Equal("delete", method.Invoke(filter, new object[] { "WipeCatalog", "view" }));
        Assert.Equal("delete", method.Invoke(filter, new object[] { "DeleteProduct", "view" }));

        Assert.Equal("edit", method.Invoke(filter, new object[] { "BulkUploadProducts", "view" }));
        Assert.Equal("edit", method.Invoke(filter, new object[] { "CommitImport", "view" }));
        Assert.Equal("edit", method.Invoke(filter, new object[] { "UploadDocument", "view" }));
        Assert.Equal("edit", method.Invoke(filter, new object[] { "SaveProduct", "view" }));
    }

    [Fact]
    public void AuditController_IsProtectedByAuthorizedAdminRoles()
    {
        var type = typeof(AuditController);
        var authAttributes = type.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .ToList();

        Assert.NotEmpty(authAttributes);
        var roles = authAttributes.First().Roles;
        Assert.Contains("Super Admin", roles);
        Assert.Contains("Admin", roles);
        Assert.Contains("CompanyAdmin", roles);
    }
}
