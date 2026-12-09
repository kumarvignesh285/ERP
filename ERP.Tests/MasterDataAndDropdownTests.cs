using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ERP.Data;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;
using ERP.Services;
using ERP.ViewModels;

namespace ERP.Tests;

public class MasterDataAndDropdownTests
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
            GSTNumber = "33AAAAA1111A1Z1",
            State = "Tamil Nadu",
            City = "Chennai",
            IsActive = true
        });

        // Seed Company Beta (Karnataka - State code 29)
        context.Companies.Add(new Company
        {
            Id = 2,
            CompanyName = "VMR Beta Tech",
            CompanyCode = "COMP_B",
            GSTNumber = "29BBBBB2222B2Z2",
            State = "Karnataka",
            City = "Bengaluru",
            IsActive = true
        });

        // Seed Warehouses
        context.Warehouses.AddRange(
            new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "WH-01", WarehouseName = "Alpha Central Warehouse", IsActive = true },
            new Warehouse { Id = 2, CompanyId = 1, WarehouseCode = "WH-02", WarehouseName = "Alpha Secondary Warehouse", IsActive = true },
            new Warehouse { Id = 3, CompanyId = 2, WarehouseCode = "WH-B1", WarehouseName = "Beta Warehouse", IsActive = true }
        );

        // Seed Taxes
        context.Taxes.AddRange(
            new Tax { Id = 1, CompanyId = 1, TaxName = "GST 5%", TaxPercentage = 5.0m, CGSTPercentage = 2.5m, SGSTPercentage = 2.5m, IGSTPercentage = 5.0m, IsActive = true },
            new Tax { Id = 2, CompanyId = 1, TaxName = "GST 12%", TaxPercentage = 12.0m, CGSTPercentage = 6.0m, SGSTPercentage = 6.0m, IGSTPercentage = 12.0m, IsActive = true },
            new Tax { Id = 3, CompanyId = 1, TaxName = "GST 18%", TaxPercentage = 18.0m, CGSTPercentage = 9.0m, SGSTPercentage = 9.0m, IGSTPercentage = 18.0m, IsActive = true },
            new Tax { Id = 4, CompanyId = 1, TaxName = "GST 28%", TaxPercentage = 28.0m, CGSTPercentage = 14.0m, SGSTPercentage = 14.0m, IGSTPercentage = 28.0m, IsActive = true }
        );

        // Seed Account Groups & Ledgers
        var cashBankGroup = new AccountGroup { Id = 1, CompanyId = 1, GroupName = "Cash and Bank Accounts", GroupType = "Asset", IsActive = true };
        var sundryDebtorsGroup = new AccountGroup { Id = 2, CompanyId = 1, GroupName = "Sundry Debtors", GroupType = "Asset", IsActive = true };
        var salesGroup = new AccountGroup { Id = 3, CompanyId = 1, GroupName = "Sales Accounts", GroupType = "Income", IsActive = true };
        context.AccountGroups.AddRange(cashBankGroup, sundryDebtorsGroup, salesGroup);

        context.Ledgers.AddRange(
            new Ledger { Id = 1, CompanyId = 1, LedgerCode = "LED-CASH", LedgerName = "Cash in Hand", AccountGroupId = 1, BalanceType = "Debit", OpeningBalance = 50000m, IsActive = true },
            new Ledger { Id = 2, CompanyId = 1, LedgerCode = "LED-HDFC", LedgerName = "HDFC Bank A/c", AccountGroupId = 1, BalanceType = "Debit", OpeningBalance = 200000m, IsActive = true },
            new Ledger { Id = 3, CompanyId = 1, LedgerCode = "LED-CUST", LedgerName = "Customer ABC", AccountGroupId = 2, BalanceType = "Debit", OpeningBalance = 0m, IsActive = true },
            new Ledger { Id = 4, CompanyId = 1, LedgerCode = "LED-SALES", LedgerName = "General Sales", AccountGroupId = 3, BalanceType = "Credit", OpeningBalance = 0m, IsActive = true }
        );

        // Seed Units
        context.Units.Add(new Unit { Id = 1, CompanyId = 1, UnitName = "Pieces", UnitSymbol = "Pcs", IsActive = true });

        context.SaveChanges();
        companyContext.IsSuperAdmin = false;
        companyContext.CurrentCompanyId = 1;

        return (context, companyContext);
    }

    private MasterService CreateMasterService(AppDbContext context, TestCompanyContext companyContext)
    {
        var pdfParserMock = new Moq.Mock<IPdfProductParserService>();
        var auditServiceMock = new Moq.Mock<IAuditService>();
        return new MasterService(context, pdfParserMock.Object, companyContext, auditServiceMock.Object);
    }

    [Fact]
    public async Task Department_CRUD_AndTenantIsolation_WorksCorrectly()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        // 1. Create Department in Company 1
        var dept = new Department
        {
            DepartmentCode = "SALES",
            DepartmentName = "Sales & Marketing",
            Description = "Corporate sales division"
        };
        var savedDept = await masterService.SaveDepartmentAsync(dept);
        Assert.True(savedDept.Id > 0);
        Assert.Equal(1, savedDept.CompanyId);

        // 2. Query in Company 1
        var depts = await masterService.GetDepartmentsAsync();
        Assert.Single(depts);
        Assert.Equal("Sales & Marketing", depts[0].DepartmentName);

        // 3. Switch to Company 2 -> should be isolated
        companyContext.CurrentCompanyId = 2;
        var deptsComp2 = await masterService.GetDepartmentsAsync();
        Assert.Empty(deptsComp2);

        // 4. Company 2 attempting to access Company 1's department by ID returns null
        var accessDeniedDept = await masterService.GetDepartmentByIdAsync(savedDept.Id);
        Assert.Null(accessDeniedDept);

        // 5. Switch back to Company 1 and delete
        companyContext.CurrentCompanyId = 1;
        var (deleted, _) = await masterService.DeleteDepartmentAsync(savedDept.Id);
        Assert.True(deleted);
        var remaining = await masterService.GetDepartmentsAsync();
        Assert.Empty(remaining);
    }

    [Fact]
    public async Task Designation_CRUD_AndTenantIsolation_WorksCorrectly()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        // 1. Create Designation in Company 1
        var desig = new Designation
        {
            DesignationCode = "MGR",
            DesignationName = "Area Sales Manager",
            Description = "Regional lead"
        };
        var savedDesig = await masterService.SaveDesignationAsync(desig);
        Assert.True(savedDesig.Id > 0);
        Assert.Equal(1, savedDesig.CompanyId);

        // 2. Query in Company 1
        var desigs = await masterService.GetDesignationsAsync();
        Assert.Single(desigs);
        Assert.Equal("Area Sales Manager", desigs[0].DesignationName);

        // 3. Switch to Company 2 -> isolated
        companyContext.CurrentCompanyId = 2;
        var desigsComp2 = await masterService.GetDesignationsAsync();
        Assert.Empty(desigsComp2);

        // 4. Switch back to Company 1 and delete
        companyContext.CurrentCompanyId = 1;
        var (deleted, _) = await masterService.DeleteDesignationAsync(savedDesig.Id);
        Assert.True(deleted);
        var remaining = await masterService.GetDesignationsAsync();
        Assert.Empty(remaining);
    }

    [Fact]
    public async Task Employee_DepartmentAndDesignation_DropdownAndTextSync()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        var dept = await masterService.SaveDepartmentAsync(new Department { DepartmentName = "Engineering" });
        var desig = await masterService.SaveDesignationAsync(new Designation { DesignationName = "Senior Architect" });

        // Create Employee referencing DepartmentId and DesignationId
        var emp = new Employee
        {
            EmployeeCode = "EMP001",
            EmployeeName = "Vignesh Kumar",
            DepartmentId = dept.Id,
            DesignationId = desig.Id,
            Mobile = "9876543210",
            Email = "vignesh@vmrqubrix.com"
        };
        var savedEmp = await masterService.SaveEmployeeAsync(emp);

        Assert.Equal(dept.Id, savedEmp.DepartmentId);
        Assert.Equal(desig.Id, savedEmp.DesignationId);
        // Verify text fields auto-synced
        Assert.Equal("Engineering", savedEmp.Department);
        Assert.Equal("Senior Architect", savedEmp.Designation);

        // Verify GetEmployeesAsync includes relations
        var employees = await masterService.GetEmployeesAsync();
        var retrieved = employees.First(e => e.Id == savedEmp.Id);
        Assert.NotNull(retrieved.DepartmentEntity);
        Assert.Equal("Engineering", retrieved.DepartmentEntity.DepartmentName);
        Assert.NotNull(retrieved.DesignationEntity);
        Assert.Equal("Senior Architect", retrieved.DesignationEntity.DesignationName);
    }

    [Fact]
    public async Task Product_TaxMasterReference_SyncsGSTPercentage()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        // 1. Create product referencing TaxId 2 (GST 12%)
        var product = new Product
        {
            ProductCode = "PRD-12",
            ProductName = "Precision Caliper",
            TaxId = 2, // 12%
            SalesPrice = 1000m,
            PurchasePrice = 800m
        };
        var saved = await masterService.SaveProductAsync(product);

        // Verify GST percentage was automatically synced to 12.00
        Assert.Equal(2, saved.TaxId);
        Assert.Equal(12.0m, saved.GSTPercentage);

        // 2. Change TaxId to 3 (GST 18%)
        saved.TaxId = 3;
        var updated = await masterService.SaveProductAsync(saved);
        Assert.Equal(3, updated.TaxId);
        Assert.Equal(18.0m, updated.GSTPercentage);
    }

    [Fact]
    public async Task Category_ParentHierarchy_AndSelfParentingRejection()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        // 1. Create Top-level Category
        var parentCat = await masterService.SaveCategoryAsync(new Category { CategoryName = "Industrial Tools" });
        Assert.True(parentCat.Id > 0);

        // 2. Create Child Category
        var childCat = await masterService.SaveCategoryAsync(new Category
        {
            CategoryName = "Pneumatic Tools",
            ParentCategoryId = parentCat.Id
        });
        Assert.Equal(parentCat.Id, childCat.ParentCategoryId);

        var list = await masterService.GetCategoriesAsync();
        var childFromDb = list.First(c => c.Id == childCat.Id);
        Assert.NotNull(childFromDb.ParentCategory);
        Assert.Equal("Industrial Tools", childFromDb.ParentCategory.CategoryName);

        // 3. Setting category as its own parent must throw InvalidOperationException
        childCat.ParentCategoryId = childCat.Id;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => masterService.SaveCategoryAsync(childCat));
        Assert.Contains("cannot be its own parent", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AccountGroup_ParentHierarchy_AndSelfParentingRejection()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        // 1. Create Primary Account Group
        var parentGroup = await masterService.SaveAccountGroupAsync(new AccountGroup
        {
            GroupName = "Current Assets",
            GroupType = "Asset"
        });

        // 2. Create Sub-Group
        var subGroup = await masterService.SaveAccountGroupAsync(new AccountGroup
        {
            GroupName = "Bank Balances",
            GroupType = "Asset",
            ParentGroupId = parentGroup.Id
        });
        Assert.Equal(parentGroup.Id, subGroup.ParentGroupId);

        var groups = await masterService.GetAccountGroupsAsync();
        var subFromDb = groups.First(g => g.Id == subGroup.Id);
        Assert.NotNull(subFromDb.ParentGroup);
        Assert.Equal("Current Assets", subFromDb.ParentGroup.GroupName);

        // 3. Setting group as its own parent must throw InvalidOperationException
        subGroup.ParentGroupId = subGroup.Id;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => masterService.SaveAccountGroupAsync(subGroup));
        Assert.Contains("cannot be its own parent", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ContraVoucher_StrictlyRestrictedToCashAndBankLedgers()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var accountingService = new AccountingService(context);

        // 1. Valid Contra Voucher: Cash (Ledger 1) -> Bank (Ledger 2)
        var validContra = new Voucher
        {
            VoucherNumber = "CNT-001",
            VoucherDate = DateTime.Today,
            VoucherType = "Contra",
            Narration = "Cash deposited into Bank",
            TotalAmount = 5000m,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = 2, DebitAmount = 5000m, CreditAmount = 0m, Particulars = "Deposit to HDFC" },
                new VoucherItem { LedgerId = 1, DebitAmount = 0m, CreditAmount = 5000m, Particulars = "Cash Out" }
            }
        };

        var saved = await accountingService.SaveVoucherAsync(validContra);
        Assert.True(saved.Id > 0);

        // 2. Invalid Contra Voucher: Involves Ledger 4 (Sales Accounts)
        var invalidContra = new Voucher
        {
            VoucherNumber = "CNT-002",
            VoucherDate = DateTime.Today,
            VoucherType = "Contra",
            Narration = "Invalid contra entry",
            TotalAmount = 2000m,
            Items = new List<VoucherItem>
            {
                new VoucherItem { LedgerId = 1, DebitAmount = 2000m, CreditAmount = 0m },
                new VoucherItem { LedgerId = 4, DebitAmount = 0m, CreditAmount = 2000m } // Sales account
            }
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => accountingService.SaveVoucherAsync(invalidContra));
        Assert.Contains("Cash and Bank accounts", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StockOpening_WarehouseAssignment_UpdatesStockAndTransaction()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var inventoryService = new InventoryService(context);

        // Create product
        var product = new Product
        {
            CompanyId = 1,
            ProductCode = "STK-OP-01",
            ProductName = "Cordless Impact Driver",
            WarehouseId = 1,
            CurrentStock = 0m,
            OpeningStock = 0m,
            PurchasePrice = 2500m
        };
        context.Products.Add(product);
        await context.SaveChangesAsync();

        // Update opening stock with specific warehouse (Warehouse 2)
        await inventoryService.UpdateOpeningStockAsync(product.Id, 75m, warehouseId: 2);

        var updatedProduct = await context.Products.FindAsync(product.Id);
        Assert.NotNull(updatedProduct);
        Assert.Equal(75m, updatedProduct.OpeningStock);
        Assert.Equal(75m, updatedProduct.CurrentStock);
        Assert.Equal(2, updatedProduct.WarehouseId);

        // Verify StockTransaction was recorded with WarehouseId = 2
        var tx = await context.StockTransactions
            .Where(t => t.ProductId == product.Id && t.TransactionType == "Opening")
            .FirstOrDefaultAsync();

        Assert.NotNull(tx);
        Assert.Equal(75m, tx.Quantity);
        Assert.Equal(2, tx.WarehouseId);
    }

    [Fact]
    public void StandardIndianStates_Returns38States_WithValidGSTStateCodes()
    {
        var states = GstHelper.GetStandardIndianStates();
        Assert.NotNull(states);
        Assert.Equal(38, states.Count);

        // Check key states
        Assert.Contains(states, s => s.Code == "33" && s.Name == "Tamil Nadu");
        Assert.Contains(states, s => s.Code == "29" && s.Name == "Karnataka");
        Assert.Contains(states, s => s.Code == "27" && s.Name == "Maharashtra");
        Assert.Contains(states, s => s.Code == "07" && s.Name == "Delhi");

        // Verify intra-state logic with Company 1 (Tamil Nadu)
        Assert.True(GstHelper.IsIntraState("Tamil Nadu", "33AAAAA1111A1Z1", "Tamil Nadu", "33BBBBB2222B2Z2"));

        // Inter-state logic
        Assert.False(GstHelper.IsIntraState("Tamil Nadu", "33AAAAA1111A1Z1", "Karnataka", "29BBBBB2222B2Z2"));
    }

    [Fact]
    public async Task SalesWorkflow_SalespersonAndQuotationLinks_PersistCorrectly()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var salesService = new SalesService(context);

        // 1. Create Customer
        var customer = new Customer
        {
            CompanyId = 1,
            CustomerCode = "CUST001",
            CustomerName = "BuildCon Infra Ltd",
            State = "Tamil Nadu",
            IsActive = true
        };
        context.Customers.Add(customer);

        // 2. Create Product
        var product = new Product
        {
            CompanyId = 1,
            ProductCode = "PRD-SCREW",
            ProductName = "Drywall Screws Box",
            SalesPrice = 500m,
            GSTPercentage = 18m,
            CurrentStock = 100m,
            IsActive = true
        };
        context.Products.Add(product);
        await context.SaveChangesAsync();

        // 3. Create Quotation with Salesperson
        var quotation = new SalesQuotation
        {
            QuotationNumber = "QT-TEST-01",
            QuotationDate = DateTime.Today,
            CustomerId = customer.Id,
            Salesperson = "Ramesh Kumar",
            Status = "Draft",
            Items = new List<SalesQuotationItem>
            {
                new SalesQuotationItem { ProductId = product.Id, Quantity = 10, Rate = 500m, Amount = 5000m }
            }
        };
        var savedQuotation = await salesService.SaveQuotationAsync(quotation);
        Assert.Equal("Ramesh Kumar", savedQuotation.Salesperson);

        // 4. Create Sales Order linking to Quotation and preserving Salesperson
        var order = new SalesOrder
        {
            OrderNumber = "SO-TEST-01",
            OrderDate = DateTime.Today,
            CustomerId = customer.Id,
            QuotationId = savedQuotation.Id,
            Salesperson = "Ramesh Kumar",
            Status = "Pending",
            Items = new List<SalesOrderItem>
            {
                new SalesOrderItem { ProductId = product.Id, Quantity = 10, Rate = 500m, Amount = 5000m }
            }
        };
        var savedOrder = await salesService.SaveSalesOrderAsync(order);
        Assert.Equal("Ramesh Kumar", savedOrder.Salesperson);
        Assert.Equal(savedQuotation.Id, savedOrder.QuotationId);

        // 5. Create Sales Invoice linking to Order and preserving Salesperson
        var invoice = new SalesInvoice
        {
            InvoiceNumber = "INV-TEST-01",
            InvoiceDate = DateTime.Today,
            CustomerId = customer.Id,
            SalesOrderId = savedOrder.Id,
            Salesperson = "Ramesh Kumar",
            Status = "Issued",
            Items = new List<SalesInvoiceItem>
            {
                new SalesInvoiceItem { ProductId = product.Id, Quantity = 10, Rate = 500m, Amount = 5000m }
            }
        };
        var savedInvoice = await salesService.SaveInvoiceAsync(invoice);
        Assert.Equal("Ramesh Kumar", savedInvoice.Salesperson);
        Assert.Equal(savedOrder.Id, savedInvoice.SalesOrderId);
    }

    [Fact]
    public async Task CRMLead_EmployeeAssignment_SyncsEmployeeNameAndNavigation()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var crmService = new CRMService(context);

        // Create active employee
        var employee = new Employee
        {
            CompanyId = 1,
            EmployeeCode = "EMP-CRM-01",
            EmployeeName = "Priya Sundaram",
            Department = "CRM",
            Designation = "Account Executive",
            IsActive = true
        };
        context.Employees.Add(employee);
        await context.SaveChangesAsync();

        // Create Lead assigned to employee
        var lead = new Lead
        {
            CompanyId = 1,
            LeadName = "Arun Motors",
            CompanyName = "Arun Automobiles Private Limited",
            Email = "contact@arunmotors.in",
            Phone = "9988776655",
            AssignedToEmployeeId = employee.Id,
            Status = "New",
            IsActive = true
        };

        var savedLead = await crmService.SaveLeadAsync(lead);
        Assert.Equal(employee.Id, savedLead.AssignedToEmployeeId);
        // Verify text AssignedTo is auto-synced
        Assert.Equal("Priya Sundaram", savedLead.AssignedTo);

        // Query leads via CRMService and verify AssignedToEmployee relation
        var leads = await crmService.GetLeadsAsync();
        var leadFromDb = leads.First(l => l.Id == savedLead.Id);
        Assert.NotNull(leadFromDb.AssignedToEmployee);
        Assert.Equal("Priya Sundaram", leadFromDb.AssignedToEmployee.EmployeeName);
    }

    [Fact]
    public async Task DropdownMasters_MultiTenantIsolation_EnforcedStrictly()
    {
        var (context, companyContext) = CreateSeededDatabase();
        var masterService = CreateMasterService(context, companyContext);

        // Company 1 creates Department, Designation, and Employee
        var d1 = await masterService.SaveDepartmentAsync(new Department { DepartmentName = "Alpha Dept" });
        var des1 = await masterService.SaveDesignationAsync(new Designation { DesignationName = "Alpha Role" });
        var emp1 = await masterService.SaveEmployeeAsync(new Employee
        {
            EmployeeCode = "E-A1",
            EmployeeName = "Alpha Employee",
            DepartmentId = d1.Id,
            DesignationId = des1.Id
        });

        // Verify visible in Company 1
        var c1Depts = await masterService.GetDepartmentsAsync();
        var c1Desigs = await masterService.GetDesignationsAsync();
        var c1Emps = await masterService.GetEmployeesAsync();
        Assert.Single(c1Depts);
        Assert.Single(c1Desigs);
        Assert.Single(c1Emps);

        // Switch to Company 2
        companyContext.CurrentCompanyId = 2;
        var c2Depts = await masterService.GetDepartmentsAsync();
        var c2Desigs = await masterService.GetDesignationsAsync();
        var c2Emps = await masterService.GetEmployeesAsync();

        // Company 2 must not see Company 1's records
        Assert.Empty(c2Depts);
        Assert.Empty(c2Desigs);
        Assert.Empty(c2Emps);

        // Company 2 creates its own
        var d2 = await masterService.SaveDepartmentAsync(new Department { DepartmentName = "Beta Dept" });
        var c2DeptsAfter = await masterService.GetDepartmentsAsync();
        Assert.Single(c2DeptsAfter);
        Assert.Equal("Beta Dept", c2DeptsAfter[0].DepartmentName);

        // Company 1 still sees only its own
        companyContext.CurrentCompanyId = 1;
        var c1DeptsFinal = await masterService.GetDepartmentsAsync();
        Assert.Single(c1DeptsFinal);
        Assert.Equal("Alpha Dept", c1DeptsFinal[0].DepartmentName);
    }
}
