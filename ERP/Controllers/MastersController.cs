using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Filters;
using ERP.Interfaces;
using ERP.Models;
using ERP.ViewModels;

namespace ERP.Controllers;

[Authorize]
[Permission("Masters", "View")]
[Route("Masters")]
public class MastersController : Controller
{
    private readonly IMasterService _masterService;
    private readonly ICompanyContext _companyContext;
    private readonly IBarcodeService? _barcodeService;

    public MastersController(IMasterService masterService, ICompanyContext companyContext, IBarcodeService? barcodeService = null)
    {
        _masterService = masterService;
        _companyContext = companyContext;
        _barcodeService = barcodeService;
    }

    private bool IsAjaxRequest() =>
        Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
        Request.Headers["Accept"].ToString().Contains("application/json") ||
        Request.ContentType?.Contains("application/json") == true;

    private Dictionary<string, string> GetModelStateErrors() =>
        ModelState.Where(x => x.Value?.Errors.Count > 0)
                  .ToDictionary(
                      k => k.Key,
                      v => v.Value!.Errors.First().ErrorMessage
                  );

    private bool TryValidate(object model)
    {
        ModelState.Clear();
        if (ObjectValidator != null)
        {
            return TryValidateModel(model);
        }
        var validationContext = new System.ComponentModel.DataAnnotations.ValidationContext(model, null, null);
        var validationResults = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        var isValid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(model, validationContext, validationResults, validateAllProperties: true);
        if (!isValid)
        {
            foreach (var vr in validationResults)
            {
                var memberName = vr.MemberNames.FirstOrDefault() ?? string.Empty;
                ModelState.AddModelError(memberName, vr.ErrorMessage ?? "Validation error");
            }
        }
        return isValid;
    }

    // --- Company ---
    [HttpGet("Company")]
    public async Task<IActionResult> Company()
    {
        var company = await _masterService.GetCompanyAsync() ?? new Company();
        return View(company);
    }

    [HttpPost("Company")]
    public async Task<IActionResult> SaveCompany([FromForm] Company company)
    {
        var isSuperAdmin = User.IsInRole("Super Admin");
        var currentCompanyId = _companyContext.CurrentCompanyId;
        if (!isSuperAdmin)
        {
            if (!currentCompanyId.HasValue || company.Id != currentCompanyId.Value)
            {
                if (IsAjaxRequest())
                    return Json(ApiResponse.Fail("Access Denied: You do not have permission to modify another company's profile."));
                if (TempData != null) TempData["Error"] = "Access Denied: You do not have permission to modify another company's profile.";
                return Forbid();
            }
        }

        if (!ModelState.IsValid)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Please correct the validation errors.", GetModelStateErrors()));
            return View(company);
        }

        try
        {
            await _masterService.SaveCompanyAsync(company);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Company details saved successfully.", company));
            TempData["Success"] = "Company details saved successfully.";
            return RedirectToAction(nameof(Company));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return View(company);
        }
    }

    // --- Customer ---
    [HttpGet("Customer")]
    public async Task<IActionResult> Customer()
    {
        var list = await _masterService.GetCustomersAsync();
        return View(new CustomerPageViewModel
        {
            Customers = list,
            States = ERP.Helpers.GstHelper.GetStandardIndianStates()
        });
    }

    [HttpPost("SaveCustomer")]
    public async Task<IActionResult> SaveCustomer([FromForm(Name = "Form")] CustomerInputModel? form, [FromForm(Name = "")] CustomerInputModel? model)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.CustomerCode))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.CustomerCode) ? model : (form ?? model ?? new CustomerInputModel()));
        
        if (!TryValidate(input))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Please correct the validation errors.", GetModelStateErrors()));
            TempData["Error"] = "Failed to save customer. Check inputs.";
            return RedirectToAction(nameof(Customer));
        }

        try
        {
            var customer = new Customer
            {
                Id = input.Id,
                CustomerCode = input.CustomerCode,
                CustomerName = input.CustomerName,
                ContactPerson = input.ContactPerson,
                MobileNumber = input.MobileNumber,
                Email = input.Email,
                GSTNumber = input.GSTNumber,
                Address = input.Address,
                City = input.City,
                State = input.State,
                CreditLimit = input.CreditLimit,
                OpeningBalance = input.OpeningBalance,
                BalanceType = input.BalanceType,
                IsActive = input.IsActive
            };
            var saved = await _masterService.SaveCustomerAsync(customer);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Customer saved successfully.", saved));
            TempData["Success"] = "Customer saved successfully.";
            return RedirectToAction(nameof(Customer));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Customer));
        }
    }

    [HttpPost("DeleteCustomer")]
    public async Task<IActionResult> DeleteCustomer(int id)
    {
        var (success, msg) = await _masterService.DeleteCustomerAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Supplier ---
    [HttpGet("Supplier")]
    public async Task<IActionResult> Supplier()
    {
        var list = await _masterService.GetSuppliersAsync();
        return View(new SupplierPageViewModel
        {
            Suppliers = list,
            States = ERP.Helpers.GstHelper.GetStandardIndianStates()
        });
    }

    [HttpPost("SaveSupplier")]
    public async Task<IActionResult> SaveSupplier([FromForm(Name = "Form")] SupplierInputModel? form, [FromForm(Name = "")] SupplierInputModel? model)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.SupplierCode))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.SupplierCode) ? model : (form ?? model ?? new SupplierInputModel()));
        
        if (!TryValidate(input))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Please correct the validation errors.", GetModelStateErrors()));
            TempData["Error"] = "Failed to save supplier. Check inputs.";
            return RedirectToAction(nameof(Supplier));
        }

        try
        {
            var supplier = new Supplier
            {
                Id = input.Id,
                SupplierCode = input.SupplierCode,
                SupplierName = input.SupplierName,
                ContactPerson = input.ContactPerson,
                Mobile = input.Mobile,
                Email = input.Email,
                GSTNumber = input.GSTNumber,
                Address = input.Address,
                City = input.City,
                State = input.State,
                OpeningBalance = input.OpeningBalance,
                BalanceType = input.BalanceType,
                IsActive = input.IsActive
            };
            var saved = await _masterService.SaveSupplierAsync(supplier);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Supplier saved successfully.", saved));
            TempData["Success"] = "Supplier saved successfully.";
            return RedirectToAction(nameof(Supplier));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Supplier));
        }
    }

    [HttpPost("DeleteSupplier")]
    public async Task<IActionResult> DeleteSupplier(int id)
    {
        var (success, msg) = await _masterService.DeleteSupplierAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Product ---
    [HttpGet("Product")]
    public async Task<IActionResult> Product()
    {
        var list = await _masterService.GetProductsAsync();
        var categories = await _masterService.GetCategoriesAsync();
        var brands = await _masterService.GetBrandsAsync();
        var units = await _masterService.GetUnitsAsync();
        var warehouses = await _masterService.GetWarehousesAsync();
        var taxes = await _masterService.GetTaxesAsync();
        var barcodeSettings = _barcodeService != null
            ? await _barcodeService.GetSettingsAsync()
            : new BarcodeProductSettingsModel();

        var model = new ProductPageViewModel
        {
            Products = list,
            Categories = categories,
            Brands = brands,
            Units = units,
            Warehouses = warehouses,
            Taxes = taxes,
            BarcodeSettings = barcodeSettings,
            ProductEditLookups = list.Select(p =>
            {
                var primaryBarcode = p.Barcodes?
                    .Where(b => b.IsActive)
                    .OrderByDescending(b => b.IsPrimary)
                    .ThenBy(b => b.Id)
                    .FirstOrDefault();

                return new ProductEditLookupViewModel
                {
                    Id = p.Id,
                    ProductCode = p.ProductCode,
                    ProductName = p.ProductName,
                    CategoryId = p.CategoryId ?? categories.FirstOrDefault()?.Id,
                    BrandId = p.BrandId ?? brands.FirstOrDefault()?.Id,
                    UnitId = p.UnitId ?? units.FirstOrDefault()?.Id,
                    WarehouseId = p.WarehouseId ?? warehouses.FirstOrDefault()?.Id,
                    TaxId = p.TaxId ?? taxes.FirstOrDefault(t => t.TaxPercentage == p.GSTPercentage)?.Id,
                    PurchasePrice = p.PurchasePrice,
                    SalesPrice = p.SalesPrice,
                    MRP = p.MRP,
                    GSTPercentage = p.GSTPercentage,
                    MinimumStock = p.MinimumStock,
                    ReorderLevel = p.ReorderLevel,
                    Description = p.Description,
                    DocumentPath = p.DocumentPath,
                    HSNCode = p.HSNCode,
                    Barcode = primaryBarcode?.BarcodeValue ?? p.Barcode,
                    BarcodeType = primaryBarcode?.BarcodeType ?? barcodeSettings.DefaultBarcodeFormat,
                    IsBarcodeEnabled = p.IsBarcodeEnabled
                };
            }).ToList()
        };
        return View(model);
    }

    [HttpPost("SaveProduct")]
    public async Task<IActionResult> SaveProduct([FromForm(Name = "Form")] ProductInputModel? form, [FromForm(Name = "")] ProductInputModel? model, IFormFile? pdfDocument)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.ProductCode))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.ProductCode) ? model : (form ?? model ?? new ProductInputModel()));
        if (pdfDocument != null && pdfDocument.Length > 0)
        {
            var ext = Path.GetExtension(pdfDocument.FileName).ToLowerInvariant();
            var contentType = pdfDocument.ContentType?.ToLowerInvariant() ?? "";
            if (ext != ".pdf" || (!string.IsNullOrEmpty(contentType) && contentType != "application/pdf"))
            {
                if (IsAjaxRequest())
                    return Json(ApiResponse.Fail("Only PDF documents (.pdf) are allowed for product attachment."));
                TempData["Error"] = "Only PDF documents (.pdf) are allowed.";
                return RedirectToAction(nameof(Product));
            }

            // Verify not an executable binary
            using (var stream = pdfDocument.OpenReadStream())
            {
                var header = new byte[4];
                var bytesRead = stream.Read(header, 0, 4);
                if (bytesRead >= 2 && header[0] == 0x4D && header[1] == 0x5A)
                {
                    if (IsAjaxRequest())
                        return Json(ApiResponse.Fail("Executable files are strictly forbidden."));
                    TempData["Error"] = "Executable files are strictly forbidden.";
                    return RedirectToAction(nameof(Product));
                }
            }

            var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "documents", "Products");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
            var uniqueFileName = Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(pdfDocument.FileName);
            var filePath = Path.Combine(uploadsFolder, uniqueFileName);
            using (var fileStream = new FileStream(filePath, FileMode.Create))
            {
                await pdfDocument.CopyToAsync(fileStream);
            }
            input.DocumentPath = "/uploads/documents/Products/" + uniqueFileName;
        }

        if (!TryValidate(input))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Please correct the validation errors.", GetModelStateErrors()));
            TempData["Error"] = "Failed to save product. Check inputs.";
            return RedirectToAction(nameof(Product));
        }

        try
        {
            var product = new Product
            {
                Id = input.Id,
                ProductCode = input.ProductCode,
                ProductName = input.ProductName,
                CategoryId = input.CategoryId,
                BrandId = input.BrandId,
                UnitId = input.UnitId,
                WarehouseId = input.WarehouseId,
                TaxId = input.TaxId,
                HSNCode = input.HSNCode,
                Barcode = input.Barcode,
                IsBarcodeEnabled = input.IsBarcodeEnabled,
                PurchasePrice = input.PurchasePrice,
                SalesPrice = input.SalesPrice,
                MRP = input.MRP,
                GSTPercentage = input.GSTPercentage,
                MinimumStock = input.MinimumStock,
                ReorderLevel = input.ReorderLevel,
                Description = input.Description,
                DocumentPath = input.DocumentPath,
                IsActive = input.IsActive
            };
            var saved = await _masterService.SaveProductAsync(product, input.BarcodeType);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Product saved successfully.", saved));
            TempData["Success"] = "Product saved successfully.";
            return RedirectToAction(nameof(Product));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Product));
        }
    }

    [HttpPost("DeleteProduct")]
    public async Task<IActionResult> DeleteProduct(int id)
    {
        var (success, msg) = await _masterService.DeleteProductAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    [HttpGet("DownloadProductTemplate")]
    public IActionResult DownloadProductTemplate()
    {
        var templateData = new[]
        {
            new
            {
                ProductCode = "PROD001",
                ProductName = "Chainsaw Model X",
                Category = "Chainsaw",
                Brand = "BrandA",
                Unit = "Pcs",
                Warehouse = "Main Warehouse",
                HSNCode = "8467",
                Barcode = "123456789",
                PurchasePrice = 12000.00,
                SalesPrice = 15000.00,
                MRP = 16000.00,
                Discount = 500.00,
                GSTPercentage = 18.00,
                OpeningStock = 10,
                MinimumStock = 2,
                MaximumStock = 20,
                ReorderLevel = 5,
                Description = "Heavy duty chainsaw"
            },
            new
            {
                ProductCode = "PROD002",
                ProductName = "Powertool Drill Y",
                Category = "Powertool",
                Brand = "BrandB",
                Unit = "Pcs",
                Warehouse = "Main Warehouse",
                HSNCode = "8459",
                Barcode = "987654321",
                PurchasePrice = 3500.00,
                SalesPrice = 4500.00,
                MRP = 5000.00,
                Discount = 200.00,
                GSTPercentage = 12.00,
                OpeningStock = 25,
                MinimumStock = 5,
                MaximumStock = 50,
                ReorderLevel = 10,
                Description = "12V cordless drill"
            }
        };

        var memoryStream = new System.IO.MemoryStream();
        MiniExcelLibs.MiniExcel.SaveAs(memoryStream, templateData);
        memoryStream.Seek(0, System.IO.SeekOrigin.Begin);
        
        return File(memoryStream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Product_Bulk_Upload_Template.xlsx");
    }

    [HttpPost("BulkUploadProducts")]
    public async Task<IActionResult> BulkUploadProducts(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            return Json(ApiResponse.Fail("Please select a valid Excel file."));
        }

        var ext = System.IO.Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".xls"))
        {
            return Json(ApiResponse.Fail("Only Excel files (.xlsx, .xls) are supported."));
        }

        try
        {
            using var stream = file.OpenReadStream();
            var (successCount, errors) = await _masterService.BulkUploadProductsAsync(stream);

            if (errors.Any())
            {
                return Json(new { 
                    success = false, 
                    message = $"{successCount} products uploaded, but there were some errors.", 
                    errors = errors 
                });
            }

            return Json(ApiResponse.Ok($"Successfully uploaded {successCount} products."));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail("An error occurred: " + ex.Message));
        }
    }

    [Authorize(Roles = "Super Admin")]
    [HttpPost("ClearAllProductData")]
    public async Task<IActionResult> ClearAllProductData()
    {
        try
        {
            await _masterService.ClearAllProductDataAsync();
            return Json(ApiResponse.Ok("All product related data has been cleared successfully."));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail("An error occurred: " + ex.Message));
        }
    }

    [HttpPost("PreviewImport")]
    public async Task<IActionResult> PreviewImport(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            return Json(ApiResponse.Fail("Please select a valid Excel or PDF file."));
        }

        var ext = System.IO.Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".xls" or ".pdf"))
        {
            return Json(ApiResponse.Fail("Only Excel (.xlsx, .xls) and PDF (.pdf) files are supported."));
        }

        try
        {
            using var stream = file.OpenReadStream();
            var items = await _masterService.PreviewImportAsync(stream, ext);
            
            var categories = await _masterService.GetCategoriesAsync();
            var brands = await _masterService.GetBrandsAsync();
            var units = await _masterService.GetUnitsAsync();
            var warehouses = await _masterService.GetWarehousesAsync();
            
            return Json(new { 
                success = true, 
                items = items,
                categories = categories.Select(c => c.CategoryName).ToList(),
                brands = brands.Select(b => b.BrandName).ToList(),
                units = units.Select(u => u.UnitSymbol).ToList(),
                warehouses = warehouses.Select(w => w.WarehouseName).ToList()
            });
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail("An error occurred during parsing: " + ex.Message));
        }
    }

    [HttpPost("CommitImport")]
    public async Task<IActionResult> CommitImport([FromBody] List<ImportProductCommitDto> items)
    {
        if (items == null || !items.Any())
        {
            return Json(ApiResponse.Fail("No products provided for import."));
        }

        try
        {
            var list = await _masterService.CommitImportAsync(items);
            return Json(ApiResponse.Ok($"Successfully imported/updated {list.Count} products.", list));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail("An error occurred during import: " + ex.Message));
        }
    }

    // --- Category ---
    [HttpGet("Category")]
    public async Task<IActionResult> Category()
    {
        var list = await _masterService.GetCategoriesAsync();
        return View(new CategoryPageViewModel
        {
            Categories = list,
            ParentCategories = list.Where(c => c.IsActive).ToList()
        });
    }

    [HttpPost("SaveCategory")]
    public async Task<IActionResult> SaveCategory([FromForm(Name = "Form")] CategoryInputModel? form, [FromForm(Name = "")] CategoryInputModel? model, [FromForm] Category? legacyCategory)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.CategoryName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.CategoryName) ? model : (form ?? model));
        var categoryName = (!string.IsNullOrWhiteSpace(input?.CategoryName) ? input.CategoryName : legacyCategory?.CategoryName) ?? string.Empty;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyCategory?.Id ?? 0);
        var description = input?.Description ?? legacyCategory?.Description;
        var parentCategoryId = (input?.ParentCategoryId > 0 ? input.ParentCategoryId : legacyCategory?.ParentCategoryId);

        if (string.IsNullOrWhiteSpace(categoryName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Category name is required."));
            TempData["Error"] = "Category name is required.";
            return RedirectToAction(nameof(Category));
        }

        try
        {
            var category = new Category
            {
                Id = id,
                CategoryName = categoryName,
                Description = description,
                ParentCategoryId = parentCategoryId > 0 ? parentCategoryId : null
            };
            var saved = await _masterService.SaveCategoryAsync(category);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Category saved successfully.", saved));
            TempData["Success"] = "Category saved successfully.";
            return RedirectToAction(nameof(Category));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Category));
        }
    }

    [HttpPost("DeleteCategory")]
    public async Task<IActionResult> DeleteCategory(int id)
    {
        var (success, msg) = await _masterService.DeleteCategoryAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Brand ---
    [HttpGet("Brand")]
    public async Task<IActionResult> Brand()
    {
        var list = await _masterService.GetBrandsAsync();
        return View(new BrandPageViewModel { Brands = list });
    }

    [HttpPost("SaveBrand")]
    public async Task<IActionResult> SaveBrand([FromForm(Name = "Form")] BrandInputModel? form, [FromForm(Name = "")] BrandInputModel? model, [FromForm] Brand? legacyBrand)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.BrandName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.BrandName) ? model : (form ?? model));
        var brandName = (!string.IsNullOrWhiteSpace(input?.BrandName) ? input.BrandName : legacyBrand?.BrandName) ?? string.Empty;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyBrand?.Id ?? 0);
        var description = input?.Description ?? legacyBrand?.Description;

        if (string.IsNullOrWhiteSpace(brandName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Brand name is required."));
            TempData["Error"] = "Brand name is required.";
            return RedirectToAction(nameof(Brand));
        }

        try
        {
            var brand = new Brand
            {
                Id = id,
                BrandName = brandName,
                Description = description
            };
            var saved = await _masterService.SaveBrandAsync(brand);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Brand saved successfully.", saved));
            TempData["Success"] = "Brand saved successfully.";
            return RedirectToAction(nameof(Brand));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Brand));
        }
    }

    [HttpPost("DeleteBrand")]
    public async Task<IActionResult> DeleteBrand(int id)
    {
        var (success, msg) = await _masterService.DeleteBrandAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Unit ---
    [HttpGet("Unit")]
    public async Task<IActionResult> Unit()
    {
        var list = await _masterService.GetUnitsAsync();
        return View(new UnitPageViewModel { Units = list });
    }

    [HttpPost("SaveUnit")]
    public async Task<IActionResult> SaveUnit([FromForm(Name = "Form")] UnitInputModel? form, [FromForm(Name = "")] UnitInputModel? model, [FromForm] Unit? legacyUnit)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.UnitName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.UnitName) ? model : (form ?? model));
        var unitName = (!string.IsNullOrWhiteSpace(input?.UnitName) ? input.UnitName : legacyUnit?.UnitName) ?? string.Empty;
        var unitSymbol = (!string.IsNullOrWhiteSpace(input?.UnitSymbol) ? input.UnitSymbol : legacyUnit?.UnitSymbol) ?? string.Empty;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyUnit?.Id ?? 0);
        var description = input?.Description ?? legacyUnit?.Description;

        if (string.IsNullOrWhiteSpace(unitName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Unit name is required."));
            TempData["Error"] = "Unit name is required.";
            return RedirectToAction(nameof(Unit));
        }

        try
        {
            var unit = new Unit
            {
                Id = id,
                UnitName = unitName,
                UnitSymbol = unitSymbol,
                Description = description
            };
            var saved = await _masterService.SaveUnitAsync(unit);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Unit saved successfully.", saved));
            TempData["Success"] = "Unit saved successfully.";
            return RedirectToAction(nameof(Unit));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Unit));
        }
    }

    [HttpPost("DeleteUnit")]
    public async Task<IActionResult> DeleteUnit(int id)
    {
        var (success, msg) = await _masterService.DeleteUnitAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Warehouse ---
    [HttpGet("Warehouse")]
    public async Task<IActionResult> Warehouse()
    {
        var list = await _masterService.GetWarehousesAsync();
        return View(new WarehousePageViewModel { Warehouses = list });
    }

    [HttpPost("SaveWarehouse")]
    public async Task<IActionResult> SaveWarehouse([FromForm(Name = "Form")] WarehouseInputModel? form, [FromForm(Name = "")] WarehouseInputModel? model)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.WarehouseCode))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.WarehouseCode) ? model : (form ?? model ?? new WarehouseInputModel()));
        
        if (!TryValidate(input))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Please correct the validation errors.", GetModelStateErrors()));
            TempData["Error"] = "Failed to save warehouse. Check inputs.";
            return RedirectToAction(nameof(Warehouse));
        }

        try
        {
            var warehouse = new Warehouse
            {
                Id = input.Id,
                WarehouseCode = input.WarehouseCode,
                WarehouseName = input.WarehouseName,
                Address = input.Address,
                City = input.City,
                State = input.State,
                Phone = input.Phone,
                IsActive = input.IsActive
            };
            var saved = await _masterService.SaveWarehouseAsync(warehouse);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Warehouse saved successfully.", saved));
            TempData["Success"] = "Warehouse saved successfully.";
            return RedirectToAction(nameof(Warehouse));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Warehouse));
        }
    }

    [HttpPost("DeleteWarehouse")]
    public async Task<IActionResult> DeleteWarehouse(int id)
    {
        var (success, msg) = await _masterService.DeleteWarehouseAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Department ---
    [HttpGet("Department")]
    public async Task<IActionResult> Department()
    {
        var list = await _masterService.GetDepartmentsAsync();
        return View(new DepartmentPageViewModel { Departments = list });
    }

    [HttpPost("SaveDepartment")]
    public async Task<IActionResult> SaveDepartment([FromForm(Name = "Form")] DepartmentInputModel? form, [FromForm(Name = "")] DepartmentInputModel? model, [FromForm] Department? legacyDept)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.DepartmentName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.DepartmentName) ? model : (form ?? model));
        var deptName = (!string.IsNullOrWhiteSpace(input?.DepartmentName) ? input.DepartmentName : legacyDept?.DepartmentName) ?? string.Empty;
        var deptCode = (!string.IsNullOrWhiteSpace(input?.DepartmentCode) ? input.DepartmentCode : legacyDept?.DepartmentCode);
        var id = (input != null && input.Id != 0) ? input.Id : (legacyDept?.Id ?? 0);
        var description = input?.Description ?? legacyDept?.Description;

        if (string.IsNullOrWhiteSpace(deptName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Department name is required."));
            TempData["Error"] = "Department name is required.";
            return RedirectToAction(nameof(Department));
        }

        try
        {
            var dept = new Department
            {
                Id = id,
                DepartmentCode = deptCode,
                DepartmentName = deptName,
                Description = description
            };
            var saved = await _masterService.SaveDepartmentAsync(dept);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Department saved successfully.", saved));
            TempData["Success"] = "Department saved successfully.";
            return RedirectToAction(nameof(Department));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Department));
        }
    }

    [HttpPost("DeleteDepartment")]
    public async Task<IActionResult> DeleteDepartment(int id)
    {
        var (success, msg) = await _masterService.DeleteDepartmentAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Designation ---
    [HttpGet("Designation")]
    public async Task<IActionResult> Designation()
    {
        var list = await _masterService.GetDesignationsAsync();
        return View(new DesignationPageViewModel { Designations = list });
    }

    [HttpPost("SaveDesignation")]
    public async Task<IActionResult> SaveDesignation([FromForm(Name = "Form")] DesignationInputModel? form, [FromForm(Name = "")] DesignationInputModel? model, [FromForm] Designation? legacyDesig)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.DesignationName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.DesignationName) ? model : (form ?? model));
        var desigName = (!string.IsNullOrWhiteSpace(input?.DesignationName) ? input.DesignationName : legacyDesig?.DesignationName) ?? string.Empty;
        var desigCode = (!string.IsNullOrWhiteSpace(input?.DesignationCode) ? input.DesignationCode : legacyDesig?.DesignationCode);
        var id = (input != null && input.Id != 0) ? input.Id : (legacyDesig?.Id ?? 0);
        var description = input?.Description ?? legacyDesig?.Description;

        if (string.IsNullOrWhiteSpace(desigName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Designation name is required."));
            TempData["Error"] = "Designation name is required.";
            return RedirectToAction(nameof(Designation));
        }

        try
        {
            var desig = new Designation
            {
                Id = id,
                DesignationCode = desigCode,
                DesignationName = desigName,
                Description = description
            };
            var saved = await _masterService.SaveDesignationAsync(desig);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Designation saved successfully.", saved));
            TempData["Success"] = "Designation saved successfully.";
            return RedirectToAction(nameof(Designation));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Designation));
        }
    }

    [HttpPost("DeleteDesignation")]
    public async Task<IActionResult> DeleteDesignation(int id)
    {
        var (success, msg) = await _masterService.DeleteDesignationAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Employee ---
    [HttpGet("Employee")]
    public async Task<IActionResult> Employee()
    {
        var list = await _masterService.GetEmployeesAsync();
        var departments = await _masterService.GetDepartmentsAsync();
        var designations = await _masterService.GetDesignationsAsync();
        return View(new EmployeePageViewModel
        {
            Employees = list,
            Departments = departments,
            Designations = designations
        });
    }

    [HttpPost("SaveEmployee")]
    public async Task<IActionResult> SaveEmployee([FromForm(Name = "Form")] EmployeeInputModel? form, [FromForm(Name = "")] EmployeeInputModel? model, [FromForm] Employee? legacyEmployee)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.EmployeeCode))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.EmployeeCode) ? model : (form ?? model));
        var employeeCode = (!string.IsNullOrWhiteSpace(input?.EmployeeCode) ? input.EmployeeCode : legacyEmployee?.EmployeeCode) ?? string.Empty;
        var employeeName = (!string.IsNullOrWhiteSpace(input?.EmployeeName) ? input.EmployeeName : legacyEmployee?.EmployeeName) ?? string.Empty;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyEmployee?.Id ?? 0);

        if (string.IsNullOrWhiteSpace(employeeCode) || string.IsNullOrWhiteSpace(employeeName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Employee code and name are required."));
            TempData["Error"] = "Employee code and name are required.";
            return RedirectToAction(nameof(Employee));
        }

        try
        {
            var employee = new Employee
            {
                Id = id,
                EmployeeCode = employeeCode,
                EmployeeName = employeeName,
                Designation = input?.Designation ?? legacyEmployee?.Designation,
                Department = input?.Department ?? legacyEmployee?.Department,
                DepartmentId = input?.DepartmentId > 0 ? input.DepartmentId : legacyEmployee?.DepartmentId,
                DesignationId = input?.DesignationId > 0 ? input.DesignationId : legacyEmployee?.DesignationId,
                Mobile = input?.Mobile ?? legacyEmployee?.Mobile,
                Email = input?.Email ?? legacyEmployee?.Email
            };
            var saved = await _masterService.SaveEmployeeAsync(employee);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Employee saved successfully.", saved));
            TempData["Success"] = "Employee saved successfully.";
            return RedirectToAction(nameof(Employee));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Employee));
        }
    }

    [HttpPost("DeleteEmployee")]
    public async Task<IActionResult> DeleteEmployee(int id)
    {
        var (success, msg) = await _masterService.DeleteEmployeeAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Account Group ---
    [HttpGet("AccountGroup")]
    public async Task<IActionResult> AccountGroup()
    {
        var list = await _masterService.GetAccountGroupsAsync();
        return View(new AccountGroupPageViewModel 
        { 
            AccountGroups = list,
            ParentGroups = list.Where(ag => ag.IsActive).ToList()
        });
    }

    [HttpPost("SaveAccountGroup")]
    public async Task<IActionResult> SaveAccountGroup([FromForm(Name = "Form")] AccountGroupInputModel? form, [FromForm(Name = "")] AccountGroupInputModel? model, [FromForm] AccountGroup? legacyGroup)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.GroupName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.GroupName) ? model : (form ?? model));
        var groupName = (!string.IsNullOrWhiteSpace(input?.GroupName) ? input.GroupName : legacyGroup?.GroupName) ?? string.Empty;
        var groupType = (!string.IsNullOrWhiteSpace(input?.GroupType) ? input.GroupType : legacyGroup?.GroupType) ?? "Asset";
        var id = (input != null && input.Id != 0) ? input.Id : (legacyGroup?.Id ?? 0);
        var description = input?.Description ?? legacyGroup?.Description;
        var parentGroupId = (input?.ParentGroupId > 0 ? input.ParentGroupId : legacyGroup?.ParentGroupId);

        if (string.IsNullOrWhiteSpace(groupName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Group name is required."));
            TempData["Error"] = "Group name is required.";
            return RedirectToAction(nameof(AccountGroup));
        }

        try
        {
            var group = new AccountGroup
            {
                Id = id,
                GroupName = groupName,
                GroupType = groupType,
                ParentGroupId = parentGroupId > 0 ? parentGroupId : null,
                Description = description
            };
            var saved = await _masterService.SaveAccountGroupAsync(group);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Account Group saved successfully.", saved));
            TempData["Success"] = "Account Group saved successfully.";
            return RedirectToAction(nameof(AccountGroup));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(AccountGroup));
        }
    }

    [HttpPost("DeleteAccountGroup")]
    public async Task<IActionResult> DeleteAccountGroup(int id)
    {
        var (success, msg) = await _masterService.DeleteAccountGroupAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Ledger ---
    [HttpGet("Ledger")]
    public async Task<IActionResult> Ledger()
    {
        return View(new LedgerPageViewModel
        {
            AccountGroups = await _masterService.GetAccountGroupsAsync(),
            Ledgers = await _masterService.GetLedgersAsync()
        });
    }

    [HttpPost("SaveLedger")]
    public async Task<IActionResult> SaveLedger([FromForm(Name = "Form")] LedgerInputModel? form, [FromForm(Name = "")] LedgerInputModel? model, [FromForm] Ledger? legacyLedger)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.LedgerCode))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.LedgerCode) ? model : (form ?? model));
        var ledgerCode = (!string.IsNullOrWhiteSpace(input?.LedgerCode) ? input.LedgerCode : legacyLedger?.LedgerCode) ?? string.Empty;
        var ledgerName = (!string.IsNullOrWhiteSpace(input?.LedgerName) ? input.LedgerName : legacyLedger?.LedgerName) ?? string.Empty;
        var accountGroupId = (input?.AccountGroupId > 0 ? input.AccountGroupId : legacyLedger?.AccountGroupId) ?? 0;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyLedger?.Id ?? 0);

        if (string.IsNullOrWhiteSpace(ledgerCode) || string.IsNullOrWhiteSpace(ledgerName) || accountGroupId == 0)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Ledger code, name and account group are required."));
            TempData["Error"] = "Ledger code, name and account group are required.";
            return RedirectToAction(nameof(Ledger));
        }

        try
        {
            var ledger = new Ledger
            {
                Id = id,
                LedgerCode = ledgerCode,
                LedgerName = ledgerName,
                AccountGroupId = accountGroupId,
                OpeningBalance = input?.OpeningBalance ?? legacyLedger?.OpeningBalance ?? 0,
                BalanceType = input?.BalanceType ?? legacyLedger?.BalanceType ?? "Debit",
                Notes = input?.Description ?? legacyLedger?.Notes
            };
            var saved = await _masterService.SaveLedgerAsync(ledger);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Ledger saved successfully.", saved));
            TempData["Success"] = "Ledger saved successfully.";
            return RedirectToAction(nameof(Ledger));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Ledger));
        }
    }

    [HttpPost("DeleteLedger")]
    public async Task<IActionResult> DeleteLedger(int id)
    {
        var (success, msg) = await _masterService.DeleteLedgerAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Bank ---
    [HttpGet("Bank")]
    public async Task<IActionResult> Bank()
    {
        return View(new BankPageViewModel
        {
            Ledgers = await _masterService.GetLedgersAsync(),
            Banks = await _masterService.GetBanksAsync()
        });
    }

    [HttpPost("SaveBank")]
    public async Task<IActionResult> SaveBank([FromForm(Name = "Form")] BankInputModel? form, [FromForm(Name = "")] BankInputModel? model, [FromForm] Bank? legacyBank)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.BankName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.BankName) ? model : (form ?? model));
        var bankName = (!string.IsNullOrWhiteSpace(input?.BankName) ? input.BankName : legacyBank?.BankName) ?? string.Empty;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyBank?.Id ?? 0);

        if (string.IsNullOrWhiteSpace(bankName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Bank name is required."));
            TempData["Error"] = "Bank name is required.";
            return RedirectToAction(nameof(Bank));
        }

        try
        {
            var bank = new Bank
            {
                Id = id,
                BankName = bankName,
                BranchName = input?.BranchName ?? legacyBank?.BranchName,
                AccountNumber = input?.AccountNumber ?? legacyBank?.AccountNumber,
                IFSCCode = input?.IFSCCode ?? legacyBank?.IFSCCode,
                LedgerId = input?.LedgerId ?? legacyBank?.LedgerId
            };
            var saved = await _masterService.SaveBankAsync(bank);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Bank saved successfully.", saved));
            TempData["Success"] = "Bank saved successfully.";
            return RedirectToAction(nameof(Bank));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Bank));
        }
    }

    [HttpPost("DeleteBank")]
    public async Task<IActionResult> DeleteBank(int id)
    {
        var (success, msg) = await _masterService.DeleteBankAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Tax ---
    [HttpGet("Tax")]
    public async Task<IActionResult> Tax()
    {
        var list = await _masterService.GetTaxesAsync();
        return View(new TaxPageViewModel { Taxes = list });
    }

    [HttpPost("SaveTax")]
    public async Task<IActionResult> SaveTax([FromForm(Name = "Form")] TaxInputModel? form, [FromForm(Name = "")] TaxInputModel? model, [FromForm] Tax? legacyTax)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.TaxName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.TaxName) ? model : (form ?? model));
        var taxName = (!string.IsNullOrWhiteSpace(input?.TaxName) ? input.TaxName : legacyTax?.TaxName) ?? string.Empty;
        var id = (input != null && input.Id != 0) ? input.Id : (legacyTax?.Id ?? 0);

        if (string.IsNullOrWhiteSpace(taxName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Tax name is required."));
            TempData["Error"] = "Tax name is required.";
            return RedirectToAction(nameof(Tax));
        }

        try
        {
            var tax = new Tax
            {
                Id = id,
                TaxName = taxName,
                TaxPercentage = input?.TaxPercentage ?? legacyTax?.TaxPercentage ?? 0,
                IGSTPercentage = input?.IGSTPercentage ?? legacyTax?.IGSTPercentage,
                CGSTPercentage = input?.CGSTPercentage ?? legacyTax?.CGSTPercentage,
                SGSTPercentage = input?.SGSTPercentage ?? legacyTax?.SGSTPercentage
            };
            var saved = await _masterService.SaveTaxAsync(tax);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Tax settings saved successfully.", saved));
            TempData["Success"] = "Tax settings saved successfully.";
            return RedirectToAction(nameof(Tax));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Tax));
        }
    }

    [HttpPost("DeleteTax")]
    public async Task<IActionResult> DeleteTax(int id)
    {
        var (success, msg) = await _masterService.DeleteTaxAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    // --- Payment Mode ---
    [HttpGet("PaymentMode")]
    public async Task<IActionResult> PaymentMode()
    {
        var list = await _masterService.GetPaymentModesAsync();
        return View(new PaymentModePageViewModel { PaymentModes = list });
    }

    [HttpPost("SavePaymentMode")]
    public async Task<IActionResult> SavePaymentMode([FromForm(Name = "Form")] PaymentModeInputModel? form, [FromForm(Name = "")] PaymentModeInputModel? model, [FromForm] PaymentMode? legacyMode)
    {
        var input = (form != null && !string.IsNullOrWhiteSpace(form.ModeName))
            ? form
            : (!string.IsNullOrWhiteSpace(model?.ModeName) ? model : (form ?? model));
        var modeName = (!string.IsNullOrWhiteSpace(input?.ModeName) ? input.ModeName : legacyMode?.ModeName) ?? string.Empty;
        var modeType = (!string.IsNullOrWhiteSpace(input?.ModeType) ? input.ModeType : legacyMode?.ModeType) ?? "Cash";
        var id = (input != null && input.Id != 0) ? input.Id : (legacyMode?.Id ?? 0);

        if (string.IsNullOrWhiteSpace(modeName))
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail("Payment mode name is required."));
            TempData["Error"] = "Payment mode name is required.";
            return RedirectToAction(nameof(PaymentMode));
        }

        try
        {
            var mode = new PaymentMode
            {
                Id = id,
                ModeName = modeName,
                ModeType = modeType
            };
            var saved = await _masterService.SavePaymentModeAsync(mode);
            if (IsAjaxRequest())
                return Json(ApiResponse.Ok("Payment Mode saved successfully.", saved));
            TempData["Success"] = "Payment Mode saved successfully.";
            return RedirectToAction(nameof(PaymentMode));
        }
        catch (Exception ex)
        {
            if (IsAjaxRequest())
                return Json(ApiResponse.Fail(ex.Message));
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(PaymentMode));
        }
    }

    [HttpPost("DeletePaymentMode")]
    public async Task<IActionResult> DeletePaymentMode(int id)
    {
        var (success, msg) = await _masterService.DeletePaymentModeAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }
}

