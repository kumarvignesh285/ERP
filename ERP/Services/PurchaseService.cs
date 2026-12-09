using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;

namespace ERP.Services;

public class PurchaseService : IPurchaseService
{
    private readonly AppDbContext _context;
    private readonly ISettingsService? _settingsService;

    public PurchaseService(AppDbContext context, ISettingsService? settingsService = null)
    {
        _context = context;
        _settingsService = settingsService;
    }

    // Purchase Order
    public async Task<List<PurchaseOrder>> GetPurchaseOrdersAsync()
    {
        return await _context.PurchaseOrders.Include(o => o.Supplier).Where(o => o.IsActive).ToListAsync();
    }

    public async Task<PurchaseOrder?> GetPurchaseOrderByIdAsync(int id)
    {
        return await _context.PurchaseOrders
            .Include(o => o.Supplier)
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id);
    }

    public async Task<PurchaseOrder> SavePurchaseOrderAsync(PurchaseOrder order)
    {
        if (order.SupplierId <= 0)
            throw new InvalidOperationException("Supplier selection is required.");
        if (order.Items == null || !order.Items.Any() || order.Items.Any(i => i.Quantity <= 0 || i.Rate <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid quantity and rate.");

        if (!string.IsNullOrWhiteSpace(order.OrderNumber))
        {
            var oNum = order.OrderNumber.Trim().ToLowerInvariant();
            var dupOrder = await _context.PurchaseOrders.AnyAsync(o => o.OrderNumber.ToLower() == oNum && o.Id != order.Id && o.IsActive);
            if (dupOrder)
                throw new InvalidOperationException($"Purchase Order number '{order.OrderNumber}' already exists.");
        }

        if (order.Id == 0)
        {
            _context.PurchaseOrders.Add(order);
        }
        else
        {
            var existing = await _context.PurchaseOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == order.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("Purchase Order not found or access denied for the current company context.");
            }

            _context.PurchaseOrderItems.RemoveRange(existing.Items);
            order.CompanyId = existing.CompanyId;
            order.CreatedAt = existing.CreatedAt;
            order.CreatedBy = existing.CreatedBy;
            _context.Entry(existing).CurrentValues.SetValues(order);
            foreach (var item in order.Items)
            {
                existing.Items.Add(item);
            }
            order = existing;
        }
        await _context.SaveChangesAsync();
        return order;
    }

    public async Task<(bool Success, string Message)> DeletePurchaseOrderAsync(int id)
    {
        var item = await _context.PurchaseOrders.FindAsync(id);
        if (item == null) return (false, "Purchase Order not found or already removed.");

        if (item.Status == "Converted" || item.Status == "Completed")
            return (false, $"Purchase Order '{item.OrderNumber}' cannot be deleted because it is already marked as {item.Status}.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, $"Purchase Order '{item.OrderNumber}' deleted successfully.");
    }

    public async Task UpdatePurchaseOrderStatusAsync(int id, string status)
    {
        var order = await _context.PurchaseOrders.FindAsync(id);
        if (order != null)
        {
            order.Status = status;
            await _context.SaveChangesAsync();
        }
    }

    // Goods Receipt Note
    public async Task<List<GoodsReceiptNote>> GetGRNsAsync()
    {
        return await _context.GoodsReceiptNotes.Include(g => g.Supplier).Where(g => g.IsActive).ToListAsync();
    }

    public async Task<GoodsReceiptNote?> GetGRNByIdAsync(int id)
    {
        return await _context.GoodsReceiptNotes
            .Include(g => g.Supplier)
            .Include(g => g.Items)
            .FirstOrDefaultAsync(g => g.Id == id);
    }

    public async Task<GoodsReceiptNote> SaveGRNAsync(GoodsReceiptNote grn)
    {
        if (grn.SupplierId <= 0)
            throw new InvalidOperationException("Supplier selection is required.");
        if (grn.Items == null || !grn.Items.Any() || grn.Items.Any(i => i.Quantity <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid quantity.");

        if (grn.Id == 0 && !string.IsNullOrWhiteSpace(grn.GRNNumber))
        {
            var exists = await _context.GoodsReceiptNotes.AnyAsync(g => g.GRNNumber == grn.GRNNumber && g.IsActive);
            if (exists)
                throw new InvalidOperationException($"Goods Receipt Note '{grn.GRNNumber}' already exists.");
        }

        using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (grn.Id == 0)
            {
                _context.GoodsReceiptNotes.Add(grn);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.GoodsReceiptNotes.Include(g => g.Items).FirstOrDefaultAsync(g => g.Id == grn.Id);
                if (existing != null)
                {
                    var oldTransactions = await _context.StockTransactions
                        .Where(t => t.TransactionType == "GRN" && t.ReferenceNumber == existing.GRNNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldTransactions);

                    foreach (var oldItem in existing.Items)
                    {
                        var product = await _context.Products.FindAsync(oldItem.ProductId);
                        if (product != null)
                        {
                            product.CurrentStock -= oldItem.Quantity;
                        }
                    }

                    _context.GoodsReceiptNoteItems.RemoveRange(existing.Items);
                    _context.Entry(existing).CurrentValues.SetValues(grn);
                    foreach (var item in grn.Items)
                    {
                        existing.Items.Add(item);
                    }
                    grn = existing;
                    await _context.SaveChangesAsync();
                }
            }

            foreach (var item in grn.Items)
            {
                var product = await _context.Products.FindAsync(item.ProductId);
                if (product != null)
                {
                    product.CurrentStock += item.Quantity;
                    _context.StockTransactions.Add(new StockTransaction
                    {
                        TransactionDate = grn.GRNDate,
                        TransactionType = "GRN",
                        ReferenceNumber = grn.GRNNumber,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        Rate = item.Rate,
                        WarehouseId = product.WarehouseId,
                        Remarks = $"Goods Receipt Note {grn.GRNNumber}"
                    });
                }
            }

            // Update linked PurchaseOrder received quantities if applicable
            if (grn.PurchaseOrderId.HasValue && grn.PurchaseOrderId.Value > 0)
            {
                var order = await _context.PurchaseOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == grn.PurchaseOrderId.Value);
                if (order != null)
                {
                    foreach (var gItem in grn.Items)
                    {
                        var oItem = order.Items.FirstOrDefault(oi => oi.ProductId == gItem.ProductId);
                        if (oItem != null)
                        {
                            oItem.ReceivedQuantity += gItem.Quantity;
                        }
                    }

                    var allReceived = order.Items.All(oi => oi.ReceivedQuantity >= oi.Quantity);
                    var anyReceived = order.Items.Any(oi => oi.ReceivedQuantity > 0);
                    var isInvoiced = await _context.PurchaseInvoices.AnyAsync(i => i.PurchaseOrderId == order.Id && i.IsActive);

                    if (allReceived)
                    {
                        order.Status = isInvoiced ? "Completed" : "Received";
                    }
                    else if (anyReceived)
                    {
                        order.Status = "Partially Received";
                    }
                }
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return grn;
    }

    public async Task<(bool Success, string Message)> DeleteGRNAsync(int id)
    {
        var item = await _context.GoodsReceiptNotes.Include(g => g.Items).FirstOrDefaultAsync(g => g.Id == id);
        if (item == null) return (false, "Goods Receipt Note not found or already removed.");

        item.IsActive = false;

        foreach (var line in item.Items)
        {
            var product = await _context.Products.FindAsync(line.ProductId);
            if (product != null)
            {
                product.CurrentStock -= line.Quantity;
            }
        }

        var stockTxns = await _context.StockTransactions
            .Where(t => t.TransactionType == "GRN" && t.ReferenceNumber == item.GRNNumber)
            .ToListAsync();
        _context.StockTransactions.RemoveRange(stockTxns);

        if (item.PurchaseOrderId.HasValue && item.PurchaseOrderId.Value > 0)
        {
            var order = await _context.PurchaseOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == item.PurchaseOrderId.Value);
            if (order != null)
            {
                foreach (var line in item.Items)
                {
                    var oItem = order.Items.FirstOrDefault(oi => oi.ProductId == line.ProductId);
                    if (oItem != null)
                    {
                        oItem.ReceivedQuantity = Math.Max(0m, oItem.ReceivedQuantity - line.Quantity);
                    }
                }

                var anyReceived = order.Items.Any(oi => oi.ReceivedQuantity > 0);
                var isInvoiced = await _context.PurchaseInvoices.AnyAsync(i => i.PurchaseOrderId == order.Id && i.IsActive);

                if (anyReceived)
                {
                    order.Status = "Partially Received";
                }
                else
                {
                    order.Status = isInvoiced ? "Invoiced" : "Pending";
                }
            }
        }

        await _context.SaveChangesAsync();
        return (true, $"Goods Receipt Note '{item.GRNNumber}' deleted successfully.");
    }

    // Purchase Invoice
    public async Task<List<PurchaseInvoice>> GetInvoicesAsync()
    {
        return await _context.PurchaseInvoices.Include(i => i.Supplier).Where(i => i.IsActive).ToListAsync();
    }

    public async Task<PurchaseInvoice?> GetInvoiceByIdAsync(int id)
    {
        return await _context.PurchaseInvoices
            .Include(i => i.Supplier)
            .Include(i => i.Items).ThenInclude(item => item.Product)
            .FirstOrDefaultAsync(i => i.Id == id);
    }

    public async Task<PurchaseInvoice> SaveInvoiceAsync(PurchaseInvoice invoice)
    {
        if (invoice.SupplierId <= 0)
            throw new InvalidOperationException("Supplier selection is required.");
        if (invoice.Items == null || !invoice.Items.Any() || invoice.Items.Any(i => i.Quantity <= 0 || i.Rate <= 0))
            throw new InvalidOperationException("Please add at least one valid line item with quantity > 0 and rate > 0.");

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var supplier = await _context.Suppliers.FindAsync(invoice.SupplierId)
                ?? throw new InvalidOperationException("Selected supplier was not found.");

            if (!string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
            {
                var invNumLower = invoice.InvoiceNumber.Trim().ToLowerInvariant();
                var dupInv = await _context.PurchaseInvoices.AnyAsync(i => i.InvoiceNumber.ToLower() == invNumLower && i.Id != invoice.Id && i.IsActive);
                if (dupInv)
                    throw new InvalidOperationException($"Purchase Invoice number '{invoice.InvoiceNumber}' already exists. Duplicate document numbers are not permitted.");
            }

            var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == invoice.CompanyId || c.IsActive);
            var isIntraState = GstHelper.IsIntraState(company?.State, company?.GSTNumber, supplier.State, supplier.GSTNumber);

            foreach (var item in invoice.Items)
            {
                var product = await _context.Products.FindAsync(item.ProductId)
                    ?? throw new InvalidOperationException("One or more selected products were not found.");

                item.ProductName = string.IsNullOrWhiteSpace(item.ProductName) ? product.ProductName : item.ProductName;
                item.Product = null;
                item.PurchaseInvoice = null;

                var taxableAmount = Math.Round(item.Quantity * item.Rate - item.DiscountAmount, 2);

                if (!invoice.WithGST)
                {
                    item.TaxPercentage = 0;
                    item.CGSTAmount = 0;
                    item.SGSTAmount = 0;
                    item.IGSTAmount = 0;
                    item.TaxAmount = 0;
                    item.Amount = taxableAmount;
                }
                else
                {
                    item.TaxPercentage = item.TaxPercentage == 0 ? product.GSTPercentage : item.TaxPercentage;
                    var lineTax = Math.Round(taxableAmount * (item.TaxPercentage / 100m), 2, MidpointRounding.AwayFromZero);
                    item.TaxAmount = lineTax;

                    if (isIntraState)
                    {
                        item.CGSTAmount = Math.Round(lineTax / 2m, 2, MidpointRounding.AwayFromZero);
                        item.SGSTAmount = lineTax - item.CGSTAmount;
                        item.IGSTAmount = 0m;
                    }
                    else
                    {
                        item.CGSTAmount = 0m;
                        item.SGSTAmount = 0m;
                        item.IGSTAmount = lineTax;
                    }

                    item.Amount = taxableAmount + lineTax;
                }
            }

            invoice.SubTotal = invoice.Items.Sum(i => Math.Round(i.Quantity * i.Rate - i.DiscountAmount, 2));
            invoice.TaxAmount = !invoice.WithGST ? 0m : invoice.Items.Sum(i => i.TaxAmount);
            invoice.GrandTotal = Math.Round(invoice.SubTotal + invoice.TaxAmount - invoice.DiscountAmount + invoice.RoundOff, 2);
            invoice.BalanceAmount = invoice.GrandTotal - invoice.PaidAmount;

            invoice.Supplier = null;

            if (invoice.Id == 0)
            {
                _context.PurchaseInvoices.Add(invoice);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.PurchaseInvoices.Include(i => i.Items).FirstOrDefaultAsync(i => i.Id == invoice.Id);
                if (existing == null)
                {
                    throw new UnauthorizedAccessException("Purchase Invoice not found or access denied for the current company context.");
                }

                var oldTransactions = await _context.StockTransactions
                    .Where(t => t.TransactionType == "Purchase" && t.ReferenceNumber == existing.InvoiceNumber)
                    .ToListAsync();
                _context.StockTransactions.RemoveRange(oldTransactions);

                // Only revert stock if previous invoice version was a direct purchase invoice (not backed by GRN)
                if (!existing.GoodsReceiptNoteId.HasValue || existing.GoodsReceiptNoteId.Value <= 0)
                {
                    foreach (var item in existing.Items)
                    {
                        var product = await _context.Products.FindAsync(item.ProductId);
                        if (product != null)
                        {
                            product.CurrentStock -= item.Quantity;
                        }
                    }
                }

                _context.PurchaseInvoiceItems.RemoveRange(existing.Items);
                invoice.CompanyId = existing.CompanyId;
                invoice.CreatedAt = existing.CreatedAt;
                invoice.CreatedBy = existing.CreatedBy;
                _context.Entry(existing).CurrentValues.SetValues(invoice);
                foreach (var item in invoice.Items)
                {
                    existing.Items.Add(item);
                }
                invoice = existing;
                await _context.SaveChangesAsync();
            }

            // Only move stock if NOT backed by a Goods Receipt Note (GRN already received physical inventory)
            var isCoveredByGRN = await IsInvoiceCoveredByGRNAsync(invoice);
            if (!isCoveredByGRN)
            {
                foreach (var item in invoice.Items)
                {
                    var product = await _context.Products.FindAsync(item.ProductId);
                    if (product != null)
                    {
                        product.CurrentStock += item.Quantity;
                        _context.StockTransactions.Add(new StockTransaction
                        {
                            TransactionDate = invoice.InvoiceDate,
                            TransactionType = "Purchase",
                            ReferenceNumber = invoice.InvoiceNumber,
                            ProductId = item.ProductId,
                            Quantity = item.Quantity,
                            Rate = item.Rate,
                            WarehouseId = product.WarehouseId,
                            Remarks = $"Purchase Invoice {invoice.InvoiceNumber}"
                        });
                    }
                }
            }

            var supplierLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName.Contains(supplier.SupplierName) || (!string.IsNullOrEmpty(supplier.SupplierCode) && l.LedgerCode == supplier.SupplierCode));
            if (supplierLedger == null)
            {
                supplierLedger = new Ledger
                {
                    LedgerCode = !string.IsNullOrWhiteSpace(supplier.SupplierCode) ? supplier.SupplierCode : $"SUPP-{supplier.Id}",
                    LedgerName = supplier.SupplierName,
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Sundry Creditors"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Cr"
                };
                _context.Ledgers.Add(supplierLedger);
                await _context.SaveChangesAsync();
            }

            var purchaseLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName == "Purchase Account" || l.LedgerCode == "PURCHASE");
            if (purchaseLedger == null)
            {
                purchaseLedger = new Ledger
                {
                    LedgerCode = "PURCHASE",
                    LedgerName = "Purchase Account",
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Purchase Accounts"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Dr"
                };
                _context.Ledgers.Add(purchaseLedger);
                await _context.SaveChangesAsync();
            }

            var existingVoucher = await _context.Vouchers.Include(v => v.Items).FirstOrDefaultAsync(v => v.ReferenceNumber == invoice.InvoiceNumber && v.VoucherType == "Journal");
            if (existingVoucher != null)
            {
                _context.Vouchers.Remove(existingVoucher);
                await _context.SaveChangesAsync();
            }

            var voucher = new Voucher
            {
                Id = 0,
                VoucherNumber = "JV-" + invoice.InvoiceNumber,
                VoucherDate = invoice.InvoiceDate,
                VoucherType = "Journal",
                ReferenceNumber = invoice.InvoiceNumber,
                Narration = $"Purchase invoice {invoice.InvoiceNumber} generated from supplier {supplier.SupplierName}",
                TotalAmount = invoice.GrandTotal
            };

            var totalCGST = invoice.Items.Sum(i => i.CGSTAmount);
            var totalSGST = invoice.Items.Sum(i => i.SGSTAmount);
            var totalIGST = invoice.Items.Sum(i => i.IGSTAmount);

            if (invoice.WithGST && (totalCGST > 0 || totalSGST > 0 || totalIGST > 0))
            {
                var sort = 1;
                voucher.Items.Add(new VoucherItem
                {
                    Id = 0,
                    LedgerId = purchaseLedger.Id,
                    DebitAmount = invoice.SubTotal,
                    CreditAmount = 0,
                    Particulars = $"To Purchase Dr",
                    SortOrder = sort++
                });

                if (totalCGST > 0)
                {
                    var cgstLedger = await GetOrCreateLedgerAsync("GST-IN-CGST", "Input CGST", "Duties & Taxes", "Asset", "Dr");
                    voucher.Items.Add(new VoucherItem
                    {
                        Id = 0,
                        LedgerId = cgstLedger.Id,
                        DebitAmount = totalCGST,
                        CreditAmount = 0,
                        Particulars = "To Input CGST",
                        SortOrder = sort++
                    });
                }

                if (totalSGST > 0)
                {
                    var sgstLedger = await GetOrCreateLedgerAsync("GST-IN-SGST", "Input SGST", "Duties & Taxes", "Asset", "Dr");
                    voucher.Items.Add(new VoucherItem
                    {
                        Id = 0,
                        LedgerId = sgstLedger.Id,
                        DebitAmount = totalSGST,
                        CreditAmount = 0,
                        Particulars = "To Input SGST",
                        SortOrder = sort++
                    });
                }

                if (totalIGST > 0)
                {
                    var igstLedger = await GetOrCreateLedgerAsync("GST-IN-IGST", "Input IGST", "Duties & Taxes", "Asset", "Dr");
                    voucher.Items.Add(new VoucherItem
                    {
                        Id = 0,
                        LedgerId = igstLedger.Id,
                        DebitAmount = totalIGST,
                        CreditAmount = 0,
                        Particulars = "To Input IGST",
                        SortOrder = sort++
                    });
                }

                voucher.Items.Add(new VoucherItem
                {
                    Id = 0,
                    LedgerId = supplierLedger.Id,
                    DebitAmount = 0,
                    CreditAmount = invoice.GrandTotal,
                    Particulars = $"By Credit to Supplier",
                    SortOrder = sort
                });
            }
            else
            {
                voucher.Items.Add(new VoucherItem
                {
                    Id = 0,
                    LedgerId = purchaseLedger.Id,
                    DebitAmount = invoice.GrandTotal,
                    CreditAmount = 0,
                    Particulars = $"To Purchase Dr",
                    SortOrder = 1
                });

                voucher.Items.Add(new VoucherItem
                {
                    Id = 0,
                    LedgerId = supplierLedger.Id,
                    DebitAmount = 0,
                    CreditAmount = invoice.GrandTotal,
                    Particulars = $"By Credit to Supplier",
                    SortOrder = 2
                });
            }

            _context.Vouchers.Add(voucher);

            // Update linked PurchaseOrder status if applicable
            if (invoice.PurchaseOrderId.HasValue && invoice.PurchaseOrderId.Value > 0)
            {
                var order = await _context.PurchaseOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == invoice.PurchaseOrderId.Value);
                if (order != null)
                {
                    var allReceived = order.Items.All(oi => oi.ReceivedQuantity >= oi.Quantity);
                    order.Status = allReceived ? "Completed" : "Invoiced";
                }
            }

            // Update linked GRN status if applicable
            if (invoice.GoodsReceiptNoteId.HasValue && invoice.GoodsReceiptNoteId.Value > 0)
            {
                var grn = await _context.GoodsReceiptNotes.FindAsync(invoice.GoodsReceiptNoteId.Value);
                if (grn != null)
                {
                    grn.Status = "Invoiced";
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();
            throw;
        }

        return invoice;
    }

    public async Task<(bool Success, string Message)> DeleteInvoiceAsync(int id)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var item = await _context.PurchaseInvoices.Include(i => i.Items).FirstOrDefaultAsync(i => i.Id == id);
            if (item == null) return (false, "Purchase Invoice not found or already removed.");

            item.IsActive = false;

            var isCoveredByGRN = await IsInvoiceCoveredByGRNAsync(item);
            if (!isCoveredByGRN)
            {
                foreach (var line in item.Items)
                {
                    var product = await _context.Products.FindAsync(line.ProductId);
                    if (product != null)
                    {
                        product.CurrentStock -= line.Quantity;
                    }
                }

                var stockTxns = await _context.StockTransactions
                    .Where(t => t.TransactionType == "Purchase" && t.ReferenceNumber == item.InvoiceNumber)
                    .ToListAsync();
                _context.StockTransactions.RemoveRange(stockTxns);
            }

            var voucher = await _context.Vouchers.Include(v => v.Items).FirstOrDefaultAsync(v => v.ReferenceNumber == item.InvoiceNumber);
            if (voucher != null)
            {
                _context.Vouchers.Remove(voucher);
            }

            if (item.PurchaseOrderId.HasValue && item.PurchaseOrderId.Value > 0)
            {
                var order = await _context.PurchaseOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == item.PurchaseOrderId.Value);
                if (order != null)
                {
                    var allReceived = order.Items.All(oi => oi.ReceivedQuantity >= oi.Quantity);
                    var anyReceived = order.Items.Any(oi => oi.ReceivedQuantity > 0);
                    if (allReceived) order.Status = "Received";
                    else if (anyReceived) order.Status = "Partially Received";
                    else order.Status = "Pending";
                }
            }

            if (item.GoodsReceiptNoteId.HasValue && item.GoodsReceiptNoteId.Value > 0)
            {
                var grn = await _context.GoodsReceiptNotes.FindAsync(item.GoodsReceiptNoteId.Value);
                if (grn != null)
                {
                    grn.Status = "Received";
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return (true, $"Purchase Invoice '{item.InvoiceNumber}' deleted and stock reverted successfully.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return (false, $"Failed to delete invoice: {ex.Message}");
        }
    }

    // Purchase Return
    public async Task<List<PurchaseReturn>> GetReturnsAsync()
    {
        return await _context.PurchaseReturns.Include(r => r.Supplier).Where(r => r.IsActive).ToListAsync();
    }

    public async Task<PurchaseReturn?> GetReturnByIdAsync(int id)
    {
        return await _context.PurchaseReturns
            .Include(r => r.Supplier)
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    public async Task<List<PurchaseInvoice>> GetInvoicesBySupplierIdAsync(int supplierId)
    {
        return await _context.PurchaseInvoices
            .Where(i => i.SupplierId == supplierId && i.IsActive && i.Status != "Cancelled")
            .OrderByDescending(i => i.InvoiceDate)
            .ToListAsync();
    }

    public async Task<List<ERP.ViewModels.ReturnItemDto>> GetReturnableInvoiceItemsAsync(int invoiceId, int? excludeReturnId = null)
    {
        var invoice = await _context.PurchaseInvoices
            .Include(i => i.Items)
            .ThenInclude(it => it.Product)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.IsActive);

        if (invoice == null) return new List<ERP.ViewModels.ReturnItemDto>();

        var previousReturnItems = await _context.PurchaseReturnItems
            .Include(ri => ri.PurchaseReturn)
            .Where(ri => ri.PurchaseReturn != null && ri.PurchaseReturn.PurchaseInvoiceId == invoiceId &&
                         ri.PurchaseReturn.IsActive && (!excludeReturnId.HasValue || ri.PurchaseReturnId != excludeReturnId.Value))
            .GroupBy(ri => ri.ProductId)
            .Select(g => new { ProductId = g.Key, TotalReturned = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.ProductId, x => x.TotalReturned);

        var result = new List<ERP.ViewModels.ReturnItemDto>();
        foreach (var item in invoice.Items)
        {
            previousReturnItems.TryGetValue(item.ProductId, out var alreadyReturned);
            var availableQty = Math.Max(0m, item.Quantity - alreadyReturned);

            result.Add(new ERP.ViewModels.ReturnItemDto
            {
                ProductId = item.ProductId,
                ProductCode = item.Product?.ProductCode ?? "",
                ProductName = item.ProductName,
                UnitName = item.UnitName,
                InvoicedQuantity = item.Quantity,
                PreviouslyReturnedQuantity = alreadyReturned,
                AvailableReturnQuantity = availableQty,
                Rate = item.Rate,
                TaxPercentage = item.TaxPercentage,
                TaxAmount = Math.Round(availableQty * item.Rate * (item.TaxPercentage / 100m), 2),
                Amount = (availableQty * item.Rate) + Math.Round(availableQty * item.Rate * (item.TaxPercentage / 100m), 2)
            });
        }

        return result;
    }

    public async Task<PurchaseReturn> SaveReturnAsync(PurchaseReturn purchaseReturn)
    {
        if (purchaseReturn.SupplierId <= 0)
            throw new InvalidOperationException("Supplier selection is required.");
        if (purchaseReturn.Items == null || !purchaseReturn.Items.Any() || purchaseReturn.Items.Any(i => i.Quantity <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid return quantity > 0.");

        if (purchaseReturn.Id == 0 && !string.IsNullOrWhiteSpace(purchaseReturn.ReturnNumber))
        {
            var exists = await _context.PurchaseReturns.AnyAsync(r => r.ReturnNumber == purchaseReturn.ReturnNumber && r.IsActive);
            if (exists)
                throw new InvalidOperationException($"Purchase Return '{purchaseReturn.ReturnNumber}' already exists.");
        }

        var supplier = await _context.Suppliers.FindAsync(purchaseReturn.SupplierId);
        if (supplier == null)
            throw new InvalidOperationException("Supplier not found.");

        PurchaseInvoice? invoice = null;
        if (purchaseReturn.PurchaseInvoiceId.HasValue && purchaseReturn.PurchaseInvoiceId.Value > 0)
        {
            invoice = await _context.PurchaseInvoices
                .Include(i => i.Items)
                .FirstOrDefaultAsync(i => i.Id == purchaseReturn.PurchaseInvoiceId.Value && i.IsActive);

            if (invoice == null)
                throw new InvalidOperationException("Selected Purchase Invoice was not found or is inactive.");

            if (invoice.SupplierId != purchaseReturn.SupplierId)
                throw new InvalidOperationException("Selected purchase invoice does not belong to the selected supplier.");

            // Validate return quantities against remaining returnable quantities on the original invoice
            var previousReturnItems = await _context.PurchaseReturnItems
                .Include(ri => ri.PurchaseReturn)
                .Where(ri => ri.PurchaseReturn != null && ri.PurchaseReturn.PurchaseInvoiceId == invoice.Id &&
                             ri.PurchaseReturn.IsActive && (purchaseReturn.Id == 0 || ri.PurchaseReturnId != purchaseReturn.Id))
                .GroupBy(ri => ri.ProductId)
                .Select(g => new { ProductId = g.Key, TotalReturned = g.Sum(x => x.Quantity) })
                .ToDictionaryAsync(x => x.ProductId, x => x.TotalReturned);

            foreach (var item in purchaseReturn.Items)
            {
                var origLine = invoice.Items.FirstOrDefault(i => i.ProductId == item.ProductId);
                if (origLine == null)
                    throw new InvalidOperationException($"Product ID #{item.ProductId} ('{item.ProductName}') does not belong to Purchase Invoice '{invoice.InvoiceNumber}'.");

                previousReturnItems.TryGetValue(item.ProductId, out var prevReturned);
                var maxAvailable = origLine.Quantity - prevReturned;
                if (item.Quantity > maxAvailable)
                {
                    throw new InvalidOperationException($"Return quantity {item.Quantity} for product '{origLine.ProductName}' exceeds maximum returnable quantity ({maxAvailable}) for invoice '{invoice.InvoiceNumber}'.");
                }

                if (item.Rate <= 0) item.Rate = origLine.Rate;
                if (item.TaxPercentage == 0 && purchaseReturn.WithGST) item.TaxPercentage = origLine.TaxPercentage;
            }
        }

        // Recalculate item taxes and amounts
        foreach (var item in purchaseReturn.Items)
        {
            var lineSubTotal = item.Quantity * item.Rate;
            item.TaxAmount = purchaseReturn.WithGST ? Math.Round(lineSubTotal * (item.TaxPercentage / 100m), 2) : 0m;
            item.Amount = lineSubTotal + item.TaxAmount;
        }

        purchaseReturn.SubTotal = purchaseReturn.Items.Sum(i => i.Quantity * i.Rate);
        purchaseReturn.TaxAmount = purchaseReturn.WithGST ? purchaseReturn.Items.Sum(i => i.TaxAmount) : 0m;
        purchaseReturn.GrandTotal = purchaseReturn.SubTotal + purchaseReturn.TaxAmount;

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (purchaseReturn.Id == 0)
            {
                _context.PurchaseReturns.Add(purchaseReturn);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.PurchaseReturns
                    .Include(r => r.Items)
                    .FirstOrDefaultAsync(r => r.Id == purchaseReturn.Id);

                if (existing != null)
                {
                    // Revert old stock deduction
                    foreach (var oldItem in existing.Items)
                    {
                        var prod = await _context.Products.FindAsync(oldItem.ProductId);
                        if (prod != null)
                        {
                            prod.CurrentStock += oldItem.Quantity;
                        }
                    }

                    // Remove old stock transactions
                    var oldStockTxns = await _context.StockTransactions
                        .Where(t => t.TransactionType == "Purchase Return" && t.ReferenceNumber == existing.ReturnNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldStockTxns);

                    // Remove old vouchers
                    var oldVouchers = await _context.Vouchers
                        .Include(v => v.Items)
                        .Where(v => v.ReferenceNumber == existing.ReturnNumber && (v.VoucherType == "DebitNote" || v.VoucherType == "Journal"))
                        .ToListAsync();
                    _context.Vouchers.RemoveRange(oldVouchers);

                    // Revert invoice balance deduction if linked
                    if (existing.PurchaseInvoiceId.HasValue)
                    {
                        var oldInv = await _context.PurchaseInvoices.FindAsync(existing.PurchaseInvoiceId.Value);
                        if (oldInv != null)
                        {
                            oldInv.BalanceAmount += existing.GrandTotal;
                        }
                    }

                    _context.PurchaseReturnItems.RemoveRange(existing.Items);
                    purchaseReturn.CompanyId = existing.CompanyId;
                    _context.Entry(existing).CurrentValues.SetValues(purchaseReturn);
                    foreach (var item in purchaseReturn.Items)
                    {
                        existing.Items.Add(item);
                    }
                    purchaseReturn = existing;
                    await _context.SaveChangesAsync();
                }
            }

            // Deduct returned goods from warehouse and record stock transactions
            foreach (var item in purchaseReturn.Items)
            {
                var prod = await _context.Products.FindAsync(item.ProductId);
                if (prod != null)
                {
                    prod.CurrentStock -= item.Quantity;

                    _context.StockTransactions.Add(new StockTransaction
                    {
                        TransactionDate = purchaseReturn.ReturnDate,
                        TransactionType = "Purchase Return",
                        ReferenceNumber = purchaseReturn.ReturnNumber,
                        ProductId = item.ProductId,
                        Quantity = -item.Quantity,
                        Rate = item.Rate,
                        WarehouseId = prod.WarehouseId,
                        Remarks = $"Purchase Return {purchaseReturn.ReturnNumber} (Invoice: {invoice?.InvoiceNumber ?? "N/A"})"
                    });
                }
            }

            // Accounting Entries: Debit Note
            var supplierLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName.Contains(supplier.SupplierName) || (!string.IsNullOrEmpty(supplier.SupplierCode) && l.LedgerCode == supplier.SupplierCode));
            if (supplierLedger == null)
            {
                supplierLedger = new Ledger
                {
                    LedgerCode = !string.IsNullOrWhiteSpace(supplier.SupplierCode) ? supplier.SupplierCode : $"SUPP-{supplier.Id}",
                    LedgerName = supplier.SupplierName,
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Sundry Creditors"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Cr"
                };
                _context.Ledgers.Add(supplierLedger);
                await _context.SaveChangesAsync();
            }

            var purchaseReturnLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName == "Purchase Return Account" || l.LedgerName == "Purchase Returns");
            if (purchaseReturnLedger == null)
            {
                purchaseReturnLedger = new Ledger
                {
                    LedgerCode = "PUR-RET-01",
                    LedgerName = "Purchase Return Account",
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Purchase Accounts"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Cr"
                };
                _context.Ledgers.Add(purchaseReturnLedger);
                await _context.SaveChangesAsync();
            }

            var voucher = new Voucher
            {
                VoucherNumber = "DN-" + purchaseReturn.ReturnNumber,
                VoucherDate = purchaseReturn.ReturnDate,
                VoucherType = "DebitNote",
                ReferenceNumber = purchaseReturn.ReturnNumber,
                Narration = $"Debit Note for Purchase Return {purchaseReturn.ReturnNumber} against invoice {invoice?.InvoiceNumber ?? "N/A"} for supplier {supplier.SupplierName}",
                TotalAmount = purchaseReturn.GrandTotal
            };

            // Debit Supplier Account (reduces payable owed to supplier)
            voucher.Items.Add(new VoucherItem
            {
                LedgerId = supplierLedger.Id,
                DebitAmount = purchaseReturn.GrandTotal,
                CreditAmount = 0,
                Particulars = $"To Supplier Debit Note: {purchaseReturn.ReturnNumber}",
                SortOrder = 1
            });

            // Credit Purchase Return Account (reduces purchase expense)
            voucher.Items.Add(new VoucherItem
            {
                LedgerId = purchaseReturnLedger.Id,
                DebitAmount = 0,
                CreditAmount = purchaseReturn.GrandTotal,
                Particulars = $"By Purchase Return: {purchaseReturn.ReturnNumber}",
                SortOrder = 2
            });

            _context.Vouchers.Add(voucher);

            // Update original purchase invoice balance amount
            if (invoice != null)
            {
                invoice.BalanceAmount = Math.Max(0m, invoice.BalanceAmount - purchaseReturn.GrandTotal);
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();
            throw;
        }

        return purchaseReturn;
    }

    public async Task<(bool Success, string Message)> DeleteReturnAsync(int id)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var item = await _context.PurchaseReturns.Include(r => r.Items).FirstOrDefaultAsync(r => r.Id == id);
            if (item == null) return (false, "Purchase Return not found or already removed.");

            item.IsActive = false;

            // 1. Revert deducted stock
            foreach (var line in item.Items)
            {
                var prod = await _context.Products.FindAsync(line.ProductId);
                if (prod != null)
                {
                    prod.CurrentStock += line.Quantity;
                }
            }

            // 2. Remove stock transactions
            var stockTxns = await _context.StockTransactions
                .Where(t => t.TransactionType == "Purchase Return" && t.ReferenceNumber == item.ReturnNumber)
                .ToListAsync();
            _context.StockTransactions.RemoveRange(stockTxns);

            // 3. Remove Debit Note vouchers
            var vouchers = await _context.Vouchers
                .Include(v => v.Items)
                .Where(v => v.ReferenceNumber == item.ReturnNumber && (v.VoucherType == "DebitNote" || v.VoucherType == "Journal"))
                .ToListAsync();
            _context.Vouchers.RemoveRange(vouchers);

            // 4. Revert invoice balance deduction
            if (item.PurchaseInvoiceId.HasValue)
            {
                var invoice = await _context.PurchaseInvoices.FindAsync(item.PurchaseInvoiceId.Value);
                if (invoice != null)
                {
                    invoice.BalanceAmount += item.GrandTotal;
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return (true, $"Purchase Return '{item.ReturnNumber}' deleted, stock restored and debit note reversed successfully.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return (false, $"Failed to delete purchase return: {ex.Message}");
        }
    }

    private async Task<bool> IsInvoiceCoveredByGRNAsync(PurchaseInvoice invoice)
    {
        if (invoice.GoodsReceiptNoteId.HasValue && invoice.GoodsReceiptNoteId.Value > 0)
            return true;

        if (!string.IsNullOrWhiteSpace(invoice.ReferenceNumber))
        {
            var matchGRNNo = await _context.GoodsReceiptNotes
                .AnyAsync(g => g.IsActive && g.GRNNumber.ToLower() == invoice.ReferenceNumber.Trim().ToLower());
            if (matchGRNNo) return true;
        }

        if (invoice.PurchaseOrderId.HasValue && invoice.PurchaseOrderId.Value > 0)
        {
            var matchPOId = await _context.GoodsReceiptNotes
                .AnyAsync(g => g.IsActive && g.PurchaseOrderId == invoice.PurchaseOrderId.Value);
            if (matchPOId) return true;
        }

        return false;
    }

    public async Task<GoodsReceiptNote> ConvertOrderToGRNAsync(int orderId)
    {
        var order = await _context.PurchaseOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.IsActive);

        if (order == null)
            throw new InvalidOperationException("Purchase Order not found.");
        if (order.Status == "Cancelled")
            throw new InvalidOperationException($"Purchase Order '{order.OrderNumber}' is cancelled.");
        if (order.Status == "Received" || order.Status == "Completed")
            throw new InvalidOperationException($"Purchase Order '{order.OrderNumber}' has already been fully received.");

        var pendingItems = order.Items.Where(i => i.Quantity > i.ReceivedQuantity).ToList();
        if (!pendingItems.Any())
            throw new InvalidOperationException($"All items in Purchase Order '{order.OrderNumber}' have already been received.");

        var grnCount = await _context.GoodsReceiptNotes.CountAsync() + 1;
        var grn = new GoodsReceiptNote
        {
            CompanyId = order.CompanyId,
            GRNNumber = $"GRN-{DateTime.Today:yyyyMMdd}-{grnCount:D4}",
            GRNDate = DateTime.Today,
            SupplierId = order.SupplierId,
            PurchaseOrderId = order.Id,
            Status = "Received",
            Notes = $"GRN against Purchase Order {order.OrderNumber}. {order.Notes}",
            WithGST = order.WithGST
        };

        foreach (var oItem in pendingItems)
        {
            var unreceivedQty = oItem.Quantity - oItem.ReceivedQuantity;
            var lineTax = order.WithGST ? Math.Round(unreceivedQty * oItem.Rate * (oItem.TaxPercentage / 100m), 2) : 0m;
            grn.Items.Add(new GoodsReceiptNoteItem
            {
                ProductId = oItem.ProductId,
                ProductName = oItem.ProductName,
                UnitName = oItem.UnitName,
                Quantity = unreceivedQty,
                Rate = oItem.Rate,
                TaxPercentage = oItem.TaxPercentage,
                TaxAmount = lineTax,
                Amount = (unreceivedQty * oItem.Rate) + lineTax,
                SortOrder = oItem.SortOrder
            });
        }

        grn.SubTotal = grn.Items.Sum(i => i.Quantity * i.Rate);
        grn.TaxAmount = order.WithGST ? grn.Items.Sum(i => i.TaxAmount) : 0m;
        grn.GrandTotal = grn.SubTotal + grn.TaxAmount;

        return await SaveGRNAsync(grn);
    }

    public async Task<PurchaseInvoice> ConvertOrderToInvoiceAsync(int orderId)
    {
        var order = await _context.PurchaseOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.IsActive);

        if (order == null)
            throw new InvalidOperationException("Purchase Order not found.");
        if (order.Status == "Cancelled")
            throw new InvalidOperationException($"Purchase Order '{order.OrderNumber}' is cancelled.");
        if (order.Status == "Invoiced" || order.Status == "Completed")
            throw new InvalidOperationException($"Purchase Order '{order.OrderNumber}' has already been invoiced.");

        var existingInvoice = await _context.PurchaseInvoices
            .FirstOrDefaultAsync(i => i.PurchaseOrderId == order.Id && i.IsActive && i.Status != "Cancelled");
        if (existingInvoice != null)
            throw new InvalidOperationException($"Purchase Invoice '{existingInvoice.InvoiceNumber}' already exists for Purchase Order '{order.OrderNumber}'.");

        var grn = await _context.GoodsReceiptNotes
            .FirstOrDefaultAsync(g => g.PurchaseOrderId == order.Id && g.IsActive);

        var billNumber = await GenerateBillNumberAsync("purchase");

        var invoice = new PurchaseInvoice
        {
            CompanyId = order.CompanyId,
            InvoiceNumber = billNumber,
            InvoiceDate = DateTime.Today,
            SupplierId = order.SupplierId,
            PurchaseOrderId = order.Id,
            GoodsReceiptNoteId = grn?.Id,
            ReferenceNumber = grn?.GRNNumber ?? order.OrderNumber,
            Status = "Posted",
            Notes = $"Invoice against Purchase Order {order.OrderNumber}. {order.Notes}",
            WithGST = order.WithGST,
            SubTotal = order.SubTotal,
            TaxAmount = order.TaxAmount,
            DiscountAmount = order.DiscountAmount,
            GrandTotal = order.GrandTotal,
            PaidAmount = 0m,
            BalanceAmount = order.GrandTotal
        };

        foreach (var oItem in order.Items)
        {
            invoice.Items.Add(new PurchaseInvoiceItem
            {
                ProductId = oItem.ProductId,
                ProductName = oItem.ProductName,
                UnitName = oItem.UnitName,
                Quantity = oItem.Quantity,
                Rate = oItem.Rate,
                Discount = oItem.Discount,
                TaxPercentage = oItem.TaxPercentage,
                TaxAmount = oItem.TaxAmount,
                Amount = oItem.Amount,
                SortOrder = oItem.SortOrder
            });
        }

        await SaveInvoiceAsync(invoice);
        return invoice;
    }

    public async Task<PurchaseInvoice> ConvertGRNToInvoiceAsync(int grnId)
    {
        var grn = await _context.GoodsReceiptNotes
            .Include(g => g.Items)
            .FirstOrDefaultAsync(g => g.Id == grnId && g.IsActive);

        if (grn == null)
            throw new InvalidOperationException("Goods Receipt Note not found.");
        if (grn.Status == "Cancelled")
            throw new InvalidOperationException($"Goods Receipt Note '{grn.GRNNumber}' is cancelled.");
        if (grn.Status == "Invoiced")
            throw new InvalidOperationException($"Goods Receipt Note '{grn.GRNNumber}' has already been invoiced.");

        var existingInvoice = await _context.PurchaseInvoices
            .FirstOrDefaultAsync(i => i.GoodsReceiptNoteId == grn.Id && i.IsActive && i.Status != "Cancelled");
        if (existingInvoice != null)
            throw new InvalidOperationException($"Purchase Invoice '{existingInvoice.InvoiceNumber}' already exists for GRN '{grn.GRNNumber}'.");

        var billNumber = await GenerateBillNumberAsync("purchase");

        var invoice = new PurchaseInvoice
        {
            CompanyId = grn.CompanyId,
            InvoiceNumber = billNumber,
            InvoiceDate = DateTime.Today,
            SupplierId = grn.SupplierId,
            PurchaseOrderId = grn.PurchaseOrderId,
            GoodsReceiptNoteId = grn.Id,
            ReferenceNumber = grn.GRNNumber,
            Status = "Posted",
            Notes = $"Invoice against GRN {grn.GRNNumber}. {grn.Notes}",
            WithGST = grn.WithGST,
            SubTotal = grn.SubTotal,
            TaxAmount = grn.TaxAmount,
            DiscountAmount = 0m,
            GrandTotal = grn.GrandTotal,
            PaidAmount = 0m,
            BalanceAmount = grn.GrandTotal
        };

        foreach (var gItem in grn.Items)
        {
            invoice.Items.Add(new PurchaseInvoiceItem
            {
                ProductId = gItem.ProductId,
                ProductName = gItem.ProductName,
                UnitName = gItem.UnitName,
                Quantity = gItem.Quantity,
                Rate = gItem.Rate,
                TaxPercentage = gItem.TaxPercentage,
                TaxAmount = gItem.TaxAmount,
                Amount = gItem.Amount,
                SortOrder = gItem.SortOrder
            });
        }

        await SaveInvoiceAsync(invoice);
        grn.Status = "Invoiced";
        await _context.SaveChangesAsync();
        return invoice;
    }

    public async Task<List<PurchaseOrder>> GetOrdersBySupplierIdAsync(int supplierId)
    {
        return await _context.PurchaseOrders
            .Where(o => o.SupplierId == supplierId && o.IsActive && o.Status != "Cancelled")
            .OrderByDescending(o => o.OrderDate)
            .ToListAsync();
    }

    public async Task<List<GoodsReceiptNote>> GetGRNsBySupplierIdAsync(int supplierId)
    {
        return await _context.GoodsReceiptNotes
            .Where(g => g.SupplierId == supplierId && g.IsActive && g.Status != "Cancelled")
            .OrderByDescending(g => g.GRNDate)
            .ToListAsync();
    }

    public async Task<List<ERP.ViewModels.OrderItemPendingDto>> GetOrderPendingItemsForReceiptAsync(int orderId)
    {
        var order = await _context.PurchaseOrders
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.IsActive);

        if (order == null) return new List<ERP.ViewModels.OrderItemPendingDto>();

        return order.Items.Select(i => new ERP.ViewModels.OrderItemPendingDto
        {
            ProductId = i.ProductId,
            ProductCode = i.Product?.ProductCode ?? "",
            ProductName = i.ProductName,
            UnitName = i.UnitName,
            OrderedQuantity = i.Quantity,
            FulfilledQuantity = i.ReceivedQuantity,
            PendingQuantity = Math.Max(0m, i.Quantity - i.ReceivedQuantity),
            Rate = i.Rate,
            Discount = i.Discount,
            TaxPercentage = i.TaxPercentage,
            TaxAmount = i.TaxAmount,
            Amount = i.Amount,
            SortOrder = i.SortOrder
        }).ToList();
    }

    private async Task<string> GenerateBillNumberAsync(string billType)
    {
        var company = await _context.Companies.FirstOrDefaultAsync(c => c.IsActive);
        if (_settingsService != null && company != null)
        {
            var docType = billType.Equals("purchase", StringComparison.OrdinalIgnoreCase) ? "PurchaseInvoice" : "SalesInvoice";
            return await _settingsService.ReserveNextDocumentNumberAsync(company.Id, null, docType);
        }

        if (company == null)
        {
            var prefix = billType.Equals("purchase", StringComparison.OrdinalIgnoreCase) ? "PINV" : "SINV";
            return $"{prefix}-{DateTime.Today:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
        }

        var isPurchase = billType.Equals("purchase", StringComparison.OrdinalIgnoreCase);
        var number = isPurchase ? (company.PurchaseBillNextNumber > 0 ? company.PurchaseBillNextNumber : 1) : (company.SalesBillNextNumber > 0 ? company.SalesBillNextNumber : 1);
        var prefixStr = isPurchase ? (string.IsNullOrEmpty(company.PurchaseBillPrefix) ? "PINV" : company.PurchaseBillPrefix) : (string.IsNullOrEmpty(company.SalesBillPrefix) ? "SINV" : company.SalesBillPrefix);
        var billNumber = $"{prefixStr}{number:D6}";

        if (isPurchase)
        {
            company.PurchaseBillNextNumber = number + 1;
        }
        else
        {
            company.SalesBillNextNumber = number + 1;
        }

        company.UpdatedAt = DateTime.Now;
        await _context.SaveChangesAsync();
        return billNumber;
    }

    private async Task<Ledger> GetOrCreateLedgerAsync(string ledgerCode, string ledgerName, string groupName, string groupType, string balanceType)
    {
        var ledger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName == ledgerName || l.LedgerCode == ledgerCode);
        if (ledger != null) return ledger;

        var group = await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == groupName);
        if (group == null)
        {
            group = new AccountGroup
            {
                GroupName = groupName,
                GroupType = groupType,
                IsActive = true
            };
            _context.AccountGroups.Add(group);
            await _context.SaveChangesAsync();
        }

        ledger = new Ledger
        {
            LedgerCode = ledgerCode,
            LedgerName = ledgerName,
            AccountGroupId = group.Id,
            OpeningBalance = 0,
            BalanceType = balanceType,
            IsActive = true
        };
        _context.Ledgers.Add(ledger);
        await _context.SaveChangesAsync();
        return ledger;
    }
}
