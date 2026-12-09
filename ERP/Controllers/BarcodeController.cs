using ERP.Filters;
using ERP.Interfaces;
using ERP.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Controllers;

[Authorize]
[Route("Barcode")]
public class BarcodeController : Controller
{
    private readonly IBarcodeService _barcodeService;
    private readonly IMasterService _masterService;
    private readonly ILogger<BarcodeController> _logger;

    public BarcodeController(
        IBarcodeService barcodeService,
        IMasterService masterService,
        ILogger<BarcodeController> logger)
    {
        _barcodeService = barcodeService;
        _masterService = masterService;
        _logger = logger;
    }

    [HttpGet("")]
    [HttpGet("Dashboard")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> Dashboard()
    {
        var model = await _barcodeService.GetDashboardAsync();
        return View(model);
    }

    [HttpGet("List")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> List(string? search, int? categoryId, string? barcodeType, bool? isActive, int page = 1)
    {
        var filter = new BarcodeListFilter
        {
            Search = search,
            CategoryId = categoryId,
            BarcodeType = barcodeType,
            IsActive = isActive,
            Page = page,
            PageSize = 50
        };
        var model = await _barcodeService.GetAllBarcodesAsync(filter);
        return View(model);
    }

    [HttpGet("Generate")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> Generate(int? productId = null)
    {
        var model = await _barcodeService.GetGenerateViewModelAsync();
        ViewBag.SelectedProductId = productId;
        return View(model);
    }

    [HttpGet("BulkGenerate")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> BulkGenerate()
    {
        var model = await _barcodeService.GetGenerateViewModelAsync();
        return View(model);
    }

    [HttpGet("Labels")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> Labels(string? barcodeIds = null, string? productIds = null, int qty = 1, string? labelSize = null)
    {
        var req = BuildLabelRequest(barcodeIds, productIds, qty, labelSize);
        var model = await _barcodeService.GetPrintLabelsAsync(req);
        return View(model);
    }

    [HttpGet("PrintLabels")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> PrintLabelsGet(
        string? barcodeIds = null,
        string? productIds = null,
        int qty = 1,
        string? labelSize = null,
        bool showCompanyName = true,
        bool showProductName = true,
        bool showProductCode = true,
        bool showBarcodeNumber = true,
        bool showSellingPrice = true,
        bool thermalMode = false,
        int columns = 2)
    {
        var req = BuildLabelRequest(barcodeIds, productIds, qty, labelSize);
        req.ShowCompanyName = showCompanyName;
        req.ShowProductName = showProductName;
        req.ShowProductCode = showProductCode;
        req.ShowBarcodeNumber = showBarcodeNumber;
        req.ShowSellingPrice = showSellingPrice;
        req.ThermalMode = thermalMode;
        req.Columns = columns;
        var model = await _barcodeService.GetPrintLabelsAsync(req);
        return View("PrintLabels", model);
    }

    [HttpPost("PrintLabels")]
    [ValidateAntiForgeryToken]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> PrintLabels([FromForm] BarcodeLabelPrintRequest request)
    {
        var model = await _barcodeService.GetPrintLabelsAsync(request);
        return View("PrintLabels", model);
    }

    [HttpGet("Lookup")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> Lookup()
    {
        var settings = await _barcodeService.GetSettingsAsync();
        var warehouses = await _masterService.GetWarehousesAsync();
        ViewBag.BarcodeSettings = settings;
        ViewBag.Warehouses = warehouses;
        return View(settings);
    }

    [HttpGet("Settings")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> Settings()
    {
        var settings = await _barcodeService.GetSettingsAsync();
        var units = await _masterService.GetUnitsAsync();
        ViewBag.AvailableUnits = units;
        return View(settings);
    }

    [HttpPost("Settings")]
    [ValidateAntiForgeryToken]
    [Permission("Master Settings", "edit")]
    public async Task<IActionResult> SaveSettings(BarcodeProductSettingsModel model)
    {
        if (!ModelState.IsValid)
        {
            var units = await _masterService.GetUnitsAsync();
            ViewBag.AvailableUnits = units;
            return View("Settings", model);
        }

        try
        {
            await _barcodeService.SaveSettingsAsync(model);
            TempData["Success"] = "Barcode Management settings updated successfully.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating barcode settings");
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Settings));
    }

    private static BarcodeLabelPrintRequest BuildLabelRequest(string? barcodeIds, string? productIds, int qty, string? labelSize)
    {
        var req = new BarcodeLabelPrintRequest
        {
            LabelSize = labelSize
        };

        var quantity = Math.Clamp(qty <= 0 ? 1 : qty, 1, 500);

        if (!string.IsNullOrWhiteSpace(barcodeIds))
        {
            foreach (var part in barcodeIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out var bid) && bid > 0)
                {
                    req.Items.Add(new BarcodeLabelSelectionItem { BarcodeId = bid, Quantity = quantity });
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(productIds))
        {
            foreach (var part in productIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out var pid) && pid > 0)
                {
                    req.Items.Add(new BarcodeLabelSelectionItem { ProductId = pid, Quantity = quantity });
                }
            }
        }

        return req;
    }
}
