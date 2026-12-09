using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Filters;
using ERP.Interfaces;
using ERP.Models;
using ERP.ViewModels;

namespace ERP.Controllers;

[Authorize]
[Permission("Purchase", "View")]
[Route("Purchase")]
public class PurchaseController : Controller
{
    private readonly IPurchaseService _purchaseService;
    private readonly IMasterService _masterService;

    public PurchaseController(IPurchaseService purchaseService, IMasterService masterService)
    {
        _purchaseService = purchaseService;
        _masterService = masterService;
    }

    private async Task<PurchasePageViewModel<TItem>> BuildPageModel<TItem>(List<TItem> items)
    {
        var products = await _masterService.GetProductsAsync();
        return new PurchasePageViewModel<TItem>
        {
            Items = items,
            Suppliers = await _masterService.GetSuppliersAsync(),
            Orders = await _purchaseService.GetPurchaseOrdersAsync(),
            GRNs = await _purchaseService.GetGRNsAsync(),
            Invoices = await _purchaseService.GetInvoicesAsync(),
            ProductLookups = products.Select(p => new ProductLookupViewModel
            {
                Id = p.Id,
                ProductCode = p.ProductCode,
                ProductName = p.ProductName,
                SalesPrice = p.SalesPrice,
                PurchasePrice = p.PurchasePrice,
                GSTPercentage = p.GSTPercentage,
                CurrentStock = p.CurrentStock,
                CategoryId = p.CategoryId
            }).ToList(),
            Warehouses = await _masterService.GetWarehousesAsync(),
            Categories = await _masterService.GetCategoriesAsync()
        };
    }

    private Dictionary<string, string> GetModelStateErrors() =>
        ModelState.Where(x => x.Value?.Errors.Count > 0)
                  .ToDictionary(
                      k => k.Key,
                      v => v.Value!.Errors.First().ErrorMessage
                  );

    // --- Purchase Order ---
    [HttpGet("Order")]
    public async Task<IActionResult> Order()
    {
        var list = await _purchaseService.GetPurchaseOrdersAsync();
        return View(await BuildPageModel(list));
    }

    [HttpPost("SaveOrder")]
    public async Task<IActionResult> SaveOrder([FromBody] PurchaseOrder order)
    {
        if (!ModelState.IsValid)
        {
            return Json(ApiResponse.Fail("Please correct the highlighted validation errors.", GetModelStateErrors()));
        }

        try
        {
            var saved = await _purchaseService.SavePurchaseOrderAsync(order);
            return Json(ApiResponse.Ok("Purchase Order saved successfully.", saved));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("DeleteOrder")]
    public async Task<IActionResult> DeleteOrder(int id)
    {
        var (success, msg) = await _purchaseService.DeletePurchaseOrderAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    private static readonly HashSet<string> AllowedDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx", ".xls", ".xlsx"
    };
    private static readonly HashSet<string> AllowedDocumentMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "image/jpeg",
        "image/pjpeg",
        "image/png",
        "application/msword",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.ms-excel",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "application/octet-stream"
    };
    private const long MaxDocumentSize = 10 * 1024 * 1024; // 10 MB limit

    [HttpPost("UploadDocument")]
    public async Task<IActionResult> UploadDocument(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return Json(ApiResponse.Fail("File not selected."));

        if (file.Length > MaxDocumentSize)
            return Json(ApiResponse.Fail("File size exceeds the maximum permitted limit of 10 MB."));

        var rawExt = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(rawExt) || !AllowedDocumentExtensions.Contains(rawExt))
            return Json(ApiResponse.Fail("Invalid file type. Only PDF, Office documents, and image files (.jpg, .jpeg, .png, .pdf, .doc, .docx, .xls, .xlsx) are permitted."));

        if (!string.IsNullOrWhiteSpace(file.ContentType) && !AllowedDocumentMimeTypes.Contains(file.ContentType))
            return Json(ApiResponse.Fail("Invalid document MIME content type."));

        try
        {
            using (var stream = file.OpenReadStream())
            {
                var header = new byte[4];
                var bytesRead = stream.Read(header, 0, 4);
                if (bytesRead >= 2)
                {
                    // Block dangerous executable binaries (MZ for PE/Windows binaries, ELF for Unix binaries)
                    if (header[0] == 0x4D && header[1] == 0x5A)
                        return Json(ApiResponse.Fail("Executable files are strictly forbidden."));
                    if (bytesRead >= 4 && header[0] == 0x7F && header[1] == 0x45 && header[2] == 0x4C && header[3] == 0x46)
                        return Json(ApiResponse.Fail("Executable files are strictly forbidden."));
                }
            }

            var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "documents", "PurchaseOrders");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
            var safeExt = rawExt.ToLowerInvariant();
            var uniqueFileName = Guid.NewGuid().ToString("N") + safeExt;
            var filePath = Path.Combine(uploadsFolder, uniqueFileName);
            using (var fileStream = new FileStream(filePath, FileMode.Create))
            {
                await file.CopyToAsync(fileStream);
            }
            return Json(ApiResponse.Ok("Document uploaded successfully.", new { filePath = "/uploads/documents/PurchaseOrders/" + uniqueFileName }));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("ConvertOrderToGRN")]
    public async Task<IActionResult> ConvertOrderToGRN(int id)
    {
        try
        {
            var grn = await _purchaseService.ConvertOrderToGRNAsync(id);
            return Json(ApiResponse.Ok($"Purchase Order converted to Goods Receipt Note '{grn.GRNNumber}' successfully.", grn));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("ConvertOrderToInvoice")]
    public async Task<IActionResult> ConvertOrderToInvoice(int id)
    {
        try
        {
            var invoice = await _purchaseService.ConvertOrderToInvoiceAsync(id);
            return Json(ApiResponse.Ok($"Purchase Order converted to Purchase Invoice '{invoice.InvoiceNumber}' successfully.", invoice));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("ConvertGRNToInvoice")]
    public async Task<IActionResult> ConvertGRNToInvoice(int id)
    {
        try
        {
            var invoice = await _purchaseService.ConvertGRNToInvoiceAsync(id);
            return Json(ApiResponse.Ok($"Goods Receipt Note converted to Purchase Invoice '{invoice.InvoiceNumber}' successfully.", invoice));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    // --- Goods Receipt Note (GRN) ---
    [HttpGet("GRN")]
    public async Task<IActionResult> GRN()
    {
        var list = await _purchaseService.GetGRNsAsync();
        return View(await BuildPageModel(list));
    }

    [HttpPost("SaveGRN")]
    public async Task<IActionResult> SaveGRN([FromBody] GoodsReceiptNote grn)
    {
        if (!ModelState.IsValid)
        {
            return Json(ApiResponse.Fail("Please correct the highlighted validation errors.", GetModelStateErrors()));
        }

        try
        {
            var saved = await _purchaseService.SaveGRNAsync(grn);
            return Json(ApiResponse.Ok("Goods Receipt Note saved successfully.", saved));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("DeleteGRN")]
    public async Task<IActionResult> DeleteGRN(int id)
    {
        var (success, msg) = await _purchaseService.DeleteGRNAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Purchase Invoice ---
    [HttpGet("Invoice")]
    public async Task<IActionResult> Invoice()
    {
        var list = await _purchaseService.GetInvoicesAsync();
        return View(await BuildPageModel(list));
    }

    [HttpPost("SaveInvoice")]
    public async Task<IActionResult> SaveInvoice([FromBody] PurchaseInvoice invoice)
    {
        invoice.Supplier = null;
        if (invoice.Items != null)
        {
            foreach (var item in invoice.Items)
            {
                item.Product = null;
                item.PurchaseInvoice = null;
            }
        }

        foreach (var key in ModelState.Keys.Where(k => k.Contains("ProductName", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            ModelState.Remove(key);
        }

        if (!ModelState.IsValid)
        {
            return Json(ApiResponse.Fail("Please correct the validation errors.", GetModelStateErrors()));
        }

        try
        {
            if (invoice.Id == 0)
            {
                invoice.InvoiceNumber = await _masterService.ReserveNextBillNumberAsync("purchase");
            }

            await _purchaseService.SaveInvoiceAsync(invoice);
            return Json(ApiResponse.Ok("Purchase Invoice saved successfully.", new { invoiceNumber = invoice.InvoiceNumber, id = invoice.Id }));
        }
        catch (Exception ex)
        {
            var message = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
            return Json(ApiResponse.Fail(message));
        }
    }

    [HttpGet("GetInvoice/{id}")]
    public async Task<IActionResult> GetInvoice(int id)
    {
        var invoice = await _purchaseService.GetInvoiceByIdAsync(id);
        if (invoice == null) return NotFound(ApiResponse.Fail("Purchase Invoice not found."));
        return Json(invoice);
    }

    [HttpPost("DeleteInvoice")]
    public async Task<IActionResult> DeleteInvoice(int id)
    {
        var (success, msg) = await _purchaseService.DeleteInvoiceAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Purchase Return ---
    [HttpGet("Return")]
    public async Task<IActionResult> Return()
    {
        var list = await _purchaseService.GetReturnsAsync();
        return View(await BuildPageModel(list));
    }

    [HttpPost("SaveReturn")]
    public async Task<IActionResult> SaveReturn([FromBody] PurchaseReturn purchaseReturn)
    {
        if (!ModelState.IsValid)
        {
            return Json(ApiResponse.Fail("Please correct the highlighted validation errors.", GetModelStateErrors()));
        }

        try
        {
            var saved = await _purchaseService.SaveReturnAsync(purchaseReturn);
            return Json(ApiResponse.Ok("Purchase Return saved successfully.", saved));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("DeleteReturn")]
    public async Task<IActionResult> DeleteReturn(int id)
    {
        var (success, msg) = await _purchaseService.DeleteReturnAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    [HttpGet("GetOrder/{id}")]
    public async Task<IActionResult> GetOrder(int id)
    {
        var order = await _purchaseService.GetPurchaseOrderByIdAsync(id);
        if (order == null) return NotFound(ApiResponse.Fail("Purchase Order not found."));
        return Json(order);
    }

    [HttpGet("GetGRN/{id}")]
    public async Task<IActionResult> GetGRN(int id)
    {
        var item = await _purchaseService.GetGRNByIdAsync(id);
        if (item == null) return NotFound(ApiResponse.Fail("Goods Receipt Note not found."));
        return Json(item);
    }

    [HttpGet("GetReturn/{id}")]
    public async Task<IActionResult> GetReturn(int id)
    {
        var item = await _purchaseService.GetReturnByIdAsync(id);
        if (item == null) return NotFound(ApiResponse.Fail("Purchase Return not found."));
        return Json(item);
    }

    [HttpGet("GetInvoicesBySupplier/{supplierId}")]
    public async Task<IActionResult> GetInvoicesBySupplier(int supplierId)
    {
        var list = await _purchaseService.GetInvoicesBySupplierIdAsync(supplierId);
        return Json(list.Select(i => new { id = i.Id, invoiceNumber = i.InvoiceNumber, invoiceDate = i.InvoiceDate.ToString("dd-MM-yyyy"), grandTotal = i.GrandTotal, balanceAmount = i.BalanceAmount }));
    }

    [HttpGet("GetOrdersBySupplier/{supplierId}")]
    public async Task<IActionResult> GetOrdersBySupplier(int supplierId)
    {
        var list = await _purchaseService.GetOrdersBySupplierIdAsync(supplierId);
        return Json(list.Select(o => new { id = o.Id, orderNumber = o.OrderNumber, orderDate = o.OrderDate.ToString("dd-MM-yyyy"), grandTotal = o.GrandTotal, status = o.Status }));
    }

    [HttpGet("GetGRNsBySupplier/{supplierId}")]
    public async Task<IActionResult> GetGRNsBySupplier(int supplierId)
    {
        var list = await _purchaseService.GetGRNsBySupplierIdAsync(supplierId);
        return Json(list.Select(g => new { id = g.Id, grnNumber = g.GRNNumber, grnDate = g.GRNDate.ToString("dd-MM-yyyy"), grandTotal = g.GrandTotal, status = g.Status }));
    }

    [HttpGet("GetOrderPendingItemsForReceipt/{orderId}")]
    public async Task<IActionResult> GetOrderPendingItemsForReceipt(int orderId)
    {
        var list = await _purchaseService.GetOrderPendingItemsForReceiptAsync(orderId);
        return Json(list);
    }

    [HttpGet("GetInvoiceItemsForReturn/{invoiceId}")]
    public async Task<IActionResult> GetInvoiceItemsForReturn(int invoiceId)
    {
        var list = await _purchaseService.GetReturnableInvoiceItemsAsync(invoiceId);
        return Json(list);
    }

    [HttpPost("ProcessUploadedProducts")]
    public async Task<IActionResult> ProcessUploadedProducts([FromBody] List<UploadedProductItemDto> items)
    {
        if (items == null || !items.Any())
        {
            return Json(new { success = false, message = "No items parsed from image." });
        }

        try
        {
            var resultList = new List<object>();
            
            // Get all active categories, brands, units, warehouses for lookups
            var categories = await _masterService.GetCategoriesAsync();
            var brands = await _masterService.GetBrandsAsync();
            var units = await _masterService.GetUnitsAsync();
            var warehouses = await _masterService.GetWarehousesAsync();
            var products = await _masterService.GetProductsAsync();

            // Ensure we have a default warehouse, brand, unit
            var defaultWarehouse = warehouses.FirstOrDefault() ?? new Warehouse { WarehouseCode = "MAIN-WH", WarehouseName = "Main Central Warehouse" };
            if (defaultWarehouse.Id == 0)
            {
                defaultWarehouse = await _masterService.SaveWarehouseAsync(defaultWarehouse);
            }

            var defaultBrand = brands.FirstOrDefault(b => b.BrandName == "Generic") ?? new Brand { BrandName = "Generic" };
            if (defaultBrand.Id == 0)
            {
                defaultBrand = await _masterService.SaveBrandAsync(defaultBrand);
            }

            var defaultUnit = units.FirstOrDefault(u => u.UnitSymbol == "PCS") ?? new Unit { UnitName = "Pieces", UnitSymbol = "PCS" };
            if (defaultUnit.Id == 0)
            {
                defaultUnit = await _masterService.SaveUnitAsync(defaultUnit);
            }

            foreach (var item in items)
            {
                var name = item.ProductName.Trim();
                if (string.IsNullOrEmpty(name)) continue;

                // Check if product exists (case-insensitive)
                var product = products.FirstOrDefault(p => p.ProductName.Equals(name, StringComparison.OrdinalIgnoreCase) && p.IsActive);

                if (product == null)
                {
                    // Determine Category name based on description
                    var categoryName = "General";
                    var lowerName = name.ToLowerInvariant();
                    if (lowerName.Contains("spanner") || lowerName.Contains("ring") || lowerName.Contains("sp r/s") || lowerName.Contains("wrench") || lowerName.Contains("sp "))
                    {
                        categoryName = "Spanners & Wrenches";
                    }
                    else if (lowerName.Contains("drill") || lowerName.Contains("hammer bit") || lowerName.Contains("bit") || lowerName.Contains("sds"))
                    {
                        categoryName = "Drill & Hammer Bits";
                    }
                    else if (lowerName.Contains("power tool") || lowerName.Contains("drill machine") || lowerName.Contains("saw"))
                    {
                        categoryName = "Power Tools";
                    }
                    else if (lowerName.Contains("hammer") || lowerName.Contains("pliers") || lowerName.Contains("screwdriver"))
                    {
                        categoryName = "Hand Tools";
                    }

                    var category = categories.FirstOrDefault(c => c.CategoryName.Equals(categoryName, StringComparison.OrdinalIgnoreCase));
                    if (category == null)
                    {
                        category = new Category { CategoryName = categoryName };
                        category = await _masterService.SaveCategoryAsync(category);
                        categories = await _masterService.GetCategoriesAsync(); // Refresh list
                    }

                    // Determine Brand from name (e.g. Venus, ALKO PLUS, Ultra Touch)
                    var brandName = "Generic";
                    if (lowerName.Contains("venus")) brandName = "Venus";
                    else if (lowerName.Contains("alko plus")) brandName = "ALKO PLUS";
                    else if (lowerName.Contains("ultra touch")) brandName = "Ultra Touch";
                    else if (lowerName.Contains("saw master")) brandName = "Saw Master";
                    else if (lowerName.Contains("hi-smart")) brandName = "Hi-Smart";

                    var brand = brands.FirstOrDefault(b => b.BrandName.Equals(brandName, StringComparison.OrdinalIgnoreCase));
                    if (brand == null)
                    {
                        brand = new Brand { BrandName = brandName };
                        brand = await _masterService.SaveBrandAsync(brand);
                        brands = await _masterService.GetBrandsAsync(); // Refresh list
                    }

                    // Create the new product
                    var nextId = products.Count + 1;
                    product = new Product
                    {
                        ProductCode = $"PRD{DateTime.Now:yyyy}{nextId:0000}",
                        ProductName = name,
                        CategoryId = category.Id,
                        BrandId = brand.Id,
                        UnitId = defaultUnit.Id,
                        WarehouseId = defaultWarehouse.Id,
                        PurchasePrice = item.Rate,
                        SalesPrice = Math.Round(item.Rate * 1.25m, 2), // 25% markup
                        MRP = Math.Round(item.Rate * 1.30m, 2),        // 30% markup
                        GSTPercentage = 18,                            // Default GST
                        OpeningStock = 0,
                        CurrentStock = 0,
                        IsActive = true
                    };

                    product = await _masterService.SaveProductAsync(product);
                    products = await _masterService.GetProductsAsync(); // Refresh list
                }

                resultList.Add(new
                {
                    productId = product.Id,
                    productName = product.ProductName,
                    categoryId = product.CategoryId,
                    rate = product.PurchasePrice,
                    qty = item.Qty
                });
            }

            return Json(new { success = true, items = resultList });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }
}

public class UploadedProductItemDto
{
    public string ProductName { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public decimal Rate { get; set; }
}
