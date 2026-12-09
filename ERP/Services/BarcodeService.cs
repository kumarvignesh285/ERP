using System.Text.RegularExpressions;
using ERP.Data;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;
using ERP.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Services;

public class BarcodeService : IBarcodeService
{
    private readonly AppDbContext _context;
    private readonly ICompanyContext _companyContext;
    private readonly ISettingsService? _settingsService;
    private readonly IInventoryService? _inventoryService;
    private readonly IAuditService? _auditService;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly ILogger<BarcodeService>? _logger;

    public BarcodeService(
        AppDbContext context,
        ICompanyContext companyContext,
        ISettingsService? settingsService = null,
        IInventoryService? inventoryService = null,
        IAuditService? auditService = null,
        IHttpContextAccessor? httpContextAccessor = null,
        ILogger<BarcodeService>? logger = null)
    {
        _context = context;
        _companyContext = companyContext;
        _settingsService = settingsService;
        _inventoryService = inventoryService;
        _auditService = auditService;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    private int ResolveCompanyId()
    {
        var cid = _companyContext.CurrentCompanyId;
        if (!cid.HasValue || cid.Value <= 0)
            throw new UnauthorizedAccessException("An active company context is required for barcode operations.");
        return cid.Value;
    }

    private async Task<BarcodeProductSettingsModel> GetBarcodeSettingsForCompanyAsync(int companyId)
    {
        if (_settingsService == null)
            return new BarcodeProductSettingsModel();

        var master = await _settingsService.GetMasterSettingsAsync(companyId);
        return master.BarcodeProduct ?? new BarcodeProductSettingsModel();
    }

    private static string InferBarcodeType(string barcodeValue)
    {
        var clean = BarcodeHelper.NormalizeBarcodeValue(barcodeValue);
        if (Regex.IsMatch(clean, @"^\d{13}$") && BarcodeHelper.IsValidEan13CheckDigit(clean))
            return BarcodeHelper.TypeEan13;
        if (Regex.IsMatch(clean, @"^\d{12}$") && BarcodeHelper.IsValidUpcACheckDigit(clean))
            return BarcodeHelper.TypeUpcA;
        return BarcodeHelper.TypeCode128;
    }

    private static BarcodeDto MapDto(ProductBarcode pb, bool includeSvg = true)
    {
        var type = BarcodeHelper.NormalizeBarcodeType(pb.BarcodeType);
        return new BarcodeDto
        {
            Id = pb.Id,
            CompanyId = pb.CompanyId,
            ProductId = pb.ProductId,
            ProductCode = pb.Product?.ProductCode ?? string.Empty,
            ProductName = pb.Product?.ProductName ?? string.Empty,
            CategoryName = pb.Product?.Category?.CategoryName ?? "-",
            BrandName = pb.Product?.Brand?.BrandName ?? "-",
            UnitSymbol = pb.Product?.Unit?.UnitSymbol ?? "PCS",
            BarcodeValue = pb.BarcodeValue,
            BarcodeType = type,
            IsPrimary = pb.IsPrimary,
            IsActive = pb.IsActive,
            IsProductBarcodeEnabled = pb.Product?.IsBarcodeEnabled ?? true,
            PurchasePrice = pb.Product?.PurchasePrice ?? 0m,
            SalesPrice = pb.Product?.SalesPrice ?? 0m,
            MRP = pb.Product?.MRP ?? 0m,
            GSTPercentage = pb.Product?.GSTPercentage ?? pb.Product?.Tax?.TaxPercentage ?? 0m,
            TaxId = pb.Product?.TaxId,
            CurrentStock = pb.Product?.CurrentStock ?? 0m,
            MinimumStock = pb.Product?.MinimumStock ?? 0m,
            BarcodeSvg = includeSvg ? BarcodeHelper.RenderBarcodeSvg(pb.BarcodeValue, type, 48, true) : string.Empty,
            CreatedAt = pb.CreatedAt,
            UpdatedAt = pb.UpdatedAt
        };
    }

    private async Task<string> GenerateUniqueInternalCode128Async(int companyId, Product? product, string? prefix)
    {
        var effectivePrefix = !string.IsNullOrWhiteSpace(prefix)
            ? prefix
            : (await GetBarcodeSettingsForCompanyAsync(companyId)).BarcodePrefix;

        var existingLower = await _context.ProductBarcodes
            .AsNoTracking()
            .Where(pb => pb.CompanyId == companyId)
            .Select(pb => pb.BarcodeValue.ToLower())
            .ToListAsync();

        var existingSet = new HashSet<string>(existingLower, StringComparer.OrdinalIgnoreCase);

        if (product != null)
        {
            for (int seq = 0; seq <= 999; seq++)
            {
                var candidate = BarcodeHelper.BuildInternalCode128Candidate(effectivePrefix, product.ProductCode, seq);
                if (!existingSet.Contains(candidate))
                    return candidate;
            }
        }

        // Fallback unique sequence using company barcode count + timestamp suffix
        var seed = existingSet.Count + 1;
        for (int attempt = 0; attempt < 500; attempt++)
        {
            var candidate = BarcodeHelper.BuildInternalCode128Candidate(effectivePrefix, null, seed + attempt);
            if (!existingSet.Contains(candidate))
                return candidate;
        }

        return BarcodeHelper.BuildInternalCode128Candidate(effectivePrefix, DateTime.UtcNow.ToString("yyMMddHHmmss"), 0);
    }

    private async Task SyncProductPrimaryBarcodeFieldAsync(int companyId, int productId)
    {
        var product = await _context.Products
            .FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId);
        if (product == null) return;

        var activeBarcodes = await _context.ProductBarcodes
            .Where(pb => pb.CompanyId == companyId && pb.ProductId == productId && pb.IsActive)
            .OrderByDescending(pb => pb.IsPrimary)
            .ThenBy(pb => pb.Id)
            .ToListAsync();

        var primary = activeBarcodes.FirstOrDefault();
        if (primary != null && !primary.IsPrimary)
        {
            primary.IsPrimary = true;
            primary.UpdatedAt = DateTime.UtcNow;
        }

        if (primary != null)
        {
            product.Barcode = primary.BarcodeValue.Length > 50
                ? primary.BarcodeValue[..50]
                : primary.BarcodeValue;
        }
        else
        {
            product.Barcode = null;
        }

        product.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
    }

    public async Task<BarcodeProductSettingsModel> GetSettingsAsync()
    {
        var cid = _companyContext.CurrentCompanyId;
        if (!cid.HasValue || cid.Value <= 0)
            return new BarcodeProductSettingsModel();
        return await GetBarcodeSettingsForCompanyAsync(cid.Value);
    }

    public async Task SaveSettingsAsync(BarcodeProductSettingsModel model)
    {
        var cid = ResolveCompanyId();
        if (_settingsService == null)
            throw new InvalidOperationException("Settings service is unavailable.");

        var master = await _settingsService.GetMasterSettingsAsync(cid, null, "Company");
        master.CompanyId = cid;
        master.ScopeMode = "Company";
        master.ActiveTab = "barcode-product";
        master.BarcodeProduct = model;

        var user = _httpContextAccessor?.HttpContext?.User;
        var userId = user?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "system";
        var userName = user?.Identity?.Name ?? "System";
        var ip = _httpContextAccessor?.HttpContext?.Connection?.RemoteIpAddress?.ToString();
        var ua = _httpContextAccessor?.HttpContext?.Request?.Headers.UserAgent.ToString();

        var result = await _settingsService.SaveMasterSettingsWithValidationAsync(master, userId, userName, ip, ua);
        if (!result.Success)
        {
            var errMsg = result.ValidationErrors.Count > 0
                ? string.Join("; ", result.ValidationErrors.Values)
                : result.Message;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(errMsg) ? "Failed to save barcode settings." : errMsg);
        }

        if (_auditService != null)
        {
            await _auditService.LogAsync("Update", "Barcode", "BarcodeSettings", cid.ToString(),
                $"Updated company barcode settings (ModuleEnabled={model.EnableBarcodeModule}, AutoGen={model.AutoGenerateBarcode}, DefaultFormat={model.DefaultBarcodeFormat}, Multi={model.AllowMultipleBarcodes}, POS={model.EnablePosBarcodeScanning}, Camera={model.EnableCameraScanning}, RegUnknown={model.AllowUnknownBarcodeRegistration})",
                companyId: cid);
        }
    }

    public async Task<BarcodeDashboardViewModel> GetDashboardAsync()
    {
        var cid = _companyContext.CurrentCompanyId;
        var settings = cid.HasValue ? await GetBarcodeSettingsForCompanyAsync(cid.Value) : new BarcodeProductSettingsModel();

        if (!cid.HasValue)
        {
            return new BarcodeDashboardViewModel { Settings = settings };
        }

        var products = await _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Unit)
            .Where(p => p.CompanyId == cid.Value && p.IsActive)
            .ToListAsync();

        var barcodes = await _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Where(pb => pb.CompanyId == cid.Value)
            .OrderByDescending(pb => pb.CreatedAt)
            .ToListAsync();

        var activeBarcodesByProduct = barcodes
            .Where(b => b.IsActive)
            .GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.IsPrimary).ToList());

        var productsWithBarcode = products.Count(p => activeBarcodesByProduct.ContainsKey(p.Id));
        var multiBarcodeProducts = activeBarcodesByProduct.Count(kv => kv.Value.Count > 1);
        var disabledProducts = products.Count(p => !p.IsBarcodeEnabled);

        var typeBreakdown = barcodes
            .GroupBy(b => BarcodeHelper.NormalizeBarcodeType(b.BarcodeType))
            .Select(g => new BarcodeTypeCountDto { BarcodeType = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        var missing = products
            .Where(p => !activeBarcodesByProduct.ContainsKey(p.Id))
            .OrderBy(p => p.ProductName)
            .Take(25)
            .Select(p => new ProductLabelCandidateDto
            {
                ProductId = p.Id,
                ProductCode = p.ProductCode,
                ProductName = p.ProductName,
                CategoryName = p.Category?.CategoryName ?? "-",
                UnitSymbol = p.Unit?.UnitSymbol ?? "PCS",
                SalesPrice = p.SalesPrice,
                CurrentStock = p.CurrentStock,
                IsBarcodeEnabled = p.IsBarcodeEnabled
            })
            .ToList();

        return new BarcodeDashboardViewModel
        {
            TotalProducts = products.Count,
            ProductsWithBarcode = productsWithBarcode,
            ProductsWithoutBarcode = products.Count - productsWithBarcode,
            TotalBarcodeRecords = barcodes.Count,
            ActiveBarcodes = barcodes.Count(b => b.IsActive),
            InactiveBarcodes = barcodes.Count(b => !b.IsActive),
            DisabledProducts = disabledProducts,
            MultiBarcodeProducts = multiBarcodeProducts,
            Settings = settings,
            TypeBreakdown = typeBreakdown,
            RecentBarcodes = barcodes.Take(12).Select(b => MapDto(b, true)).ToList(),
            MissingBarcodeProducts = missing
        };
    }

    public async Task<BarcodeListViewModel> GetAllBarcodesAsync(BarcodeListFilter? filter = null)
    {
        filter ??= new BarcodeListFilter();
        var cid = _companyContext.CurrentCompanyId;
        var settings = cid.HasValue ? await GetBarcodeSettingsForCompanyAsync(cid.Value) : new BarcodeProductSettingsModel();

        if (!cid.HasValue)
        {
            return new BarcodeListViewModel { Filter = filter, Settings = settings };
        }

        var query = _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Where(pb => pb.CompanyId == cid.Value);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLower();
            query = query.Where(pb =>
                pb.BarcodeValue.ToLower().Contains(term) ||
                (pb.Product != null && (
                    pb.Product.ProductName.ToLower().Contains(term) ||
                    pb.Product.ProductCode.ToLower().Contains(term))));
        }

        if (filter.CategoryId.HasValue && filter.CategoryId.Value > 0)
        {
            query = query.Where(pb => pb.Product != null && pb.Product.CategoryId == filter.CategoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.BarcodeType))
        {
            var normType = BarcodeHelper.NormalizeBarcodeType(filter.BarcodeType);
            query = query.Where(pb => pb.BarcodeType == normType);
        }

        if (filter.IsActive.HasValue)
        {
            query = query.Where(pb => pb.IsActive == filter.IsActive.Value);
        }

        var pageSize = Math.Clamp(filter.PageSize <= 0 ? 50 : filter.PageSize, 10, 200);
        var page = Math.Max(1, filter.Page);
        var totalCount = await query.CountAsync();

        var records = await query
            .OrderByDescending(pb => pb.IsPrimary)
            .ThenBy(pb => pb.Product != null ? pb.Product.ProductName : string.Empty)
            .ThenByDescending(pb => pb.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var categories = await _context.Categories
            .AsNoTracking()
            .Where(c => c.CompanyId == cid.Value && c.IsActive)
            .OrderBy(c => c.CategoryName)
            .ToListAsync();

        var products = await _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Unit)
            .Where(p => p.CompanyId == cid.Value && p.IsActive)
            .OrderBy(p => p.ProductName)
            .Select(p => new ProductLabelCandidateDto
            {
                ProductId = p.Id,
                ProductCode = p.ProductCode,
                ProductName = p.ProductName,
                CategoryName = p.Category != null ? p.Category.CategoryName : "-",
                UnitSymbol = p.Unit != null ? p.Unit.UnitSymbol : "PCS",
                SalesPrice = p.SalesPrice,
                CurrentStock = p.CurrentStock,
                IsBarcodeEnabled = p.IsBarcodeEnabled,
                PrimaryBarcode = p.Barcode
            })
            .ToListAsync();

        return new BarcodeListViewModel
        {
            Items = records.Select(r => MapDto(r, true)).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            Filter = filter,
            Settings = settings,
            Categories = categories,
            Products = products
        };
    }

    public async Task<BarcodeGenerateViewModel> GetGenerateViewModelAsync()
    {
        var cid = _companyContext.CurrentCompanyId;
        var settings = cid.HasValue ? await GetBarcodeSettingsForCompanyAsync(cid.Value) : new BarcodeProductSettingsModel();

        if (!cid.HasValue)
            return new BarcodeGenerateViewModel { Settings = settings };

        var categories = await _context.Categories
            .AsNoTracking()
            .Where(c => c.CompanyId == cid.Value && c.IsActive)
            .OrderBy(c => c.CategoryName)
            .ToListAsync();

        var barcodeLookup = await _context.ProductBarcodes
            .AsNoTracking()
            .Where(pb => pb.CompanyId == cid.Value && pb.IsActive)
            .GroupBy(pb => pb.ProductId)
            .ToDictionaryAsync(
                g => g.Key,
                g => g.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Id).ToList());

        var rawProducts = await _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Unit)
            .Where(p => p.CompanyId == cid.Value && p.IsActive)
            .OrderBy(p => p.ProductName)
            .ToListAsync();

        var products = rawProducts.Select(p =>
        {
            barcodeLookup.TryGetValue(p.Id, out var list);
            var primary = list?.FirstOrDefault();
            return new ProductLabelCandidateDto
            {
                ProductId = p.Id,
                ProductCode = p.ProductCode,
                ProductName = p.ProductName,
                CategoryName = p.Category?.CategoryName ?? "-",
                UnitSymbol = p.Unit?.UnitSymbol ?? "PCS",
                SalesPrice = p.SalesPrice,
                CurrentStock = p.CurrentStock,
                IsBarcodeEnabled = p.IsBarcodeEnabled,
                PrimaryBarcodeId = primary?.Id,
                PrimaryBarcode = primary?.BarcodeValue ?? p.Barcode,
                PrimaryBarcodeType = primary?.BarcodeType ?? settings.DefaultBarcodeFormat,
                BarcodeCount = list?.Count ?? 0
            };
        }).ToList();

        return new BarcodeGenerateViewModel
        {
            Settings = settings,
            Products = products,
            Categories = categories
        };
    }

    public async Task<List<BarcodeDto>> GetByProductIdAsync(int productId, bool includeInactive = false)
    {
        var cid = ResolveCompanyId();

        var productExists = await _context.Products
            .AsNoTracking()
            .AnyAsync(p => p.Id == productId && p.CompanyId == cid);
        if (!productExists)
            throw new KeyNotFoundException("Product not found in current company.");

        var query = _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Where(pb => pb.CompanyId == cid && pb.ProductId == productId);

        if (!includeInactive)
            query = query.Where(pb => pb.IsActive);

        var list = await query
            .OrderByDescending(pb => pb.IsPrimary)
            .ThenByDescending(pb => pb.IsActive)
            .ThenBy(pb => pb.Id)
            .ToListAsync();

        return list.Select(b => MapDto(b, true)).ToList();
    }

    public async Task<ProductBarcodeLookupResult> LookupByBarcodeAsync(string barcode, int? warehouseId = null)
    {
        var cid = _companyContext.CurrentCompanyId;
        if (!cid.HasValue || cid.Value <= 0)
        {
            return new ProductBarcodeLookupResult
            {
                Found = false,
                Status = "CompanyRequired",
                Message = "Please select an active company before scanning barcodes."
            };
        }

        var settings = await GetBarcodeSettingsForCompanyAsync(cid.Value);
        if (!settings.EnableBarcodeModule)
        {
            return new ProductBarcodeLookupResult
            {
                Found = false,
                Status = "ModuleDisabled",
                Message = "Barcode Module is disabled in Company Settings.",
                AllowUnknownBarcodeRegistration = false
            };
        }

        var clean = BarcodeHelper.NormalizeBarcodeValue(barcode);
        if (string.IsNullOrWhiteSpace(clean))
        {
            return new ProductBarcodeLookupResult
            {
                Found = false,
                Status = "NotFound",
                Message = "Barcode input cannot be empty.",
                AllowUnknownBarcodeRegistration = settings.AllowUnknownBarcodeRegistration
            };
        }

        var cleanLower = clean.ToLowerInvariant();

        var record = await _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Include(pb => pb.Product!).ThenInclude(p => p.Tax)
            .FirstOrDefaultAsync(pb => pb.CompanyId == cid.Value && pb.BarcodeValue.ToLower() == cleanLower);

        Product? product = record?.Product;
        string matchedType = record?.BarcodeType ?? BarcodeHelper.TypeCode128;

        if (record != null)
        {
            if (!record.IsActive)
            {
                _logger?.LogInformation("Barcode lookup rejected inactive barcode '{Barcode}' for Company {CompanyId}", clean, cid.Value);
                return new ProductBarcodeLookupResult
                {
                    Found = false,
                    Status = "Inactive",
                    Message = $"Barcode '{clean}' is currently disabled.",
                    BarcodeId = record.Id,
                    BarcodeValue = record.BarcodeValue,
                    BarcodeType = record.BarcodeType,
                    ProductId = product?.Id,
                    ProductCode = product?.ProductCode ?? string.Empty,
                    ProductName = product?.ProductName ?? string.Empty,
                    AllowUnknownBarcodeRegistration = false
                };
            }
        }
        else
        {
            // Fallback check for legacy product column in the SAME company only
            product = await _context.Products
                .AsNoTracking()
                .Include(p => p.Category)
                .Include(p => p.Brand)
                .Include(p => p.Unit)
                .Include(p => p.Tax)
                .FirstOrDefaultAsync(p => p.CompanyId == cid.Value && p.Barcode != null && p.Barcode.Trim().ToLower() == cleanLower);

            if (product != null)
            {
                matchedType = InferBarcodeType(clean);
            }
        }

        if (product == null || product.CompanyId != cid.Value)
        {
            _logger?.LogInformation("Barcode lookup miss '{Barcode}' in Company {CompanyId}", clean, cid.Value);
            return new ProductBarcodeLookupResult
            {
                Found = false,
                Status = "NotFound",
                Message = $"No product found for barcode '{clean}'.",
                BarcodeValue = clean,
                AllowUnknownBarcodeRegistration = settings.AllowUnknownBarcodeRegistration
            };
        }

        if (!product.IsActive)
        {
            return new ProductBarcodeLookupResult
            {
                Found = false,
                Status = "Inactive",
                Message = $"Product '{product.ProductName}' is inactive.",
                ProductId = product.Id,
                ProductCode = product.ProductCode,
                ProductName = product.ProductName,
                BarcodeValue = clean,
                AllowUnknownBarcodeRegistration = false
            };
        }

        if (!product.IsBarcodeEnabled)
        {
            return new ProductBarcodeLookupResult
            {
                Found = false,
                Status = "BarcodeDisabled",
                Message = $"Barcode scanning is disabled for product '{product.ProductName}'.",
                ProductId = product.Id,
                ProductCode = product.ProductCode,
                ProductName = product.ProductName,
                BarcodeValue = clean,
                AllowUnknownBarcodeRegistration = false
            };
        }

        decimal? warehouseStock = null;
        if (warehouseId.HasValue && warehouseId.Value > 0 && _inventoryService != null)
        {
            warehouseStock = await _inventoryService.GetWarehouseStockAsync(product.Id, warehouseId.Value);
        }

        var allowNegStock = _settingsService != null
            && await _settingsService.GetSettingValueAsync("AllowNegativeStock", cid.Value, null, false);
        var enforceMrpCap = _settingsService == null
            || await _settingsService.GetSettingValueAsync("EnforceMrpCap", cid.Value, null, true);
        var allowItemDiscounts = _settingsService == null
            || await _settingsService.GetSettingValueAsync("AllowItemDiscounts", cid.Value, null, true);

        var gstPct = product.GSTPercentage > 0
            ? product.GSTPercentage
            : (product.Tax?.TaxPercentage ?? 0m);

        return new ProductBarcodeLookupResult
        {
            Found = true,
            Status = "Found",
            Message = "Product located.",
            ProductId = product.Id,
            ProductCode = product.ProductCode,
            ProductName = product.ProductName,
            CategoryName = product.Category?.CategoryName ?? "-",
            BrandName = product.Brand?.BrandName ?? "-",
            UnitName = product.Unit?.UnitName ?? "Pieces",
            UnitSymbol = product.Unit?.UnitSymbol ?? "PCS",
            HSNCode = product.HSNCode,
            BarcodeId = record?.Id,
            BarcodeValue = record?.BarcodeValue ?? clean,
            BarcodeType = BarcodeHelper.NormalizeBarcodeType(matchedType),
            IsPrimary = record?.IsPrimary ?? true,
            PurchasePrice = product.PurchasePrice,
            SalesPrice = product.SalesPrice,
            MRP = product.MRP,
            Discount = product.Discount,
            TaxId = product.TaxId,
            TaxName = product.Tax?.TaxName,
            GSTPercentage = gstPct,
            CurrentStock = product.CurrentStock,
            WarehouseStock = warehouseStock,
            MinimumStock = product.MinimumStock,
            AllowNegativeStock = allowNegStock,
            EnforceMrpCap = enforceMrpCap,
            AllowItemDiscounts = allowItemDiscounts,
            AllowUnknownBarcodeRegistration = settings.AllowUnknownBarcodeRegistration,
            BarcodeSvg = BarcodeHelper.RenderBarcodeSvg(record?.BarcodeValue ?? clean, matchedType, 44, true)
        };
    }

    public async Task<List<BarcodeProductSearchItem>> SearchProductsForBarcodeAsync(string? query, int maxResults = 30)
    {
        var cid = _companyContext.CurrentCompanyId;
        if (!cid.HasValue || cid.Value <= 0)
            return [];

        var q = _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Unit)
            .Where(p => p.CompanyId == cid.Value && p.IsActive);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLower();
            var matchedProductIds = await _context.ProductBarcodes
                .AsNoTracking()
                .Where(pb => pb.CompanyId == cid.Value && pb.IsActive && pb.BarcodeValue.ToLower().Contains(term))
                .Select(pb => pb.ProductId)
                .Distinct()
                .ToListAsync();

            q = q.Where(p =>
                p.ProductName.ToLower().Contains(term) ||
                p.ProductCode.ToLower().Contains(term) ||
                (p.Barcode != null && p.Barcode.ToLower().Contains(term)) ||
                matchedProductIds.Contains(p.Id));
        }

        var limit = Math.Clamp(maxResults, 1, 100);
        var products = await q
            .OrderBy(p => p.ProductName)
            .Take(limit)
            .ToListAsync();

        var ids = products.Select(p => p.Id).ToList();
        var pbCounts = await _context.ProductBarcodes
            .AsNoTracking()
            .Where(pb => pb.CompanyId == cid.Value && ids.Contains(pb.ProductId) && pb.IsActive)
            .GroupBy(pb => pb.ProductId)
            .ToDictionaryAsync(g => g.Key, g => g.OrderByDescending(x => x.IsPrimary).ToList());

        return products.Select(p =>
        {
            pbCounts.TryGetValue(p.Id, out var list);
            var primary = list?.FirstOrDefault();
            return new BarcodeProductSearchItem
            {
                ProductId = p.Id,
                ProductCode = p.ProductCode,
                ProductName = p.ProductName,
                CategoryName = p.Category?.CategoryName ?? "-",
                UnitSymbol = p.Unit?.UnitSymbol ?? "PCS",
                PurchasePrice = p.PurchasePrice,
                SalesPrice = p.SalesPrice,
                GSTPercentage = p.GSTPercentage,
                TaxId = p.TaxId,
                CurrentStock = p.CurrentStock,
                PrimaryBarcode = primary?.BarcodeValue ?? p.Barcode,
                PrimaryBarcodeType = primary?.BarcodeType ?? BarcodeHelper.TypeCode128,
                BarcodeCount = list?.Count ?? 0
            };
        }).ToList();
    }

    public async Task<BarcodeDto> AddProductBarcodeAsync(ProductBarcodeCreateRequest request)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);
        if (!settings.EnableBarcodeModule)
            throw new InvalidOperationException("Barcode Module is disabled in Company Settings.");

        var product = await _context.Products
            .Include(p => p.Category)
            .Include(p => p.Brand)
            .Include(p => p.Unit)
            .Include(p => p.Tax)
            .FirstOrDefaultAsync(p => p.Id == request.ProductId && p.CompanyId == cid);

        if (product == null)
            throw new KeyNotFoundException("Product not found in active company.");

        if (!product.IsBarcodeEnabled)
            throw new InvalidOperationException($"Barcode management is disabled on product '{product.ProductName}'. Enable it on the product first.");

        var normalizedValue = BarcodeHelper.NormalizeBarcodeValue(request.BarcodeValue);
        var normalizedType = BarcodeHelper.NormalizeBarcodeType(string.IsNullOrWhiteSpace(request.BarcodeType)
            ? settings.DefaultBarcodeFormat
            : request.BarcodeType);

        var (isValid, validationError) = BarcodeHelper.ValidateBarcode(normalizedValue, normalizedType);
        if (!isValid)
            throw new InvalidOperationException(validationError ?? "Invalid barcode format.");

        var lowerVal = normalizedValue.ToLowerInvariant();
        var duplicate = await _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product)
            .FirstOrDefaultAsync(pb => pb.CompanyId == cid && pb.BarcodeValue.ToLower() == lowerVal);

        if (duplicate != null)
        {
            var ownerName = duplicate.Product?.ProductName ?? $"Product #{duplicate.ProductId}";
            throw new InvalidOperationException($"Barcode '{normalizedValue}' is already assigned to '{ownerName}' within this company.");
        }

        var existingForProduct = await _context.ProductBarcodes
            .Where(pb => pb.CompanyId == cid && pb.ProductId == product.Id)
            .ToListAsync();

        if (!settings.AllowMultipleBarcodes && existingForProduct.Any(x => x.IsActive))
        {
            throw new InvalidOperationException("Multiple barcodes per product are disabled in Company Barcode Settings.");
        }

        var makePrimary = request.IsPrimary || !existingForProduct.Any(x => x.IsActive);
        if (makePrimary && request.IsActive)
        {
            foreach (var existing in existingForProduct.Where(x => x.IsPrimary))
            {
                existing.IsPrimary = false;
                existing.UpdatedAt = DateTime.UtcNow;
            }
        }

        var entity = new ProductBarcode
        {
            CompanyId = cid,
            ProductId = product.Id,
            BarcodeValue = normalizedValue,
            BarcodeType = normalizedType,
            IsPrimary = makePrimary && request.IsActive,
            IsActive = request.IsActive,
            CreatedAt = DateTime.UtcNow
        };

        _context.ProductBarcodes.Add(entity);
        await _context.SaveChangesAsync();

        await SyncProductPrimaryBarcodeFieldAsync(cid, product.Id);

        if (_auditService != null)
        {
            await _auditService.LogCrudAsync("Create", "Barcode", "ProductBarcode", entity.Id.ToString(),
                $"Assigned {normalizedType} barcode '{normalizedValue}' to {product.ProductName} ({product.ProductCode})",
                newValues: new { entity.ProductId, entity.BarcodeValue, entity.BarcodeType, entity.IsPrimary, entity.IsActive },
                companyId: cid);
        }

        entity.Product = product;
        return MapDto(entity, true);
    }

    public async Task<BarcodeDto> UpdateProductBarcodeAsync(int id, ProductBarcodeUpdateRequest request)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);
        if (!settings.EnableBarcodeModule)
            throw new InvalidOperationException("Barcode Module is disabled in Company Settings.");

        var entity = await _context.ProductBarcodes
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Include(pb => pb.Product!).ThenInclude(p => p.Tax)
            .FirstOrDefaultAsync(pb => pb.Id == id && pb.CompanyId == cid);

        if (entity == null)
            throw new KeyNotFoundException("Barcode record not found in active company.");

        var normalizedValue = BarcodeHelper.NormalizeBarcodeValue(request.BarcodeValue);
        var normalizedType = BarcodeHelper.NormalizeBarcodeType(request.BarcodeType);

        var (isValid, validationError) = BarcodeHelper.ValidateBarcode(normalizedValue, normalizedType);
        if (!isValid)
            throw new InvalidOperationException(validationError ?? "Invalid barcode format.");

        var lowerVal = normalizedValue.ToLowerInvariant();
        var duplicate = await _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product)
            .FirstOrDefaultAsync(pb => pb.CompanyId == cid && pb.BarcodeValue.ToLower() == lowerVal && pb.Id != id);

        if (duplicate != null)
        {
            var ownerName = duplicate.Product?.ProductName ?? $"Product #{duplicate.ProductId}";
            throw new InvalidOperationException($"Barcode '{normalizedValue}' is already assigned to '{ownerName}'.");
        }

        if (request.IsActive && !entity.IsActive && !settings.AllowMultipleBarcodes)
        {
            var hasOtherActive = await _context.ProductBarcodes
                .AnyAsync(pb => pb.CompanyId == cid && pb.ProductId == entity.ProductId && pb.Id != id && pb.IsActive);
            if (hasOtherActive)
                throw new InvalidOperationException("Multiple barcodes per product are disabled in Company Barcode Settings.");
        }

        var oldVal = entity.BarcodeValue;
        entity.BarcodeValue = normalizedValue;
        entity.BarcodeType = normalizedType;
        entity.IsActive = request.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;

        if (request.IsPrimary && request.IsActive)
        {
            var peers = await _context.ProductBarcodes
                .Where(pb => pb.CompanyId == cid && pb.ProductId == entity.ProductId && pb.Id != id && pb.IsPrimary)
                .ToListAsync();
            foreach (var p in peers)
            {
                p.IsPrimary = false;
                p.UpdatedAt = DateTime.UtcNow;
            }
            entity.IsPrimary = true;
        }
        else if (!request.IsActive)
        {
            entity.IsPrimary = false;
        }
        else
        {
            entity.IsPrimary = request.IsPrimary;
        }

        await _context.SaveChangesAsync();
        await SyncProductPrimaryBarcodeFieldAsync(cid, entity.ProductId);

        if (_auditService != null)
        {
            await _auditService.LogCrudAsync("Update", "Barcode", "ProductBarcode", entity.Id.ToString(),
                $"Updated barcode '{oldVal}' -> '{normalizedValue}' ({normalizedType})", companyId: cid);
        }

        return MapDto(entity, true);
    }

    public async Task<bool> DeleteProductBarcodeAsync(int id)
    {
        var cid = ResolveCompanyId();
        var entity = await _context.ProductBarcodes
            .FirstOrDefaultAsync(pb => pb.Id == id && pb.CompanyId == cid);

        if (entity == null)
            return false;

        var productId = entity.ProductId;
        var deletedValue = entity.BarcodeValue;

        _context.ProductBarcodes.Remove(entity);
        await _context.SaveChangesAsync();

        await SyncProductPrimaryBarcodeFieldAsync(cid, productId);

        if (_auditService != null)
        {
            await _auditService.LogCrudAsync("Delete", "Barcode", "ProductBarcode", id.ToString(),
                $"Deleted barcode '{deletedValue}' from product #{productId}", companyId: cid);
        }

        return true;
    }

    public async Task<BarcodeDto> SetPrimaryBarcodeAsync(int id)
    {
        var cid = ResolveCompanyId();
        var entity = await _context.ProductBarcodes
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Include(pb => pb.Product!).ThenInclude(p => p.Tax)
            .FirstOrDefaultAsync(pb => pb.Id == id && pb.CompanyId == cid);

        if (entity == null)
            throw new KeyNotFoundException("Barcode record not found in active company.");

        if (!entity.IsActive)
            throw new InvalidOperationException("Cannot set an inactive barcode as primary. Enable it first.");

        var peers = await _context.ProductBarcodes
            .Where(pb => pb.CompanyId == cid && pb.ProductId == entity.ProductId && pb.Id != id && pb.IsPrimary)
            .ToListAsync();

        foreach (var peer in peers)
        {
            peer.IsPrimary = false;
            peer.UpdatedAt = DateTime.UtcNow;
        }

        entity.IsPrimary = true;
        entity.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await SyncProductPrimaryBarcodeFieldAsync(cid, entity.ProductId);

        if (_auditService != null)
        {
            await _auditService.LogAsync("Update", "Barcode", "ProductBarcode", entity.Id.ToString(),
                $"Set primary barcode '{entity.BarcodeValue}' for product '{entity.Product?.ProductName}'", companyId: cid);
        }

        return MapDto(entity, true);
    }

    public async Task<BarcodeDto> ToggleBarcodeStatusAsync(int id, bool? isActive = null)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);

        var entity = await _context.ProductBarcodes
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Include(pb => pb.Product!).ThenInclude(p => p.Tax)
            .FirstOrDefaultAsync(pb => pb.Id == id && pb.CompanyId == cid);

        if (entity == null)
            throw new KeyNotFoundException("Barcode record not found in active company.");

        var targetState = isActive ?? !entity.IsActive;

        if (targetState && !settings.AllowMultipleBarcodes)
        {
            var hasOtherActive = await _context.ProductBarcodes
                .AnyAsync(pb => pb.CompanyId == cid && pb.ProductId == entity.ProductId && pb.Id != id && pb.IsActive);
            if (hasOtherActive)
                throw new InvalidOperationException("Cannot enable multiple active barcodes when 'Allow Multiple Barcodes' is disabled.");
        }

        entity.IsActive = targetState;
        if (!targetState)
            entity.IsPrimary = false;
        entity.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        await SyncProductPrimaryBarcodeFieldAsync(cid, entity.ProductId);

        if (_auditService != null)
        {
            await _auditService.LogAsync("Update", "Barcode", "ProductBarcode", entity.Id.ToString(),
                $"{(targetState ? "Enabled" : "Disabled")} barcode '{entity.BarcodeValue}'", companyId: cid);
        }

        return MapDto(entity, true);
    }

    public async Task<BarcodeGenerateResult> GenerateInternalCode128Async(int? productId = null, string? customPrefix = null)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);
        if (!settings.EnableBarcodeModule)
            throw new InvalidOperationException("Barcode Module is disabled in Company Settings.");

        if (!settings.AutoGenerateBarcode)
            throw new InvalidOperationException("Automatic barcode generation is disabled in Company Barcode Settings.");

        Product? product = null;
        if (productId.HasValue && productId.Value > 0)
        {
            product = await _context.Products
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == productId.Value && p.CompanyId == cid);
            if (product == null)
                throw new KeyNotFoundException("Selected product was not found in active company.");
        }

        var code = await GenerateUniqueInternalCode128Async(cid, product, customPrefix);
        return new BarcodeGenerateResult
        {
            BarcodeValue = code,
            BarcodeType = BarcodeHelper.TypeCode128,
            BarcodeSvg = BarcodeHelper.RenderBarcodeSvg(code, BarcodeHelper.TypeCode128, 56, true)
        };
    }

    public async Task<BarcodeDto> GenerateAndAssignForProductAsync(BarcodeGenerateRequest request)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);
        if (!settings.EnableBarcodeModule)
            throw new InvalidOperationException("Barcode Module is disabled in Company Settings.");

        if (!settings.AutoGenerateBarcode)
            throw new InvalidOperationException("Automatic barcode generation is disabled in Company Barcode Settings.");

        if (!request.ProductId.HasValue || request.ProductId.Value <= 0)
            throw new InvalidOperationException("ProductId is required to assign a generated barcode.");

        var product = await _context.Products
            .FirstOrDefaultAsync(p => p.Id == request.ProductId.Value && p.CompanyId == cid);
        if (product == null)
            throw new KeyNotFoundException("Product not found in active company.");

        if (!product.IsBarcodeEnabled)
            product.IsBarcodeEnabled = true;

        var code = await GenerateUniqueInternalCode128Async(cid, product, request.CustomPrefix);
        return await AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = product.Id,
            BarcodeValue = code,
            BarcodeType = BarcodeHelper.TypeCode128,
            IsPrimary = request.MakePrimary,
            IsActive = true
        });
    }

    public async Task<BarcodeBulkGenerateResult> BulkGenerateBarcodesAsync(BarcodeBulkGenerateRequest request)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);
        if (!settings.EnableBarcodeModule)
            throw new InvalidOperationException("Barcode Module is disabled in Company Settings.");

        if (!settings.AutoGenerateBarcode)
            throw new InvalidOperationException("Automatic barcode generation is disabled in Company Barcode Settings.");

        var productQuery = _context.Products
            .Where(p => p.CompanyId == cid && p.IsActive);

        if (request.ProductIds.Count > 0)
            productQuery = productQuery.Where(p => request.ProductIds.Contains(p.Id));

        if (request.CategoryId.HasValue && request.CategoryId.Value > 0)
            productQuery = productQuery.Where(p => p.CategoryId == request.CategoryId.Value);

        var targets = await productQuery.OrderBy(p => p.ProductName).ToListAsync();

        var existingBarcodes = await _context.ProductBarcodes
            .Where(pb => pb.CompanyId == cid)
            .ToListAsync();

        var usedValues = new HashSet<string>(
            existingBarcodes.Select(b => b.BarcodeValue),
            StringComparer.OrdinalIgnoreCase);

        var existingByProduct = existingBarcodes
            .GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new BarcodeBulkGenerateResult
        {
            TotalTargeted = targets.Count
        };

        foreach (var product in targets)
        {
            existingByProduct.TryGetValue(product.Id, out var productBarcodes);
            var activeCount = productBarcodes?.Count(b => b.IsActive) ?? 0;

            if (request.OnlyProductsWithoutBarcode && activeCount > 0)
            {
                result.SkippedCount++;
                result.Items.Add(new BarcodeBulkGenerateItemResult
                {
                    ProductId = product.Id,
                    ProductCode = product.ProductCode,
                    ProductName = product.ProductName,
                    BarcodeValue = productBarcodes!.First(b => b.IsActive).BarcodeValue,
                    BarcodeType = productBarcodes!.First(b => b.IsActive).BarcodeType,
                    Status = "Skipped",
                    Note = "Already has an active barcode."
                });
                continue;
            }

            if (!settings.AllowMultipleBarcodes && activeCount > 0)
            {
                result.SkippedCount++;
                result.Items.Add(new BarcodeBulkGenerateItemResult
                {
                    ProductId = product.Id,
                    ProductCode = product.ProductCode,
                    ProductName = product.ProductName,
                    Status = "Skipped",
                    Note = "Multiple barcodes are disabled in Company Settings."
                });
                continue;
            }

            if (request.EnableBarcodeOnProducts && !product.IsBarcodeEnabled)
            {
                product.IsBarcodeEnabled = true;
            }
            else if (!product.IsBarcodeEnabled)
            {
                result.SkippedCount++;
                result.Items.Add(new BarcodeBulkGenerateItemResult
                {
                    ProductId = product.Id,
                    ProductCode = product.ProductCode,
                    ProductName = product.ProductName,
                    Status = "Skipped",
                    Note = "Barcode is disabled on this product."
                });
                continue;
            }

            string? generated = null;
            for (int seq = 0; seq <= 999; seq++)
            {
                var candidate = BarcodeHelper.BuildInternalCode128Candidate(settings.BarcodePrefix, product.ProductCode, seq);
                if (!usedValues.Contains(candidate))
                {
                    generated = candidate;
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(generated))
            {
                result.FailedCount++;
                result.Items.Add(new BarcodeBulkGenerateItemResult
                {
                    ProductId = product.Id,
                    ProductCode = product.ProductCode,
                    ProductName = product.ProductName,
                    Status = "Failed",
                    Note = "Could not allocate a unique Code 128 value."
                });
                continue;
            }

            usedValues.Add(generated);

            bool shouldBePrimary = request.MakePrimary || activeCount == 0;
            if (shouldBePrimary && productBarcodes != null)
            {
                foreach (var old in productBarcodes.Where(x => x.IsPrimary))
                {
                    old.IsPrimary = false;
                    old.UpdatedAt = DateTime.UtcNow;
                }
            }

            var newEntity = new ProductBarcode
            {
                CompanyId = cid,
                ProductId = product.Id,
                BarcodeValue = generated,
                BarcodeType = BarcodeHelper.TypeCode128,
                IsPrimary = shouldBePrimary,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _context.ProductBarcodes.Add(newEntity);

            if (shouldBePrimary || string.IsNullOrWhiteSpace(product.Barcode))
            {
                product.Barcode = generated.Length > 50 ? generated[..50] : generated;
                product.UpdatedAt = DateTime.UtcNow;
            }

            result.GeneratedCount++;
            result.Items.Add(new BarcodeBulkGenerateItemResult
            {
                ProductId = product.Id,
                ProductCode = product.ProductCode,
                ProductName = product.ProductName,
                BarcodeValue = generated,
                BarcodeType = BarcodeHelper.TypeCode128,
                Status = "Generated",
                Note = "Assigned internal Code 128 barcode."
            });
        }

        await _context.SaveChangesAsync();

        if (_auditService != null && result.GeneratedCount > 0)
        {
            await _auditService.LogAsync("Create", "Barcode", "ProductBarcode", cid.ToString(),
                $"Bulk generated {result.GeneratedCount} Code 128 barcodes ({result.SkippedCount} skipped)", companyId: cid);
        }

        return result;
    }

    public async Task<BarcodeLabelPrintViewModel> GetPrintLabelsAsync(BarcodeLabelPrintRequest? request = null)
    {
        request ??= new BarcodeLabelPrintRequest();
        var cid = _companyContext.CurrentCompanyId;
        var settings = cid.HasValue ? await GetBarcodeSettingsForCompanyAsync(cid.Value) : new BarcodeProductSettingsModel();

        if (!cid.HasValue)
        {
            return new BarcodeLabelPrintViewModel
            {
                Settings = settings,
                LabelSize = request.LabelSize ?? settings.BarcodeLabelSize
            };
        }

        var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid.Value);
        var currencySymbol = _settingsService != null
            ? await _settingsService.GetSettingValueAsync("CurrencySymbol", cid.Value, null, "Rs.")
            : "Rs.";

        var allActiveBarcodes = await _context.ProductBarcodes
            .AsNoTracking()
            .Include(pb => pb.Product!).ThenInclude(p => p.Category)
            .Include(pb => pb.Product!).ThenInclude(p => p.Brand)
            .Include(pb => pb.Product!).ThenInclude(p => p.Unit)
            .Where(pb => pb.CompanyId == cid.Value && pb.IsActive && pb.Product != null && pb.Product.IsActive)
            .OrderBy(pb => pb.Product!.ProductName)
            .ThenByDescending(pb => pb.IsPrimary)
            .ToListAsync();

        var selectedLabels = new List<BarcodeLabelItemViewModel>();

        foreach (var sel in request.Items)
        {
            ProductBarcode? match = null;
            if (sel.BarcodeId.HasValue && sel.BarcodeId.Value > 0)
            {
                match = allActiveBarcodes.FirstOrDefault(b => b.Id == sel.BarcodeId.Value);
            }
            else if (sel.ProductId.HasValue && sel.ProductId.Value > 0)
            {
                match = allActiveBarcodes
                    .Where(b => b.ProductId == sel.ProductId.Value)
                    .OrderByDescending(b => b.IsPrimary)
                    .ThenBy(b => b.Id)
                    .FirstOrDefault();
            }

            if (match == null || match.Product == null) continue;

            var qty = Math.Clamp(sel.Quantity <= 0 ? 1 : sel.Quantity, 1, 500);
            selectedLabels.Add(new BarcodeLabelItemViewModel
            {
                BarcodeId = match.Id,
                ProductId = match.ProductId,
                ProductCode = match.Product.ProductCode,
                ProductName = match.Product.ProductName,
                BarcodeValue = match.BarcodeValue,
                BarcodeType = BarcodeHelper.NormalizeBarcodeType(match.BarcodeType),
                SellingPrice = match.Product.SalesPrice,
                UnitSymbol = match.Product.Unit?.UnitSymbol ?? "PCS",
                Quantity = qty,
                BarcodeSvg = BarcodeHelper.RenderBarcodeSvg(match.BarcodeValue, match.BarcodeType, 44, false)
            });
        }

        return new BarcodeLabelPrintViewModel
        {
            CompanyName = company?.CompanyName ?? "VMR Qubrix ERP",
            CurrencySymbol = currencySymbol,
            LabelSize = string.IsNullOrWhiteSpace(request.LabelSize) ? settings.BarcodeLabelSize : request.LabelSize,
            ShowCompanyName = request.ShowCompanyName,
            ShowProductName = request.ShowProductName,
            ShowProductCode = request.ShowProductCode,
            ShowBarcodeNumber = request.ShowBarcodeNumber,
            ShowSellingPrice = request.ShowSellingPrice,
            ThermalMode = request.ThermalMode,
            Columns = Math.Clamp(request.Columns <= 0 ? 2 : request.Columns, 1, 4),
            Settings = settings,
            SelectedLabels = selectedLabels,
            AvailableBarcodes = allActiveBarcodes.Select(b => MapDto(b, false)).ToList()
        };
    }

    public async Task<ProductBarcodeLookupResult> RegisterUnknownBarcodeAsync(RegisterUnknownBarcodeRequest request)
    {
        var cid = ResolveCompanyId();
        var settings = await GetBarcodeSettingsForCompanyAsync(cid);

        if (!settings.EnableBarcodeModule)
            throw new InvalidOperationException("Barcode Module is disabled in Company Settings.");

        if (!settings.AllowUnknownBarcodeRegistration)
            throw new UnauthorizedAccessException("Registering unknown barcodes is disabled in Company Barcode Settings.");

        var normalizedValue = BarcodeHelper.NormalizeBarcodeValue(request.BarcodeValue);
        var requestedType = string.IsNullOrWhiteSpace(request.BarcodeType)
            ? InferBarcodeType(normalizedValue)
            : BarcodeHelper.NormalizeBarcodeType(request.BarcodeType);

        var created = await AddProductBarcodeAsync(new ProductBarcodeCreateRequest
        {
            ProductId = request.ProductId,
            BarcodeValue = normalizedValue,
            BarcodeType = requestedType,
            IsPrimary = request.MakePrimary,
            IsActive = true
        });

        _logger?.LogInformation("Registered unknown barcode '{Barcode}' ({Type}) to Product {ProductId} in Company {CompanyId}",
            created.BarcodeValue, created.BarcodeType, created.ProductId, cid);

        return await LookupByBarcodeAsync(created.BarcodeValue);
    }
}
