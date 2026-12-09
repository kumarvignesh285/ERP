using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Interfaces;

namespace ERP.Controllers;

[Authorize]
[ApiController]
[Route("api/erp")]
public class ErpApiController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IMasterService _masterService;
    private readonly ICompanyContext _companyContext;
    private readonly ISettingsService? _settingsService;

    public ErpApiController(
        AppDbContext context,
        IMasterService masterService,
        ICompanyContext companyContext,
        ISettingsService? settingsService = null)
    {
        _context = context;
        _masterService = masterService;
        _companyContext = companyContext;
        _settingsService = settingsService;
    }

    [HttpGet("company")]
    public async Task<IActionResult> GetCompany()
    {
        var company = await _masterService.GetCompanyAsync();
        if (company == null) return Ok(new { });

        Dictionary<string, string>? settings = _settingsService != null
            ? await _settingsService.GetEffectiveSettingsDictionaryAsync(company.Id)
            : null;

        return Ok(new
        {
            company.Id,
            company.CompanyName,
            company.CompanyCode,
            company.Address,
            company.City,
            company.State,
            company.Country,
            company.Pincode,
            company.Phone,
            company.Email,
            company.Website,
            company.GSTNumber,
            company.PANNumber,
            company.Logo,
            company.BillType,
            company.BillFooterNote,
            company.BankDetails,
            company.SalesBillPrefix,
            company.SalesBillNextNumber,
            company.PurchaseBillPrefix,
            company.PurchaseBillNextNumber,
            PrintSettings = settings == null ? null : new
            {
                InvoiceTemplate = settings.GetValueOrDefault("InvoiceTemplate", "Standard"),
                PaperSize = settings.GetValueOrDefault("PaperSize", "A4"),
                PrintCompanyLogo = settings.GetValueOrDefault("PrintCompanyLogo", "true") == "true",
                WatermarkType = settings.GetValueOrDefault("WatermarkType", "None"),
                ShowTermsAndConditions = settings.GetValueOrDefault("ShowTermsAndConditions", "true") == "true",
                TermsAndConditions = settings.GetValueOrDefault("TermsAndConditions", ""),
                InvoiceHeaderTitle = settings.GetValueOrDefault("InvoiceHeaderTitle", company.BillType ?? "TAX INVOICE"),
                ShowHsnColumn = settings.GetValueOrDefault("ShowHsnColumn", "true") == "true",
                AuthorizedSignatoryLabel = settings.GetValueOrDefault("AuthorizedSignatoryLabel", $"For {company.CompanyName}"),
                BillFooterNote = settings.GetValueOrDefault("BillFooterNote", company.BillFooterNote ?? "Thank you for your business"),
                ShowBankDetailsOnInvoice = settings.GetValueOrDefault("ShowBankDetailsOnInvoice", "true") == "true",
                EnableUpiQrCode = settings.GetValueOrDefault("EnableUpiQrCode", "true") == "true",
                UpiVpaId = settings.GetValueOrDefault("UpiVpaId", ""),
                CurrencySymbol = settings.GetValueOrDefault("CurrencySymbol", "₹")
            }
        });
    }

    [HttpGet("next-bill-number")]
    public async Task<IActionResult> GetNextBillNumber([FromQuery] string type = "sales")
    {
        var number = await _masterService.GetNextBillNumberPreviewAsync(type);
        return Ok(new { billNumber = number });
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> GetNotifications()
    {
        var list = await _context.Notifications
            .Where(n => !n.IsRead)
            .OrderByDescending(n => n.CreatedAt)
            .Take(5)
            .ToListAsync();
        return Ok(list);
    }

    [HttpGet("products")]
    public async Task<IActionResult> GetProducts()
    {
        var list = await _masterService.GetProductsAsync();
        return Ok(list);
    }

    [HttpGet("products/{id}")]
    public async Task<IActionResult> GetProduct(int id)
    {
        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id);
        if (product == null) return NotFound();
        return Ok(product);
    }

    [HttpGet("customers/{id}")]
    public async Task<IActionResult> GetCustomer(int id)
    {
        var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == id);
        if (customer == null) return NotFound();
        return Ok(customer);
    }

    [HttpGet("suppliers/{id}")]
    public async Task<IActionResult> GetSupplier(int id)
    {
        var supplier = await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == id);
        if (supplier == null) return NotFound();
        return Ok(supplier);
    }
}
