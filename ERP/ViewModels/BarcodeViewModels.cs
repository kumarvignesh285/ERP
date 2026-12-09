using System.ComponentModel.DataAnnotations;
using ERP.Models;

namespace ERP.ViewModels;

public sealed class BarcodeDto
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = "-";
    public string BrandName { get; set; } = "-";
    public string UnitSymbol { get; set; } = "PCS";
    public string BarcodeValue { get; set; } = string.Empty;
    public string BarcodeType { get; set; } = "Code 128";
    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; }
    public bool IsProductBarcodeEnabled { get; set; } = true;
    public decimal PurchasePrice { get; set; }
    public decimal SalesPrice { get; set; }
    public decimal MRP { get; set; }
    public decimal GSTPercentage { get; set; }
    public int? TaxId { get; set; }
    public decimal CurrentStock { get; set; }
    public decimal MinimumStock { get; set; }
    public string BarcodeSvg { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class BarcodeTypeCountDto
{
    public string BarcodeType { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class ProductLabelCandidateDto
{
    public int ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = "-";
    public string UnitSymbol { get; set; } = "PCS";
    public decimal SalesPrice { get; set; }
    public decimal CurrentStock { get; set; }
    public bool IsBarcodeEnabled { get; set; } = true;
    public int? PrimaryBarcodeId { get; set; }
    public string? PrimaryBarcode { get; set; }
    public string PrimaryBarcodeType { get; set; } = "Code 128";
    public int BarcodeCount { get; set; }
}

public sealed class BarcodeDashboardViewModel
{
    public int TotalProducts { get; set; }
    public int ProductsWithBarcode { get; set; }
    public int ProductsWithoutBarcode { get; set; }
    public int TotalBarcodeRecords { get; set; }
    public int ActiveBarcodes { get; set; }
    public int InactiveBarcodes { get; set; }
    public int DisabledProducts { get; set; }
    public int MultiBarcodeProducts { get; set; }
    public BarcodeProductSettingsModel Settings { get; set; } = new();
    public List<BarcodeTypeCountDto> TypeBreakdown { get; set; } = [];
    public List<BarcodeDto> RecentBarcodes { get; set; } = [];
    public List<ProductLabelCandidateDto> MissingBarcodeProducts { get; set; } = [];
}

public sealed class BarcodeListFilter
{
    public string? Search { get; set; }
    public int? CategoryId { get; set; }
    public string? BarcodeType { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public sealed class BarcodeListViewModel
{
    public List<BarcodeDto> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public BarcodeListFilter Filter { get; set; } = new();
    public BarcodeProductSettingsModel Settings { get; set; } = new();
    public List<Category> Categories { get; set; } = [];
    public List<ProductLabelCandidateDto> Products { get; set; } = [];
}

public sealed class BarcodeGenerateViewModel
{
    public BarcodeProductSettingsModel Settings { get; set; } = new();
    public List<ProductLabelCandidateDto> Products { get; set; } = [];
    public List<Category> Categories { get; set; } = [];
}

public sealed class ProductBarcodeLookupResult
{
    public bool Found { get; set; }
    public string Status { get; set; } = "NotFound"; // Found, NotFound, Inactive, BarcodeDisabled, ModuleDisabled, InvalidFormat
    public string Message { get; set; } = string.Empty;
    public int? ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = "-";
    public string BrandName { get; set; } = "-";
    public string UnitName { get; set; } = "Pieces";
    public string UnitSymbol { get; set; } = "PCS";
    public string? HSNCode { get; set; }
    public int? BarcodeId { get; set; }
    public string BarcodeValue { get; set; } = string.Empty;
    public string BarcodeType { get; set; } = "Code 128";
    public bool IsPrimary { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal SalesPrice { get; set; }
    public decimal MRP { get; set; }
    public decimal Discount { get; set; }
    public int? TaxId { get; set; }
    public string? TaxName { get; set; }
    public decimal GSTPercentage { get; set; }
    public decimal CurrentStock { get; set; }
    public decimal? WarehouseStock { get; set; }
    public decimal MinimumStock { get; set; }
    public bool AllowNegativeStock { get; set; }
    public bool EnforceMrpCap { get; set; } = true;
    public bool AllowItemDiscounts { get; set; } = true;
    public bool AllowUnknownBarcodeRegistration { get; set; }
    public string BarcodeSvg { get; set; } = string.Empty;
}

public sealed class BarcodeProductSearchItem
{
    public int ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = "-";
    public string UnitSymbol { get; set; } = "PCS";
    public decimal PurchasePrice { get; set; }
    public decimal SalesPrice { get; set; }
    public decimal GSTPercentage { get; set; }
    public int? TaxId { get; set; }
    public decimal CurrentStock { get; set; }
    public string? PrimaryBarcode { get; set; }
    public string PrimaryBarcodeType { get; set; } = "Code 128";
    public int BarcodeCount { get; set; }
}

public sealed class ProductBarcodeCreateRequest
{
    [Required]
    public int ProductId { get; set; }

    [Required, MaxLength(100)]
    public string BarcodeValue { get; set; } = string.Empty;

    [MaxLength(30)]
    public string BarcodeType { get; set; } = "Code 128";

    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ProductBarcodeUpdateRequest
{
    [Required, MaxLength(100)]
    public string BarcodeValue { get; set; } = string.Empty;

    [MaxLength(30)]
    public string BarcodeType { get; set; } = "Code 128";

    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class BarcodeGenerateRequest
{
    public int? ProductId { get; set; }
    public string? CustomPrefix { get; set; }
    public string? BarcodeType { get; set; }
    public bool AssignToProduct { get; set; }
    public bool MakePrimary { get; set; } = true;
}

public sealed class BarcodeGenerateResult
{
    public string BarcodeValue { get; set; } = string.Empty;
    public string BarcodeType { get; set; } = "Code 128";
    public string BarcodeSvg { get; set; } = string.Empty;
    public BarcodeDto? AssignedBarcode { get; set; }
}

public sealed class BarcodeBulkGenerateRequest
{
    public List<int> ProductIds { get; set; } = [];
    public int? CategoryId { get; set; }
    public bool OnlyProductsWithoutBarcode { get; set; } = true;
    public bool EnableBarcodeOnProducts { get; set; } = true;
    public bool MakePrimary { get; set; } = true;
}

public sealed class BarcodeBulkGenerateItemResult
{
    public int ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string BarcodeValue { get; set; } = string.Empty;
    public string BarcodeType { get; set; } = "Code 128";
    public string Status { get; set; } = "Generated"; // Generated, Skipped, Failed
    public string? Note { get; set; }
}

public sealed class BarcodeBulkGenerateResult
{
    public int TotalTargeted { get; set; }
    public int GeneratedCount { get; set; }
    public int SkippedCount { get; set; }
    public int FailedCount { get; set; }
    public List<BarcodeBulkGenerateItemResult> Items { get; set; } = [];
}

public sealed class BarcodeLabelSelectionItem
{
    public int? BarcodeId { get; set; }
    public int? ProductId { get; set; }
    public int Quantity { get; set; } = 1;
}

public sealed class BarcodeLabelPrintRequest
{
    public List<BarcodeLabelSelectionItem> Items { get; set; } = [];
    public string? LabelSize { get; set; }
    public bool ShowCompanyName { get; set; } = true;
    public bool ShowProductName { get; set; } = true;
    public bool ShowProductCode { get; set; } = true;
    public bool ShowBarcodeNumber { get; set; } = true;
    public bool ShowSellingPrice { get; set; } = true;
    public bool ThermalMode { get; set; }
    public int Columns { get; set; } = 2;
}

public sealed class BarcodeLabelItemViewModel
{
    public int BarcodeId { get; set; }
    public int ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string BarcodeValue { get; set; } = string.Empty;
    public string BarcodeType { get; set; } = "Code 128";
    public decimal SellingPrice { get; set; }
    public string UnitSymbol { get; set; } = "PCS";
    public int Quantity { get; set; } = 1;
    public string BarcodeSvg { get; set; } = string.Empty;
}

public sealed class BarcodeLabelPrintViewModel
{
    public string CompanyName { get; set; } = "VMR Qubrix ERP";
    public string CurrencySymbol { get; set; } = "Rs.";
    public string LabelSize { get; set; } = "50x25mm";
    public bool ShowCompanyName { get; set; } = true;
    public bool ShowProductName { get; set; } = true;
    public bool ShowProductCode { get; set; } = true;
    public bool ShowBarcodeNumber { get; set; } = true;
    public bool ShowSellingPrice { get; set; } = true;
    public bool ThermalMode { get; set; }
    public int Columns { get; set; } = 2;
    public BarcodeProductSettingsModel Settings { get; set; } = new();
    public List<BarcodeLabelItemViewModel> SelectedLabels { get; set; } = [];
    public List<BarcodeDto> AvailableBarcodes { get; set; } = [];
}

public sealed class RegisterUnknownBarcodeRequest
{
    [Required]
    public int ProductId { get; set; }

    [Required, MaxLength(100)]
    public string BarcodeValue { get; set; } = string.Empty;

    [MaxLength(30)]
    public string BarcodeType { get; set; } = "Code 128";

    public bool MakePrimary { get; set; } = false;
}
