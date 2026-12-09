using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Interfaces;
using ERP.Models;

namespace ERP.Services;

public class InventoryService : IInventoryService
{
    private readonly AppDbContext _context;

    public InventoryService(AppDbContext context)
    {
        _context = context;
    }

    // Stock Opening
    public async Task<List<Product>> GetProductsForOpeningStockAsync()
    {
        return await _context.Products
            .Include(p => p.Warehouse)
            .Include(p => p.Unit)
            .Where(p => p.IsActive)
            .ToListAsync();
    }

    public async Task UpdateOpeningStockAsync(int productId, decimal quantity, int? warehouseId = null)
    {
        var product = await _context.Products.FindAsync(productId);
        if (product != null)
        {
            if (warehouseId.HasValue && warehouseId.Value > 0)
            {
                product.WarehouseId = warehouseId.Value;
            }

            // Calculate stock difference to adjust current stock
            var difference = quantity - product.OpeningStock;
            product.OpeningStock = quantity;
            product.CurrentStock += difference;

            // Log or update StockTransaction for Opening Stock
            var refNo = $"OP-{product.ProductCode}";
            var existingTx = await _context.StockTransactions
                .FirstOrDefaultAsync(t => t.TransactionType == "Opening" && t.ReferenceNumber == refNo && t.ProductId == productId);

            var targetWarehouseId = warehouseId ?? product.WarehouseId;

            if (existingTx != null)
            {
                existingTx.Quantity = quantity;
                existingTx.TransactionDate = DateTime.Now;
                if (targetWarehouseId.HasValue)
                {
                    existingTx.WarehouseId = targetWarehouseId;
                }
            }
            else
            {
                _context.StockTransactions.Add(new StockTransaction
                {
                    ProductId = productId,
                    Quantity = quantity,
                    TransactionType = "Opening",
                    ReferenceNumber = refNo,
                    TransactionDate = DateTime.Now,
                    Remarks = $"Opening Stock registered for {product.ProductName}",
                    Rate = product.PurchasePrice,
                    WarehouseId = targetWarehouseId
                });
            }

            await _context.SaveChangesAsync();
        }
    }

    // Stock Transfer
    public async Task<List<StockTransfer>> GetStockTransfersAsync()
    {
        return await _context.StockTransfers
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Where(t => t.IsActive)
            .ToListAsync();
    }

    public async Task<StockTransfer?> GetStockTransferByIdAsync(int id)
    {
        return await _context.StockTransfers
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.Items)
            .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(t => t.Id == id);
    }

    public async Task<StockTransfer> SaveStockTransferAsync(StockTransfer transfer)
    {
        if (transfer.FromWarehouseId <= 0 || transfer.ToWarehouseId <= 0)
            throw new InvalidOperationException("Both source and destination warehouses are required.");
        if (transfer.FromWarehouseId == transfer.ToWarehouseId)
            throw new InvalidOperationException("Source warehouse and destination warehouse cannot be the same.");
        if (transfer.Items == null || !transfer.Items.Any() || transfer.Items.Any(i => i.Quantity <= 0))
            throw new InvalidOperationException("Please add at least one line item with a transfer quantity greater than 0.");

        if (transfer.Id == 0 && !string.IsNullOrWhiteSpace(transfer.TransferNumber))
        {
            var exists = await _context.StockTransfers.AnyAsync(t => t.TransferNumber == transfer.TransferNumber && t.IsActive);
            if (exists)
                throw new InvalidOperationException($"Stock Transfer '{transfer.TransferNumber}' already exists.");
        }

        using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (transfer.Id == 0)
            {
                _context.StockTransfers.Add(transfer);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.StockTransfers
                    .Include(t => t.Items)
                    .FirstOrDefaultAsync(t => t.Id == transfer.Id);

                if (existing != null)
                {
                    var oldTxs = await _context.StockTransactions
                        .Where(t => (t.TransactionType == "Transfer-In" || t.TransactionType == "Transfer-Out") && t.ReferenceNumber == existing.TransferNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldTxs);

                    _context.StockTransferItems.RemoveRange(existing.Items);
                    _context.Entry(existing).CurrentValues.SetValues(transfer);
                    foreach (var item in transfer.Items)
                    {
                        existing.Items.Add(item);
                    }
                    transfer = existing;
                    await _context.SaveChangesAsync();
                }
            }

            foreach (var item in transfer.Items)
            {
                _context.StockTransactions.Add(new StockTransaction
                {
                    TransactionDate = transfer.TransferDate,
                    TransactionType = "Transfer-Out",
                    ReferenceNumber = transfer.TransferNumber,
                    ProductId = item.ProductId,
                    Quantity = -item.Quantity,
                    WarehouseId = transfer.FromWarehouseId,
                    Remarks = $"Transfer to warehouse ID #{transfer.ToWarehouseId}"
                });

                _context.StockTransactions.Add(new StockTransaction
                {
                    TransactionDate = transfer.TransferDate,
                    TransactionType = "Transfer-In",
                    ReferenceNumber = transfer.TransferNumber,
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    WarehouseId = transfer.ToWarehouseId,
                    Remarks = $"Transfer from warehouse ID #{transfer.FromWarehouseId}"
                });
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return transfer;
    }

    public async Task<(bool Success, string Message)> DeleteStockTransferAsync(int id)
    {
        var transfer = await _context.StockTransfers.FindAsync(id);
        if (transfer == null) return (false, "Stock Transfer not found or already removed.");

        transfer.IsActive = false;

        var txs = await _context.StockTransactions
            .Where(t => (t.TransactionType == "Transfer-In" || t.TransactionType == "Transfer-Out") && t.ReferenceNumber == transfer.TransferNumber)
            .ToListAsync();
        _context.StockTransactions.RemoveRange(txs);

        await _context.SaveChangesAsync();
        return (true, $"Stock Transfer '{transfer.TransferNumber}' deleted successfully.");
    }

    // Stock Adjustment
    public async Task<List<StockAdjustment>> GetStockAdjustmentsAsync()
    {
        return await _context.StockAdjustments
            .Include(a => a.Warehouse)
            .Where(a => a.IsActive)
            .ToListAsync();
    }

    public async Task<StockAdjustment?> GetStockAdjustmentByIdAsync(int id)
    {
        return await _context.StockAdjustments
            .Include(a => a.Warehouse)
            .Include(a => a.Items)
            .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<StockAdjustment> SaveStockAdjustmentAsync(StockAdjustment adjustment)
    {
        if (adjustment.WarehouseId <= 0)
            throw new InvalidOperationException("Warehouse selection is required.");
        if (adjustment.Items == null || !adjustment.Items.Any() || adjustment.Items.Any(i => i.Quantity <= 0))
            throw new InvalidOperationException("Please add at least one line item with adjustment quantity > 0.");

        if (adjustment.Id == 0 && !string.IsNullOrWhiteSpace(adjustment.AdjustmentNumber))
        {
            var exists = await _context.StockAdjustments.AnyAsync(a => a.AdjustmentNumber == adjustment.AdjustmentNumber && a.IsActive);
            if (exists)
                throw new InvalidOperationException($"Stock Adjustment '{adjustment.AdjustmentNumber}' already exists.");
        }

        using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (adjustment.Id == 0)
            {
                _context.StockAdjustments.Add(adjustment);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.StockAdjustments
                    .Include(a => a.Items)
                    .FirstOrDefaultAsync(a => a.Id == adjustment.Id);

                if (existing != null)
                {
                    var oldTxs = await _context.StockTransactions
                        .Where(t => t.TransactionType == "Adjustment" && t.ReferenceNumber == existing.AdjustmentNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldTxs);

                    foreach (var item in existing.Items)
                    {
                        var prod = await _context.Products.FindAsync(item.ProductId);
                        if (prod != null)
                        {
                            if (existing.AdjustmentType == "Addition")
                                prod.CurrentStock -= item.Quantity;
                            else
                                prod.CurrentStock += item.Quantity;
                        }
                    }

                    _context.StockAdjustmentItems.RemoveRange(existing.Items);
                    _context.Entry(existing).CurrentValues.SetValues(adjustment);
                    foreach (var item in adjustment.Items)
                    {
                        existing.Items.Add(item);
                    }
                    adjustment = existing;
                    await _context.SaveChangesAsync();
                }
            }

            foreach (var item in adjustment.Items)
            {
                var prod = await _context.Products.FindAsync(item.ProductId);
                if (prod != null)
                {
                    var qty = adjustment.AdjustmentType == "Addition" ? item.Quantity : -item.Quantity;
                    prod.CurrentStock += qty;

                    _context.StockTransactions.Add(new StockTransaction
                    {
                        TransactionDate = adjustment.AdjustmentDate,
                        TransactionType = "Adjustment",
                        ReferenceNumber = adjustment.AdjustmentNumber,
                        ProductId = item.ProductId,
                        Quantity = qty,
                        Rate = item.Rate,
                        WarehouseId = adjustment.WarehouseId,
                        Remarks = $"Stock Adjustment ({adjustment.AdjustmentType}): {adjustment.Remarks}"
                    });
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

        return adjustment;
    }

    public async Task<(bool Success, string Message)> DeleteStockAdjustmentAsync(int id)
    {
        var adjustment = await _context.StockAdjustments.Include(a => a.Items).FirstOrDefaultAsync(a => a.Id == id);
        if (adjustment == null) return (false, "Stock Adjustment not found or already removed.");

        adjustment.IsActive = false;

        foreach (var item in adjustment.Items)
        {
            var prod = await _context.Products.FindAsync(item.ProductId);
            if (prod != null)
            {
                if (adjustment.AdjustmentType == "Addition")
                    prod.CurrentStock -= item.Quantity;
                else
                    prod.CurrentStock += item.Quantity;
            }
        }

        var txs = await _context.StockTransactions
            .Where(t => t.TransactionType == "Adjustment" && t.ReferenceNumber == adjustment.AdjustmentNumber)
            .ToListAsync();
        _context.StockTransactions.RemoveRange(txs);

        await _context.SaveChangesAsync();
        return (true, $"Stock Adjustment '{adjustment.AdjustmentNumber}' deleted and stock reverted successfully.");
    }

    // Physical Stock Verification
    public async Task<List<PhysicalStockVerification>> GetPhysicalStockVerificationsAsync()
    {
        return await _context.PhysicalStockVerifications
            .Include(v => v.Warehouse)
            .Where(v => v.IsActive)
            .ToListAsync();
    }

    public async Task<PhysicalStockVerification?> GetPhysicalStockVerificationByIdAsync(int id)
    {
        return await _context.PhysicalStockVerifications
            .Include(v => v.Warehouse)
            .Include(v => v.Items)
            .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(v => v.Id == id);
    }

    public async Task<PhysicalStockVerification> SavePhysicalStockVerificationAsync(PhysicalStockVerification verification)
    {
        if (verification.WarehouseId <= 0)
            throw new InvalidOperationException("Warehouse selection is required.");
        if (verification.Items == null || !verification.Items.Any())
            throw new InvalidOperationException("Please add at least one line item for physical verification.");

        if (verification.Id == 0 && !string.IsNullOrWhiteSpace(verification.VerificationNumber))
        {
            var exists = await _context.PhysicalStockVerifications.AnyAsync(v => v.VerificationNumber == verification.VerificationNumber && v.IsActive);
            if (exists)
                throw new InvalidOperationException($"Physical Stock Verification '{verification.VerificationNumber}' already exists.");
        }

        using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (verification.Id == 0)
            {
                _context.PhysicalStockVerifications.Add(verification);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.PhysicalStockVerifications
                    .Include(v => v.Items)
                    .FirstOrDefaultAsync(v => v.Id == verification.Id);

                if (existing != null)
                {
                    var oldTxs = await _context.StockTransactions
                        .Where(t => t.TransactionType == "Verification" && t.ReferenceNumber == existing.VerificationNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldTxs);

                    foreach (var item in existing.Items)
                    {
                        var prod = await _context.Products.FindAsync(item.ProductId);
                        if (prod != null)
                        {
                            prod.CurrentStock -= item.Variance;
                        }
                    }

                    _context.PhysicalStockVerificationItems.RemoveRange(existing.Items);
                    _context.Entry(existing).CurrentValues.SetValues(verification);
                    foreach (var item in verification.Items)
                    {
                        existing.Items.Add(item);
                    }
                    verification = existing;
                    await _context.SaveChangesAsync();
                }
            }

            foreach (var item in verification.Items)
            {
                var prod = await _context.Products.FindAsync(item.ProductId);
                if (prod != null)
                {
                    // Compute book stock for this specific warehouse
                    var warehouseBookStock = await GetWarehouseStockAsync(item.ProductId, verification.WarehouseId);

                    item.BookStock = warehouseBookStock;
                    item.Variance = item.PhysicalStock - item.BookStock;

                    // Adjust global company stock by the variance only (preserves other warehouses)
                    prod.CurrentStock += item.Variance;

                    if (item.Variance != 0)
                    {
                        _context.StockTransactions.Add(new StockTransaction
                        {
                            TransactionDate = verification.VerificationDate,
                            TransactionType = "Verification",
                            ReferenceNumber = verification.VerificationNumber,
                            ProductId = item.ProductId,
                            Quantity = item.Variance,
                            WarehouseId = verification.WarehouseId,
                            Rate = prod.PurchasePrice,
                            Remarks = $"Stock Verification Variance (Warehouse ID #{verification.WarehouseId}, Book: {item.BookStock}, Physical: {item.PhysicalStock})"
                        });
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

        return verification;
    }

    public async Task<(bool Success, string Message)> DeletePhysicalStockVerificationAsync(int id)
    {
        var verification = await _context.PhysicalStockVerifications
            .Include(v => v.Items)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (verification == null) return (false, "Physical Verification not found or already removed.");

        verification.IsActive = false;

        foreach (var item in verification.Items)
        {
            var prod = await _context.Products.FindAsync(item.ProductId);
            if (prod != null)
            {
                prod.CurrentStock -= item.Variance;
            }
        }

        var txs = await _context.StockTransactions
            .Where(t => t.TransactionType == "Verification" && t.ReferenceNumber == verification.VerificationNumber)
            .ToListAsync();
        _context.StockTransactions.RemoveRange(txs);

        await _context.SaveChangesAsync();
        return (true, $"Physical Stock Verification '{verification.VerificationNumber}' deleted and stock reverted successfully.");
    }

    public async Task<decimal> GetWarehouseStockAsync(int productId, int warehouseId)
    {
        var txSum = await _context.StockTransactions
            .Where(t => t.ProductId == productId && t.WarehouseId == warehouseId && t.IsActive)
            .SumAsync(t => (decimal?)t.Quantity) ?? 0m;

        var prod = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
        if (prod != null && prod.WarehouseId == warehouseId && prod.OpeningStock != 0)
        {
            var hasOpeningTx = await _context.StockTransactions
                .AnyAsync(t => t.ProductId == productId && t.TransactionType == "Opening" && t.IsActive);
            if (!hasOpeningTx)
            {
                txSum += prod.OpeningStock;
            }
        }

        return txSum;
    }
}
