using ERP.Filters;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;
using ERP.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERP.Controllers;

[Authorize]
[ApiController]
public class BarcodeApiController : ControllerBase
{
    private readonly IBarcodeService _barcodeService;
    private readonly ILogger<BarcodeApiController> _logger;

    public BarcodeApiController(
        IBarcodeService barcodeService,
        ILogger<BarcodeApiController> logger)
    {
        _barcodeService = barcodeService;
        _logger = logger;
    }

    public sealed class ToggleBarcodeStatusPayload
    {
        public bool? IsActive { get; set; }
    }

    [HttpGet("api/products/barcode/{barcode}")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> LookupByBarcode(string barcode, [FromQuery] int? warehouseId = null)
    {
        return await ExecuteLookupAsync(barcode, warehouseId);
    }

    [HttpGet("api/products/barcode")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> LookupByBarcodeQuery([FromQuery] string barcode, [FromQuery] int? warehouseId = null)
    {
        return await ExecuteLookupAsync(barcode, warehouseId);
    }

    private Dictionary<string, string> GetModelStateErrors() =>
        ModelState.Where(x => x.Value?.Errors.Count > 0)
            .ToDictionary(k => k.Key, v => v.Value!.Errors.First().ErrorMessage);

    private IActionResult ExecuteLookupResult(ProductBarcodeLookupResult result)
    {
        if (result.Found)
            return Ok(ApiResponse.Ok(result.Message, result));

        return result.Status switch
        {
            "ModuleDisabled" or "CompanyRequired" => StatusCode(403, ApiResponse.Fail(result.Message, data: result)),
            "Inactive" or "BarcodeDisabled" => Conflict(ApiResponse.Fail(result.Message, data: result)),
            _ => NotFound(ApiResponse.Fail(result.Message, data: result))
        };
    }

    private async Task<IActionResult> ExecuteLookupAsync(string barcode, int? warehouseId)
    {
        var result = await _barcodeService.LookupByBarcodeAsync(barcode, warehouseId);
        return ExecuteLookupResult(result);
    }

    [HttpGet("api/product-barcodes/search")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> SearchProducts([FromQuery] string? q = null, [FromQuery] int limit = 30)
    {
        var items = await _barcodeService.SearchProductsForBarcodeAsync(q, limit);
        return Ok(ApiResponse.Ok("Products retrieved.", items));
    }

    [HttpGet("api/product-barcodes/svg")]
    [Permission("Barcode Management", "view")]
    public IActionResult RenderSvg([FromQuery] string value, [FromQuery] string? type = "Code 128", [FromQuery] int height = 52)
    {
        if (string.IsNullOrWhiteSpace(value))
            return BadRequest(ApiResponse.Fail("Barcode value is required."));

        var normalizedType = BarcodeHelper.NormalizeBarcodeType(type);
        var (ok, err) = BarcodeHelper.ValidateBarcode(value, normalizedType);
        if (!ok)
            return BadRequest(ApiResponse.Fail(err ?? "Invalid barcode format."));

        var svg = BarcodeHelper.RenderBarcodeSvg(value, normalizedType, Math.Clamp(height, 28, 120), true);
        return Ok(ApiResponse.Ok("SVG generated.", new { value = value.Trim(), type = normalizedType, svg }));
    }

    [HttpGet("api/product-barcodes/settings")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> GetSettings()
    {
        var settings = await _barcodeService.GetSettingsAsync();
        return Ok(ApiResponse.Ok("Settings retrieved.", settings));
    }

    [HttpPut("api/product-barcodes/settings")]
    [HttpPost("api/product-barcodes/settings")]
    [Permission("Master Settings", "edit")]
    public async Task<IActionResult> SaveSettings([FromBody] BarcodeProductSettingsModel model)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse.Fail("Invalid barcode settings payload.", GetModelStateErrors()));

        try
        {
            await _barcodeService.SaveSettingsAsync(model);
            return Ok(ApiResponse.Ok("Barcode settings saved.", model));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpGet("api/product-barcodes/{productId:int}")]
    [Permission("Barcode Management", "view")]
    public async Task<IActionResult> GetByProduct(int productId, [FromQuery] bool includeInactive = false)
    {
        try
        {
            var items = await _barcodeService.GetByProductIdAsync(productId, includeInactive);
            return Ok(ApiResponse.Ok("Barcodes loaded.", items));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("api/product-barcodes")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> Create([FromBody] ProductBarcodeCreateRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse.Fail("Validation failed.", GetModelStateErrors()));

        try
        {
            var created = await _barcodeService.AddProductBarcodeAsync(request);
            return Ok(ApiResponse.Ok("Barcode added successfully.", created));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Database error while creating barcode for product {ProductId}", request.ProductId);
            return Conflict(ApiResponse.Fail("Barcode already exists for this company or violates constraints."));
        }
    }

    [HttpPut("api/product-barcodes/{id:int}")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> Update(int id, [FromBody] ProductBarcodeUpdateRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse.Fail("Validation failed.", GetModelStateErrors()));

        try
        {
            var updated = await _barcodeService.UpdateProductBarcodeAsync(id, request);
            return Ok(ApiResponse.Ok("Barcode updated successfully.", updated));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Database error while updating barcode {BarcodeId}", id);
            return Conflict(ApiResponse.Fail("Barcode value conflicts with another barcode in this company."));
        }
    }

    [HttpDelete("api/product-barcodes/{id:int}")]
    [Permission("Barcode Management", "delete")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var removed = await _barcodeService.DeleteProductBarcodeAsync(id);
            if (!removed)
                return NotFound(ApiResponse.Fail("Barcode record not found."));

            return Ok(ApiResponse.Ok("Barcode removed successfully."));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("api/product-barcodes/{id:int}/set-primary")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> SetPrimary(int id)
    {
        try
        {
            var updated = await _barcodeService.SetPrimaryBarcodeAsync(id);
            return Ok(ApiResponse.Ok("Primary barcode updated.", updated));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("api/product-barcodes/{id:int}/toggle-status")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> ToggleStatus(int id, [FromBody] ToggleBarcodeStatusPayload? payload = null)
    {
        try
        {
            var updated = await _barcodeService.ToggleBarcodeStatusAsync(id, payload?.IsActive);
            return Ok(ApiResponse.Ok(updated.IsActive ? "Barcode enabled." : "Barcode disabled.", updated));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("api/product-barcodes/generate")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> Generate([FromBody] BarcodeGenerateRequest? request = null)
    {
        request ??= new BarcodeGenerateRequest();
        try
        {
            if (request.AssignToProduct && request.ProductId.HasValue && request.ProductId.Value > 0)
            {
                var assigned = await _barcodeService.GenerateAndAssignForProductAsync(request);
                return Ok(ApiResponse.Ok("Internal Code 128 barcode generated and assigned.", new BarcodeGenerateResult
                {
                    BarcodeValue = assigned.BarcodeValue,
                    BarcodeType = assigned.BarcodeType,
                    BarcodeSvg = assigned.BarcodeSvg,
                    AssignedBarcode = assigned
                }));
            }

            var generated = await _barcodeService.GenerateInternalCode128Async(request.ProductId, request.CustomPrefix);
            return Ok(ApiResponse.Ok("Internal Code 128 barcode generated.", generated));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("api/product-barcodes/bulk-generate")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> BulkGenerate([FromBody] BarcodeBulkGenerateRequest request)
    {
        try
        {
            var result = await _barcodeService.BulkGenerateBarcodesAsync(request ?? new BarcodeBulkGenerateRequest());
            return Ok(ApiResponse.Ok($"Generated {result.GeneratedCount} barcodes ({result.SkippedCount} skipped).", result));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("api/product-barcodes/register-unknown")]
    [Permission("Barcode Management", "edit")]
    public async Task<IActionResult> RegisterUnknown([FromBody] RegisterUnknownBarcodeRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse.Fail("Validation failed.", GetModelStateErrors()));

        try
        {
            var result = await _barcodeService.RegisterUnknownBarcodeAsync(request);
            return Ok(ApiResponse.Ok("Unknown barcode registered and loaded.", result));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse.Fail(ex.Message));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse.Fail(ex.Message));
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Database error while registering unknown barcode '{Barcode}'", request.BarcodeValue);
            return Conflict(ApiResponse.Fail("This barcode is already registered in this company."));
        }
    }
}
