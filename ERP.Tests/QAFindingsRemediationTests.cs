using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using ERP.Controllers;
using ERP.Data;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;

namespace ERP.Tests;

public class QAFindingsRemediationTests
{
    private class TestCompanyContext : ICompanyContext
    {
        public int? CurrentCompanyId { get; set; } = 1;
        public string? CurrentCompanyCode { get; set; } = "TES";
        public string? CurrentCompanyName { get; set; } = "Test Company";
        public int? CompanyId => CurrentCompanyId;
        public string? CompanyCode => CurrentCompanyCode;
        public string? CompanyName => CurrentCompanyName;
        public bool HasActiveCompany => true;
        public bool HasCompanyContext => true;
        public bool IsSuperAdmin { get; set; } = true;
        public bool IsAuthenticated => true;
        public void SetCompanyOverride(int? companyId, string? companyCode, string? companyName) { }
    }

    private (AppDbContext Context, MasterService MasterService) CreateTestContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var companyContext = new TestCompanyContext();
        var context = new AppDbContext(options, companyContext);

        context.Companies.Add(new Company
        {
            Id = 1,
            CompanyCode = "TES",
            CompanyName = "Test Company",
            State = "Tamil Nadu",
            GSTNumber = "33AAAAA0000A1Z5",
            IsActive = true
        });
        context.SaveChanges();

        var masterService = new MasterService(
            context,
            Mock.Of<IPdfProductParserService>(),
            companyContext,
            Mock.Of<IAuditService>());
        return (context, masterService);
    }

    private MastersController CreateMastersController(MasterService masterService, AppDbContext context)
    {
        var companyContext = new TestCompanyContext();
        var controller = new MastersController(masterService, companyContext);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "admin@smarterp.com"),
            new Claim(ClaimTypes.Role, "Super Admin")
        }, "TestAuth"));
        httpContext.User = user;

        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>());
        return controller;
    }

    [Fact]
    public async Task QA001_QA005_SaveCustomer_WithFormPrefix_SavesSuccessfully()
    {
        var (context, masterService) = CreateTestContext();
        var controller = CreateMastersController(masterService, context);

        // When UI posts Form.*, 'form' is populated and 'model' is empty
        var populatedForm = new CustomerInputModel
        {
            Id = 0,
            CustomerCode = "CUST-QA-001",
            CustomerName = "QA Test Customer",
            ContactPerson = "John QA",
            MobileNumber = "9876543210",
            Email = "qa.customer@example.com",
            State = "Tamil Nadu",
            CreditLimit = 50000,
            IsActive = true
        };
        var emptyModel = new CustomerInputModel(); // model param arrives empty

        var result = await controller.SaveCustomer(form: populatedForm, model: emptyModel) as JsonResult;

        Assert.NotNull(result);
        var response = result.Value as ApiResponse;
        Assert.NotNull(response);
        Assert.True(response.Success, response.Message);

        var savedInDb = await context.Customers.FirstOrDefaultAsync(c => c.CustomerCode == "CUST-QA-001");
        Assert.NotNull(savedInDb);
        Assert.Equal("QA Test Customer", savedInDb.CustomerName);
    }

    [Fact]
    public async Task QA001_QA005_SaveCategory_WithFormPrefix_SavesSuccessfully()
    {
        var (context, masterService) = CreateTestContext();
        var controller = CreateMastersController(masterService, context);

        var populatedForm = new CategoryInputModel
        {
            Id = 0,
            CategoryName = "QA Hardware Category",
            Description = "QA Test Description"
        };
        var emptyModel = new CategoryInputModel();

        var result = await controller.SaveCategory(form: populatedForm, model: emptyModel, legacyCategory: null) as JsonResult;

        Assert.NotNull(result);
        var response = result.Value as ApiResponse;
        Assert.NotNull(response);
        Assert.True(response.Success, response.Message);

        var saved = await context.Categories.FirstOrDefaultAsync(c => c.CategoryName == "QA Hardware Category");
        Assert.NotNull(saved);
    }

    [Fact]
    public async Task QA001_QA005_SaveProduct_WithFormPrefix_SavesSuccessfully()
    {
        var (context, masterService) = CreateTestContext();
        var controller = CreateMastersController(masterService, context);

        var cat = new Category { Id = 1, CompanyId = 1, CategoryName = "Electronics" };
        var unit = new Unit { Id = 1, CompanyId = 1, UnitName = "Pieces", UnitSymbol = "PCS" };
        context.Categories.Add(cat);
        context.Units.Add(unit);
        context.SaveChanges();

        var populatedForm = new ProductInputModel
        {
            Id = 0,
            ProductCode = "PROD-QA-001",
            ProductName = "QA Gaming Mouse",
            CategoryId = 1,
            UnitId = 1,
            PurchasePrice = 500,
            SalesPrice = 800,
            GSTPercentage = 18,
            IsActive = true
        };
        var emptyModel = new ProductInputModel();

        var result = await controller.SaveProduct(form: populatedForm, model: emptyModel, pdfDocument: null) as JsonResult;

        Assert.NotNull(result);
        var response = result.Value as ApiResponse;
        Assert.NotNull(response);
        Assert.True(response.Success, response.Message);

        var saved = await context.Products.FirstOrDefaultAsync(p => p.ProductCode == "PROD-QA-001");
        Assert.NotNull(saved);
        Assert.Equal("QA Gaming Mouse", saved.ProductName);
    }

    [Fact]
    public void QA003_GoodsReceiptNote_WarehouseId_PropertyAndNavigationExists()
    {
        var grn = new GoodsReceiptNote
        {
            CompanyId = 1,
            GRNNumber = "GRN-001",
            WarehouseId = 5,
            Warehouse = new Warehouse { Id = 5, WarehouseName = "Main WH" }
        };

        Assert.Equal(5, grn.WarehouseId);
        Assert.NotNull(grn.Warehouse);
        Assert.Equal("Main WH", grn.Warehouse.WarehouseName);
    }

    [Fact]
    public void QA004_Lead_AssignedToEmployeeId_PropertyAndNavigationExists()
    {
        var lead = new Lead
        {
            CompanyId = 1,
            LeadName = "Prospect Acme",
            AssignedToEmployeeId = 12,
            AssignedToEmployee = new Employee { Id = 12, EmployeeName = "Alice Sales" }
        };

        Assert.Equal(12, lead.AssignedToEmployeeId);
        Assert.NotNull(lead.AssignedToEmployee);
        Assert.Equal("Alice Sales", lead.AssignedToEmployee.EmployeeName);
    }

    [Fact]
    public async Task QA015_PurchaseUpload_BlocksExecutableBinaries()
    {
        var purchaseServiceMock = new Mock<IPurchaseService>();
        var masterServiceMock = new Mock<IMasterService>();
        var controller = new PurchaseController(purchaseServiceMock.Object, masterServiceMock.Object);

        // Simulate an MZ executable disguised as .png
        var exeFileMock = new Mock<IFormFile>();
        var exeStream = new MemoryStream(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }); // MZ header
        exeFileMock.Setup(f => f.OpenReadStream()).Returns(exeStream);
        exeFileMock.Setup(f => f.FileName).Returns("malicious.png");
        exeFileMock.Setup(f => f.Length).Returns(exeStream.Length);
        exeFileMock.Setup(f => f.ContentType).Returns("image/png");

        var result = await controller.UploadDocument(exeFileMock.Object) as JsonResult;

        Assert.NotNull(result);
        var response = result.Value as ApiResponse;
        Assert.NotNull(response);
        Assert.False(response.Success);
        Assert.Contains("forbidden", response.Message, StringComparison.OrdinalIgnoreCase);
    }
}
