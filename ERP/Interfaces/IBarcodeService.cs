using ERP.ViewModels;

namespace ERP.Interfaces;

public interface IBarcodeService
{
    Task<BarcodeDashboardViewModel> GetDashboardAsync();
    Task<BarcodeListViewModel> GetAllBarcodesAsync(BarcodeListFilter? filter = null);
    Task<BarcodeGenerateViewModel> GetGenerateViewModelAsync();
    Task<List<BarcodeDto>> GetByProductIdAsync(int productId, bool includeInactive = false);
    Task<ProductBarcodeLookupResult> LookupByBarcodeAsync(string barcode, int? warehouseId = null);
    Task<List<BarcodeProductSearchItem>> SearchProductsForBarcodeAsync(string? query, int maxResults = 30);
    Task<BarcodeDto> AddProductBarcodeAsync(ProductBarcodeCreateRequest request);
    Task<BarcodeDto> UpdateProductBarcodeAsync(int id, ProductBarcodeUpdateRequest request);
    Task<bool> DeleteProductBarcodeAsync(int id);
    Task<BarcodeDto> SetPrimaryBarcodeAsync(int id);
    Task<BarcodeDto> ToggleBarcodeStatusAsync(int id, bool? isActive = null);
    Task<BarcodeGenerateResult> GenerateInternalCode128Async(int? productId = null, string? customPrefix = null);
    Task<BarcodeDto> GenerateAndAssignForProductAsync(BarcodeGenerateRequest request);
    Task<BarcodeBulkGenerateResult> BulkGenerateBarcodesAsync(BarcodeBulkGenerateRequest request);
    Task<BarcodeLabelPrintViewModel> GetPrintLabelsAsync(BarcodeLabelPrintRequest? request = null);
    Task<ProductBarcodeLookupResult> RegisterUnknownBarcodeAsync(RegisterUnknownBarcodeRequest request);
    Task<BarcodeProductSettingsModel> GetSettingsAsync();
    Task SaveSettingsAsync(BarcodeProductSettingsModel model);
}
