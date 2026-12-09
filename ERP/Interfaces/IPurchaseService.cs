using ERP.Models;

namespace ERP.Interfaces;

public interface IPurchaseService
{
    // Purchase Order
    Task<List<PurchaseOrder>> GetPurchaseOrdersAsync();
    Task<PurchaseOrder?> GetPurchaseOrderByIdAsync(int id);
    Task<PurchaseOrder> SavePurchaseOrderAsync(PurchaseOrder order);
    Task UpdatePurchaseOrderStatusAsync(int id, string status);
    Task<(bool Success, string Message)> DeletePurchaseOrderAsync(int id);

    // Goods Receipt Note
    Task<List<GoodsReceiptNote>> GetGRNsAsync();
    Task<GoodsReceiptNote?> GetGRNByIdAsync(int id);
    Task<GoodsReceiptNote> SaveGRNAsync(GoodsReceiptNote grn);
    Task<(bool Success, string Message)> DeleteGRNAsync(int id);

    // Purchase Invoice
    Task<List<PurchaseInvoice>> GetInvoicesAsync();
    Task<PurchaseInvoice?> GetInvoiceByIdAsync(int id);
    Task<PurchaseInvoice> SaveInvoiceAsync(PurchaseInvoice invoice);
    Task<(bool Success, string Message)> DeleteInvoiceAsync(int id);

    // Purchase Return
    Task<List<PurchaseReturn>> GetReturnsAsync();
    Task<PurchaseReturn?> GetReturnByIdAsync(int id);
    Task<PurchaseReturn> SaveReturnAsync(PurchaseReturn purchaseReturn);
    Task<(bool Success, string Message)> DeleteReturnAsync(int id);
    Task<List<PurchaseInvoice>> GetInvoicesBySupplierIdAsync(int supplierId);
    Task<List<ERP.ViewModels.ReturnItemDto>> GetReturnableInvoiceItemsAsync(int invoiceId, int? excludeReturnId = null);

    // Purchase Workflow Conversions & Document Links
    Task<GoodsReceiptNote> ConvertOrderToGRNAsync(int orderId);
    Task<PurchaseInvoice> ConvertOrderToInvoiceAsync(int orderId);
    Task<PurchaseInvoice> ConvertGRNToInvoiceAsync(int grnId);
    Task<List<PurchaseOrder>> GetOrdersBySupplierIdAsync(int supplierId);
    Task<List<GoodsReceiptNote>> GetGRNsBySupplierIdAsync(int supplierId);
    Task<List<ERP.ViewModels.OrderItemPendingDto>> GetOrderPendingItemsForReceiptAsync(int orderId);
}
