using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Models;
using ERP.Interfaces;
using ERP.Services;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting web application...");
    var builder = WebApplication.CreateBuilder(args);

    builder.Services.AddSerilog((services, lc) => lc
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

// Add Connection String & DbContext
var connectionString = Environment.GetEnvironmentVariable("ERP_DB_CONNECTION") ??
                       builder.Configuration.GetConnectionString("DefaultConnection") ?? 
                       throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString));

// Add ASP.NET Core Identity
builder.Services.AddIdentity<AppUser, IdentityRole>(options => {
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = false;
    options.Password.RequiredLength = 6;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// Configure Application Cookie
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

// Session State for Super Admin Active Company Context
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(8);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// Multi-Company Tenant & Claims Infrastructure
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICompanyContext, CompanyContext>();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<AppUser>, AppClaimsPrincipalFactory>();
builder.Services.AddScoped<ICompanyProvisioningService, CompanyProvisioningService>();
builder.Services.AddScoped<ICompanySampleDataService, CompanySampleDataService>();
builder.Services.AddScoped<ILoginHistoryService, LoginHistoryService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();

// Register ERP Core Services
builder.Services.AddScoped<IPdfProductParserService, PdfProductParserService>();
builder.Services.AddScoped<IMasterService, MasterService>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<ISalesService, SalesService>();
builder.Services.AddScoped<IPurchaseService, PurchaseService>();
builder.Services.AddScoped<IAccountingService, AccountingService>();
builder.Services.AddScoped<ICRMService, CRMService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IBarcodeService, BarcodeService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IPermissionService, PermissionService>();

// Register ERP Reports & Analytics Module Services
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
builder.Services.AddScoped<ERP.Interfaces.Reporting.ISalesReportService, ERP.Services.Reporting.SalesReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IPurchaseReportService, ERP.Services.Reporting.PurchaseReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IInventoryReportService, ERP.Services.Reporting.InventoryReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IAccountsReportService, ERP.Services.Reporting.AccountsReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IGstReportService, ERP.Services.Reporting.GstReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.ICustomerSupplierReportService, ERP.Services.Reporting.CustomerSupplierReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IAuditReportService, ERP.Services.Reporting.AuditReportService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IBusinessAnalyticsService, ERP.Services.Reporting.BusinessAnalyticsService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IReportDashboardService, ERP.Services.Reporting.ReportDashboardService>();
builder.Services.AddScoped<ERP.Interfaces.Reporting.IReportExportService, ERP.Services.Reporting.ReportExportService>();

// Register AI Business Intelligence Chatbot Services
builder.Services.AddHttpClient();
builder.Services.AddScoped<IERPReportService, ERPReportService>();
builder.Services.AddScoped<ERP.Services.AIChat.RuleBasedAIProviderService>();
builder.Services.AddScoped<ERP.Services.AIChat.OpenAIProviderService>();
builder.Services.AddScoped<IAIChatService, AIChatService>();
builder.Services.Configure<ERP.ViewModels.AIChatOptions>(builder.Configuration.GetSection("AIChat"));

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});

// Add Razor Pages and Controllers with Views
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToFolder("/Account");
});
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<ERP.Filters.ErpExceptionFilter>();
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
})
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    });

var app = builder.Build();

// Seed database on startup
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<AppDbContext>();
        try
        {
            // Apply pending migrations automatically
            context.Database.Migrate();
        }
        catch (Exception ex)
        {
            var logger = services.GetRequiredService<ILogger<Program>>();
            logger.LogWarning(ex, "Could not run context.Database.Migrate(). Continuing database startup sequence.");
        }
        
        // Forcefully add missing columns if they were somehow dropped despite migrations showing as applied
        var sql = @"
        IF NOT EXISTS (SELECT * FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Companies' AND COLUMN_NAME = 'BillFooterNote')
        BEGIN
            ALTER TABLE [Companies] ADD [BillFooterNote] nvarchar(500) NULL;
            ALTER TABLE [Companies] ADD [BillType] nvarchar(50) NOT NULL DEFAULT N'Tax Invoice';
            ALTER TABLE [Companies] ADD [PurchaseBillNextNumber] int NOT NULL DEFAULT 1;
            ALTER TABLE [Companies] ADD [PurchaseBillPrefix] nvarchar(20) NOT NULL DEFAULT N'PINV-';
            ALTER TABLE [Companies] ADD [PurchaseBillStartNumber] int NOT NULL DEFAULT 1;
            ALTER TABLE [Companies] ADD [SalesBillNextNumber] int NOT NULL DEFAULT 1;
            ALTER TABLE [Companies] ADD [SalesBillPrefix] nvarchar(20) NOT NULL DEFAULT N'INV-';
            ALTER TABLE [Companies] ADD [SalesBillStartNumber] int NOT NULL DEFAULT 1;
        END

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Companies]') AND name = 'AlternatePhone')
            ALTER TABLE [Companies] ADD [AlternatePhone] nvarchar(20) NULL;
        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Companies]') AND name = 'BusinessType')
            ALTER TABLE [Companies] ADD [BusinessType] nvarchar(100) NULL;
        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Companies]') AND name = 'Currency')
            ALTER TABLE [Companies] ADD [Currency] nvarchar(10) NOT NULL DEFAULT N'INR';
        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Companies]') AND name = 'FinancialYear')
            ALTER TABLE [Companies] ADD [FinancialYear] nvarchar(20) NULL;

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AspNetUsers]') AND name = 'CompanyId')
            ALTER TABLE [AspNetUsers] ADD [CompanyId] INT NULL;
        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[ScreenPermissions]') AND name = 'CompanyId')
            ALTER TABLE [ScreenPermissions] ADD [CompanyId] INT NULL;

        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'LoginHistories')
        BEGIN
            CREATE TABLE [LoginHistories] (
                [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [UserId] NVARCHAR(450) NULL,
                [Username] NVARCHAR(100) NOT NULL,
                [Role] NVARCHAR(50) NULL,
                [CompanyId] INT NULL,
                [CompanyCode] NVARCHAR(20) NULL,
                [SessionId] NVARCHAR(100) NULL,
                [IPAddress] NVARCHAR(50) NULL,
                [UserAgent] NVARCHAR(500) NULL,
                [Browser] NVARCHAR(100) NULL,
                [Device] NVARCHAR(100) NULL,
                [OperatingSystem] NVARCHAR(100) NULL,
                [Status] NVARCHAR(50) NOT NULL,
                [FailureReason] NVARCHAR(200) NULL,
                [LoginTime] DATETIME2 NOT NULL,
                [LogoutTime] DATETIME2 NULL
            );
        END;

        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'UserActivityLogs')
        BEGIN
            CREATE TABLE [UserActivityLogs] (
                [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [UserId] NVARCHAR(450) NULL,
                [Username] NVARCHAR(100) NOT NULL,
                [Role] NVARCHAR(50) NULL,
                [ActivityType] NVARCHAR(50) NOT NULL,
                [PreviousCompanyId] INT NULL,
                [PreviousCompanyCode] NVARCHAR(20) NULL,
                [NewCompanyId] INT NULL,
                [NewCompanyCode] NVARCHAR(20) NULL,
                [Description] NVARCHAR(500) NULL,
                [IPAddress] NVARCHAR(50) NULL,
                [Timestamp] DATETIME2 NOT NULL
            );
        END;

        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'AuditLogs')
        BEGIN
            CREATE TABLE [AuditLogs] (
                [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [CompanyId] INT NULL,
                [UserId] NVARCHAR(450) NULL,
                [UserName] NVARCHAR(100) NOT NULL,
                [Action] NVARCHAR(50) NOT NULL,
                [Module] NVARCHAR(50) NOT NULL,
                [EntityName] NVARCHAR(100) NULL,
                [EntityId] NVARCHAR(100) NULL,
                [Description] NVARCHAR(1000) NULL,
                [OldValues] NVARCHAR(MAX) NULL,
                [NewValues] NVARCHAR(MAX) NULL,
                [IpAddress] NVARCHAR(50) NULL,
                [UserAgent] NVARCHAR(500) NULL,
                [RequestPath] NVARCHAR(500) NULL,
                [HttpMethod] NVARCHAR(10) NULL,
                [Status] NVARCHAR(50) NOT NULL DEFAULT N'Success',
                [Severity] NVARCHAR(20) NOT NULL DEFAULT N'Info',
                [CorrelationId] NVARCHAR(100) NULL,
                [Timestamp] DATETIME2 NOT NULL DEFAULT GETUTCDATE()
            );

            CREATE INDEX [IX_AuditLogs_CompanyId] ON [AuditLogs]([CompanyId]);
            CREATE INDEX [IX_AuditLogs_UserId] ON [AuditLogs]([UserId]);
            CREATE INDEX [IX_AuditLogs_Timestamp] ON [AuditLogs]([Timestamp]);
            CREATE INDEX [IX_AuditLogs_EntityName] ON [AuditLogs]([EntityName]);
        END
        ELSE
        BEGIN
            IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('AuditLogs') AND name = 'Severity')
                ALTER TABLE [AuditLogs] ADD [Severity] NVARCHAR(20) NOT NULL DEFAULT N'Info';
            IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('AuditLogs') AND name = 'CorrelationId')
                ALTER TABLE [AuditLogs] ADD [CorrelationId] NVARCHAR(100) NULL;
            IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('AuditLogs') AND name = 'Status')
                ALTER TABLE [AuditLogs] ADD [Status] NVARCHAR(50) NOT NULL DEFAULT N'Success';
        END;

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Products]') AND name = 'TaxId')
        BEGIN
            ALTER TABLE [Products] ADD [TaxId] INT NULL;
            EXEC sp_executesql N'UPDATE p SET p.TaxId = t.Id FROM [Products] p INNER JOIN [Taxes] t ON t.TaxPercentage = p.GSTPercentage AND t.IsActive = 1 WHERE p.TaxId IS NULL;';
        END;

        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Departments')
        BEGIN
            CREATE TABLE [Departments] (
                [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [CompanyId] INT NOT NULL DEFAULT 1,
                [DepartmentCode] NVARCHAR(20) NULL,
                [DepartmentName] NVARCHAR(100) NOT NULL,
                [Description] NVARCHAR(500) NULL,
                [CreatedAt] DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
                [UpdatedAt] DATETIME2 NULL,
                [CreatedBy] NVARCHAR(MAX) NULL,
                [UpdatedBy] NVARCHAR(MAX) NULL,
                [IsActive] BIT NOT NULL DEFAULT 1
            );
        END;

        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Designations')
        BEGIN
            CREATE TABLE [Designations] (
                [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [CompanyId] INT NOT NULL DEFAULT 1,
                [DesignationCode] NVARCHAR(20) NULL,
                [DesignationName] NVARCHAR(100) NOT NULL,
                [Description] NVARCHAR(500) NULL,
                [CreatedAt] DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
                [UpdatedAt] DATETIME2 NULL,
                [CreatedBy] NVARCHAR(MAX) NULL,
                [UpdatedBy] NVARCHAR(MAX) NULL,
                [IsActive] BIT NOT NULL DEFAULT 1
            );
        END;

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Employees]') AND name = 'DepartmentId')
            ALTER TABLE [Employees] ADD [DepartmentId] INT NULL;

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Employees]') AND name = 'DesignationId')
            ALTER TABLE [Employees] ADD [DesignationId] INT NULL;

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[GoodsReceiptNotes]') AND name = 'WarehouseId')
        BEGIN
            ALTER TABLE [GoodsReceiptNotes] ADD [WarehouseId] INT NULL;
            IF EXISTS (SELECT * FROM sys.tables WHERE name = 'Warehouses')
            BEGIN
                ALTER TABLE [GoodsReceiptNotes] ADD CONSTRAINT [FK_GoodsReceiptNotes_Warehouses_WarehouseId] FOREIGN KEY ([WarehouseId]) REFERENCES [Warehouses] ([Id]);
                CREATE INDEX [IX_GoodsReceiptNotes_WarehouseId] ON [GoodsReceiptNotes] ([WarehouseId]);
            END
        END;

        IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Leads]') AND name = 'AssignedToEmployeeId')
        BEGIN
            ALTER TABLE [Leads] ADD [AssignedToEmployeeId] INT NULL;
            IF EXISTS (SELECT * FROM sys.tables WHERE name = 'Employees')
            BEGIN
                ALTER TABLE [Leads] ADD CONSTRAINT [FK_Leads_Employees_AssignedToEmployeeId] FOREIGN KEY ([AssignedToEmployeeId]) REFERENCES [Employees] ([Id]);
                CREATE INDEX [IX_Leads_AssignedToEmployeeId] ON [Leads] ([AssignedToEmployeeId]);
            END
        END;

        IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AspNetUsers]') AND name = 'ClearTextPassword')
        BEGIN
            ALTER TABLE [AspNetUsers] DROP COLUMN [ClearTextPassword];
        END;

        IF EXISTS (SELECT * FROM sys.tables WHERE name = 'AuditLogs')
        BEGIN
            DELETE FROM [AuditLogs] WHERE [Description] LIKE N'%Technical: Invalid column name%' OR [Description] LIKE N'%AssignedToEmployeeId%';
        END;

        IF EXISTS (SELECT * FROM sys.tables WHERE name = 'Products')
        BEGIN
            IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[Products]') AND name = 'IsBarcodeEnabled')
            BEGIN
                ALTER TABLE [Products] ADD [IsBarcodeEnabled] BIT NOT NULL CONSTRAINT [DF_Products_IsBarcodeEnabled] DEFAULT 1;
            END
        END;

        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ProductBarcodes')
        BEGIN
            CREATE TABLE [ProductBarcodes] (
                [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                [CompanyId] INT NOT NULL,
                [ProductId] INT NOT NULL,
                [BarcodeValue] NVARCHAR(100) NOT NULL,
                [BarcodeType] NVARCHAR(30) NOT NULL DEFAULT N'Code 128',
                [IsPrimary] BIT NOT NULL DEFAULT 0,
                [CreatedAt] DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
                [UpdatedAt] DATETIME2 NULL,
                [CreatedBy] NVARCHAR(MAX) NULL,
                [UpdatedBy] NVARCHAR(MAX) NULL,
                [IsActive] BIT NOT NULL DEFAULT 1,
                CONSTRAINT [FK_ProductBarcodes_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies]([Id]) ON DELETE NO ACTION,
                CONSTRAINT [FK_ProductBarcodes_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products]([Id]) ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX [IX_ProductBarcodes_CompanyId_BarcodeValue] ON [ProductBarcodes]([CompanyId], [BarcodeValue]);
            CREATE INDEX [IX_ProductBarcodes_CompanyId_ProductId] ON [ProductBarcodes]([CompanyId], [ProductId]);
            CREATE INDEX [IX_ProductBarcodes_CompanyId_BarcodeValue_IsActive] ON [ProductBarcodes]([CompanyId], [BarcodeValue], [IsActive]);
            CREATE INDEX [IX_ProductBarcodes_ProductId] ON [ProductBarcodes]([ProductId]);
        END;

        IF EXISTS (SELECT * FROM sys.tables WHERE name = 'Products') AND EXISTS (SELECT * FROM sys.tables WHERE name = 'ProductBarcodes')
        BEGIN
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
                'StartupBackfill'
            FROM DistinctBarcodes d
            WHERE d.rn = 1
              AND NOT EXISTS (
                  SELECT 1 FROM [ProductBarcodes] pb
                  WHERE pb.CompanyId = d.CompanyId AND LOWER(pb.BarcodeValue) = LOWER(d.CleanBarcode)
              );
        END;

        DECLARE @Tables TABLE (TableName NVARCHAR(100));
        INSERT INTO @Tables VALUES 
        ('AccountGroups'), ('Banks'), ('Brands'), ('Categories'), ('Customers'),
        ('Departments'), ('Designations'),
        ('DeliveryChallans'), ('Employees'), ('GoodsReceiptNotes'), ('Ledgers'), ('PaymentModes'),
        ('Products'), ('PurchaseInvoices'), ('PurchaseOrders'), ('PurchaseReturns'), ('SalesInvoices'),
        ('SalesOrders'), ('SalesQuotations'), ('SalesReturns'), ('StockAdjustments'), ('StockTransactions'),
        ('StockTransfers'), ('PhysicalStockVerifications'), ('Suppliers'), ('Taxes'), ('Units'),
        ('Vouchers'), ('Warehouses'), ('Leads'), ('FollowUps'), ('Opportunities');

        DECLARE @tbl NVARCHAR(100);
        DECLARE cur CURSOR FOR SELECT TableName FROM @Tables;
        OPEN cur;
        FETCH NEXT FROM cur INTO @tbl;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            DECLARE @cmd NVARCHAR(MAX) = N'IF EXISTS (SELECT * FROM sys.tables WHERE name = ''' + @tbl + ''')
            BEGIN
                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(''' + @tbl + ''') AND name = ''CompanyId'')
                BEGIN
                    ALTER TABLE [' + @tbl + '] ADD [CompanyId] INT NOT NULL DEFAULT 1;
                END
            END';
            EXEC sp_executesql @cmd;
            FETCH NEXT FROM cur INTO @tbl;
        END
        CLOSE cur;
        DEALLOCATE cur;
        ";
        context.Database.ExecuteSqlRaw(sql);

        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        await DbInitializer.SeedAsync(context, userManager, roleManager);

        var settingsService = services.GetRequiredService<ISettingsService>();
        await settingsService.EnsureSystemSettingsInitializedAsync();
        var existingCompanies = await context.Companies.IgnoreQueryFilters().Where(c => c.IsActive).ToListAsync();
        foreach (var comp in existingCompanies)
        {
            await settingsService.EnsureDefaultSettingsForCompanyAsync(comp.Id);
        }
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "An error occurred while seeding the database.");
    }
}

// Enable detailed developer exceptions in all environments to aid local network deployment troubleshooting
app.UseDeveloperExceptionPage();

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseSession();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapControllers();

    app.Run();
}
catch (Exception ex) when (ex.GetType().Name != "HostAbortedException")
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}
