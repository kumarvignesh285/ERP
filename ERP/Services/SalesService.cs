using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Helpers;
using ERP.Interfaces;
using ERP.Models;

namespace ERP.Services;

public class SalesService : ISalesService
{
    private readonly AppDbContext _context;
    private readonly ISettingsService? _settingsService;
    private readonly ICompanyContext? _companyContext;

    public SalesService(AppDbContext context, ISettingsService? settingsService = null, ICompanyContext? companyContext = null)
    {
        _context = context;
        _settingsService = settingsService;
        _companyContext = companyContext;
    }

    // Sales Quotation
    public async Task<List<SalesQuotation>> GetQuotationsAsync()
    {
        return await _context.SalesQuotations.Include(q => q.Customer).Where(q => q.IsActive).ToListAsync();
    }

    public async Task<SalesQuotation?> GetQuotationByIdAsync(int id)
    {
        return await _context.SalesQuotations
            .Include(q => q.Customer)
            .Include(q => q.Items)
            .FirstOrDefaultAsync(q => q.Id == id);
    }

    public async Task<SalesQuotation> SaveQuotationAsync(SalesQuotation quotation)
    {
        if (quotation.CustomerId <= 0)
            throw new InvalidOperationException("Customer selection is required.");
        if (quotation.Items == null || !quotation.Items.Any() || quotation.Items.Any(i => i.Quantity <= 0 || i.Rate <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid quantity and rate.");

        if (!string.IsNullOrWhiteSpace(quotation.QuotationNumber))
        {
            var qNum = quotation.QuotationNumber.Trim().ToLowerInvariant();
            var dupQuote = await _context.SalesQuotations.AnyAsync(q => q.QuotationNumber.ToLower() == qNum && q.Id != quotation.Id && q.IsActive);
            if (dupQuote)
                throw new InvalidOperationException($"Sales Quotation number '{quotation.QuotationNumber}' already exists.");
        }

        if (quotation.Id == 0)
        {
            _context.SalesQuotations.Add(quotation);
        }
        else
        {
            var existing = await _context.SalesQuotations.Include(q => q.Items).FirstOrDefaultAsync(q => q.Id == quotation.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("Sales Quotation not found or access denied for the current company context.");
            }

            _context.SalesQuotationItems.RemoveRange(existing.Items);
            quotation.CompanyId = existing.CompanyId;
            quotation.CreatedAt = existing.CreatedAt;
            quotation.CreatedBy = existing.CreatedBy;
            _context.Entry(existing).CurrentValues.SetValues(quotation);
            foreach (var item in quotation.Items)
            {
                existing.Items.Add(item);
            }
            quotation = existing;
        }
        await _context.SaveChangesAsync();
        return quotation;
    }

    public async Task<(bool Success, string Message)> DeleteQuotationAsync(int id)
    {
        var item = await _context.SalesQuotations.FindAsync(id);
        if (item == null) return (false, "Sales Quotation not found or already removed.");

        if (item.Status == "Converted" || item.Status == "Accepted")
            return (false, $"Quotation '{item.QuotationNumber}' cannot be deleted because it is already marked as {item.Status}.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, $"Sales Quotation '{item.QuotationNumber}' deleted successfully.");
    }

    // Sales Order
    public async Task<List<SalesOrder>> GetSalesOrdersAsync()
    {
        return await _context.SalesOrders.Include(o => o.Customer).Where(o => o.IsActive).ToListAsync();
    }

    public async Task<SalesOrder?> GetSalesOrderByIdAsync(int id)
    {
        return await _context.SalesOrders
            .Include(o => o.Customer)
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id);
    }

    public async Task<SalesOrder> SaveSalesOrderAsync(SalesOrder order)
    {
        if (order.CustomerId <= 0)
            throw new InvalidOperationException("Customer selection is required.");
        if (order.Items == null || !order.Items.Any() || order.Items.Any(i => i.Quantity <= 0 || i.Rate <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid quantity and rate.");

        if (!string.IsNullOrWhiteSpace(order.OrderNumber))
        {
            var oNum = order.OrderNumber.Trim().ToLowerInvariant();
            var dupOrder = await _context.SalesOrders.AnyAsync(o => o.OrderNumber.ToLower() == oNum && o.Id != order.Id && o.IsActive);
            if (dupOrder)
                throw new InvalidOperationException($"Sales Order number '{order.OrderNumber}' already exists.");
        }

        if (order.Id == 0)
        {
            _context.SalesOrders.Add(order);
        }
        else
        {
            var existing = await _context.SalesOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == order.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("Sales Order not found or access denied for the current company context.");
            }

            _context.SalesOrderItems.RemoveRange(existing.Items);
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

    public async Task<(bool Success, string Message)> DeleteSalesOrderAsync(int id)
    {
        var item = await _context.SalesOrders.FindAsync(id);
        if (item == null) return (false, "Sales Order not found or already removed.");

        if (item.Status == "Converted" || item.Status == "Completed")
            return (false, $"Sales Order '{item.OrderNumber}' cannot be deleted because it has already been {item.Status}.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, $"Sales Order '{item.OrderNumber}' deleted successfully.");
    }

    public async Task UpdateSalesOrderStatusAsync(int id, string status)
    {
        var order = await _context.SalesOrders.FindAsync(id);
        if (order != null)
        {
            order.Status = status;
            await _context.SaveChangesAsync();
        }
    }

    // Delivery Challan
    public async Task<List<DeliveryChallan>> GetDeliveryChallansAsync()
    {
        return await _context.DeliveryChallans.Include(c => c.Customer).Where(c => c.IsActive).ToListAsync();
    }

    public async Task<DeliveryChallan?> GetDeliveryChallanByIdAsync(int id)
    {
        return await _context.DeliveryChallans
            .Include(c => c.Customer)
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task<DeliveryChallan> SaveDeliveryChallanAsync(DeliveryChallan challan)
    {
        if (challan.CustomerId <= 0)
            throw new InvalidOperationException("Customer selection is required.");
        if (challan.Items == null || !challan.Items.Any() || challan.Items.Any(i => i.Quantity <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid quantity.");

        if (challan.Id == 0 && !string.IsNullOrWhiteSpace(challan.ChallanNumber))
        {
            var exists = await _context.DeliveryChallans.AnyAsync(c => c.ChallanNumber == challan.ChallanNumber && c.IsActive);
            if (exists)
                throw new InvalidOperationException($"Delivery Challan '{challan.ChallanNumber}' already exists.");
        }

        using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (challan.Id == 0)
            {
                _context.DeliveryChallans.Add(challan);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.DeliveryChallans.Include(c => c.Items).FirstOrDefaultAsync(c => c.Id == challan.Id);
                if (existing != null)
                {
                    var oldTransactions = await _context.StockTransactions
                        .Where(t => t.TransactionType == "Challan" && t.ReferenceNumber == existing.ChallanNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldTransactions);

                    foreach (var oldItem in existing.Items)
                    {
                        var product = await _context.Products.FindAsync(oldItem.ProductId);
                        if (product != null)
                        {
                            product.CurrentStock += oldItem.Quantity;
                        }
                    }

                    _context.DeliveryChallanItems.RemoveRange(existing.Items);
                    _context.Entry(existing).CurrentValues.SetValues(challan);
                    foreach (var item in challan.Items)
                    {
                        existing.Items.Add(item);
                    }
                    challan = existing;
                    await _context.SaveChangesAsync();
                }
            }

            foreach (var item in challan.Items)
            {
                var product = await _context.Products.FindAsync(item.ProductId);
                if (product != null)
                {
                    product.CurrentStock -= item.Quantity;
                    _context.StockTransactions.Add(new StockTransaction
                    {
                        TransactionDate = challan.ChallanDate,
                        TransactionType = "Challan",
                        ReferenceNumber = challan.ChallanNumber,
                        ProductId = item.ProductId,
                        Quantity = -item.Quantity,
                        Rate = item.Rate,
                        WarehouseId = product.WarehouseId,
                        Remarks = $"Delivery Challan {challan.ChallanNumber}"
                    });
                }
            }

            // Update linked SalesOrder delivered quantities if applicable
            if (challan.SalesOrderId.HasValue && challan.SalesOrderId.Value > 0)
            {
                var order = await _context.SalesOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == challan.SalesOrderId.Value);
                if (order != null)
                {
                    foreach (var cItem in challan.Items)
                    {
                        var oItem = order.Items.FirstOrDefault(oi => oi.ProductId == cItem.ProductId);
                        if (oItem != null)
                        {
                            oItem.DeliveredQuantity += cItem.Quantity;
                        }
                    }

                    var allDelivered = order.Items.All(oi => oi.DeliveredQuantity >= oi.Quantity);
                    var anyDelivered = order.Items.Any(oi => oi.DeliveredQuantity > 0);
                    var isInvoiced = await _context.SalesInvoices.AnyAsync(i => i.SalesOrderId == order.Id && i.IsActive);

                    if (allDelivered)
                    {
                        order.Status = isInvoiced ? "Completed" : "Delivered";
                    }
                    else if (anyDelivered)
                    {
                        order.Status = "Partially Delivered";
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

        return challan;
    }

    public async Task<(bool Success, string Message)> DeleteDeliveryChallanAsync(int id)
    {
        var item = await _context.DeliveryChallans.Include(c => c.Items).FirstOrDefaultAsync(c => c.Id == id);
        if (item == null) return (false, "Delivery Challan not found or already removed.");

        item.IsActive = false;

        foreach (var line in item.Items)
        {
            var product = await _context.Products.FindAsync(line.ProductId);
            if (product != null)
            {
                product.CurrentStock += line.Quantity;
            }
        }

        var stockTxns = await _context.StockTransactions
            .Where(t => t.TransactionType == "Challan" && t.ReferenceNumber == item.ChallanNumber)
            .ToListAsync();
        _context.StockTransactions.RemoveRange(stockTxns);

        if (item.SalesOrderId.HasValue && item.SalesOrderId.Value > 0)
        {
            var order = await _context.SalesOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == item.SalesOrderId.Value);
            if (order != null)
            {
                foreach (var line in item.Items)
                {
                    var oItem = order.Items.FirstOrDefault(oi => oi.ProductId == line.ProductId);
                    if (oItem != null)
                    {
                        oItem.DeliveredQuantity = Math.Max(0m, oItem.DeliveredQuantity - line.Quantity);
                    }
                }

                var anyDelivered = order.Items.Any(oi => oi.DeliveredQuantity > 0);
                var isInvoiced = await _context.SalesInvoices.AnyAsync(i => i.SalesOrderId == order.Id && i.IsActive);

                if (anyDelivered)
                {
                    order.Status = "Partially Delivered";
                }
                else
                {
                    order.Status = isInvoiced ? "Invoiced" : "Pending";
                }
            }
        }

        await _context.SaveChangesAsync();
        return (true, $"Delivery Challan '{item.ChallanNumber}' deleted successfully.");
    }

    // Sales Invoice
    public async Task<List<SalesInvoice>> GetInvoicesAsync()
    {
        return await _context.SalesInvoices.Include(i => i.Customer).Where(i => i.IsActive).ToListAsync();
    }

    public async Task<SalesInvoice?> GetInvoiceByIdAsync(int id)
    {
        return await _context.SalesInvoices
            .Include(i => i.Customer)
            .Include(i => i.Items).ThenInclude(item => item.Product)
            .FirstOrDefaultAsync(i => i.Id == id);
    }

    public async Task<SalesInvoice> SaveInvoiceAsync(SalesInvoice invoice)
    {
        if (invoice.CustomerId <= 0)
            throw new InvalidOperationException("Customer selection is required.");
        if (invoice.Items == null || !invoice.Items.Any() || invoice.Items.Any(i => i.Quantity <= 0 || i.Rate <= 0))
            throw new InvalidOperationException("Please add at least one valid invoice item with quantity > 0 and rate > 0.");

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var customer = await _context.Customers.FindAsync(invoice.CustomerId)
                ?? throw new InvalidOperationException("Selected customer was not found.");

            var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == invoice.CompanyId || c.IsActive);
            var resolvedCompanyId = invoice.CompanyId > 0 ? invoice.CompanyId : (company?.Id ?? _companyContext?.CurrentCompanyId ?? 0);

            if (!string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
            {
                var invNumLower = invoice.InvoiceNumber.Trim().ToLowerInvariant();
                var duplicateInvoice = await _context.SalesInvoices
                    .AnyAsync(i => i.InvoiceNumber.ToLower() == invNumLower && i.Id != invoice.Id && i.IsActive);
                if (duplicateInvoice)
                {
                    throw new InvalidOperationException($"Invoice number '{invoice.InvoiceNumber}' already exists. Duplicate document numbers are not permitted.");
                }
            }

            Dictionary<string, string>? settings = null;
            if (_settingsService != null && resolvedCompanyId > 0)
            {
                settings = await _settingsService.GetEffectiveSettingsDictionaryAsync(resolvedCompanyId);
            }

            bool GetBool(string key, bool fallback) =>
                settings != null && settings.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : fallback;
            decimal GetDecimal(string key, decimal fallback) =>
                settings != null && settings.TryGetValue(key, out var v) && decimal.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : fallback;
            string GetString(string key, string fallback) =>
                settings != null && settings.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

            if (settings != null)
            {
                if (!GetBool("GstEnabled", true) && invoice.WithGST)
                {
                    throw new InvalidOperationException("GST billing is currently disabled in Master Settings (GST & Tax).");
                }

                if (GetBool("RequireCustomerPhone", false) && string.IsNullOrWhiteSpace(customer.MobileNumber) && string.IsNullOrWhiteSpace(customer.AlternatePhone))
                {
                    throw new InvalidOperationException($"Customer '{customer.CustomerName}' does not have a phone number on file (Mandatory per Master Settings).");
                }

                if (invoice.WithGST && GetBool("ValidateCustomerGstin", true) && !string.IsNullOrWhiteSpace(customer.GSTNumber))
                {
                    var gstin = customer.GSTNumber.Trim().ToUpperInvariant();
                    if (!Regex.IsMatch(gstin, @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z]{1}[1-9A-Z]{1}Z[0-9A-Z]{1}$"))
                    {
                        throw new InvalidOperationException($"Customer GSTIN '{customer.GSTNumber}' is invalid per GST & Tax validation settings.");
                    }
                }

                if (!GetBool("AllowBillDiscounts", true) && invoice.DiscountAmount > 0)
                {
                    throw new InvalidOperationException("Overall bill-level discounts are disabled in Pricing & Discount Master Settings.");
                }
            }

            var isIntraState = GstHelper.IsIntraState(company?.State, company?.GSTNumber, customer.State, customer.GSTNumber);
            var isCoveredByChallanForValidation = await IsInvoiceCoveredByDeliveryChallanAsync(invoice);

            Dictionary<int, decimal> existingQtyByProduct = new();
            if (invoice.Id > 0 && !isCoveredByChallanForValidation)
            {
                var prevItems = await _context.SalesInvoiceItems
                    .Where(x => x.SalesInvoiceId == invoice.Id)
                    .Select(x => new { x.ProductId, x.Quantity })
                    .ToListAsync();
                foreach (var pi in prevItems)
                {
                    existingQtyByProduct[pi.ProductId] = existingQtyByProduct.GetValueOrDefault(pi.ProductId) + pi.Quantity;
                }
            }

            foreach (var item in invoice.Items)
            {
                var product = await _context.Products.FindAsync(item.ProductId)
                    ?? throw new InvalidOperationException("One or more selected products were not found.");

                if (settings != null)
                {
                    if (!isCoveredByChallanForValidation && !GetBool("AllowNegativeStock", false))
                    {
                        var available = product.CurrentStock + existingQtyByProduct.GetValueOrDefault(product.Id);
                        if (available < item.Quantity)
                        {
                            throw new InvalidOperationException($"Insufficient stock for '{product.ProductName}'. Available: {available:0.##}, Requested: {item.Quantity:0.##} (Negative stock billing is disabled in Inventory Settings).");
                        }
                    }

                    if (GetBool("EnforceMrpCap", true) && product.MRP > 0 && item.Rate > product.MRP)
                    {
                        throw new InvalidOperationException($"Selling rate (₹{item.Rate:N2}) for '{product.ProductName}' exceeds MRP (₹{product.MRP:N2}) per Pricing Settings.");
                    }

                    if (!GetBool("AllowItemDiscounts", true) && (item.Discount > 0 || item.DiscountAmount > 0))
                    {
                        throw new InvalidOperationException($"Item-level discount on '{product.ProductName}' is disabled in Pricing & Discount Settings.");
                    }

                    var effectiveDiscPct = item.Discount > 0
                        ? item.Discount
                        : (item.Quantity * item.Rate > 0 ? Math.Round((item.DiscountAmount / (item.Quantity * item.Rate)) * 100m, 2) : 0m);
                    var maxDiscNoApproval = GetDecimal("MaxDiscountWithoutApproval", 15m);
                    if (GetBool("RequireDiscountApproval", true) && effectiveDiscPct > maxDiscNoApproval)
                    {
                        throw new InvalidOperationException($"Discount ({effectiveDiscPct:N2}%) on '{product.ProductName}' exceeds the maximum allowed threshold ({maxDiscNoApproval:N2}%) without manager approval.");
                    }

                    if (!GetBool("AllowSellBelowCost", false) && product.PurchasePrice > 0)
                    {
                        var netUnitRate = (item.Quantity * item.Rate - item.DiscountAmount) / item.Quantity;
                        if (netUnitRate < product.PurchasePrice)
                        {
                            throw new InvalidOperationException($"Net selling rate (₹{netUnitRate:N2}) for '{product.ProductName}' is below purchase cost (₹{product.PurchasePrice:N2}).");
                        }
                    }
                }

                item.ProductName = string.IsNullOrWhiteSpace(item.ProductName) ? product.ProductName : item.ProductName;
                item.Product = null;
                item.SalesInvoice = null;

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
                    var defaultGstRate = settings != null ? GetDecimal("DefaultGstRate", 0m) : 0m;
                    item.TaxPercentage = item.TaxPercentage == 0
                        ? (product.GSTPercentage > 0 ? product.GSTPercentage : defaultGstRate)
                        : item.TaxPercentage;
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

            if (settings != null)
            {
                var creditMode = GetString("CreditLimitEnforcement", "Warning Only");
                if (string.Equals(creditMode, "Strict Block", StringComparison.OrdinalIgnoreCase) && customer.CreditLimit > 0 && invoice.BalanceAmount > 0)
                {
                    var existingOutstanding = await _context.SalesInvoices
                        .Where(i => i.CustomerId == customer.Id && i.IsActive && i.Id != invoice.Id && i.Status != "Cancelled")
                        .SumAsync(i => (decimal?)i.BalanceAmount) ?? 0m;

                    if (existingOutstanding + invoice.BalanceAmount > customer.CreditLimit)
                    {
                        throw new InvalidOperationException($"Customer '{customer.CustomerName}' credit limit (₹{customer.CreditLimit:N2}) exceeded. Current balance: ₹{existingOutstanding:N2}, New bill balance: ₹{invoice.BalanceAmount:N2}.");
                    }
                }

                var panThreshold = GetDecimal("MandatoryPanThreshold", 50000m);
                if (panThreshold > 0 && invoice.GrandTotal > panThreshold && invoice.PaidAmount >= invoice.GrandTotal && string.IsNullOrWhiteSpace(customer.PANNumber))
                {
                    throw new InvalidOperationException($"Customer PAN number is mandatory for cash/paid transactions exceeding ₹{panThreshold:N2} (Customer & Supplier Settings).");
                }
            }

            invoice.Customer = null;

            if (invoice.Id == 0)
            {
                _context.SalesInvoices.Add(invoice);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.SalesInvoices.Include(i => i.Items).FirstOrDefaultAsync(i => i.Id == invoice.Id);
                if (existing == null)
                {
                    throw new UnauthorizedAccessException("Sales Invoice not found or access denied for the current company context.");
                }

                var oldWasCoveredByChallan = await IsInvoiceCoveredByDeliveryChallanAsync(existing);
                if (!oldWasCoveredByChallan)
                {
                    var oldTransactions = await _context.StockTransactions
                        .Where(t => t.TransactionType == "Sales" && t.ReferenceNumber == existing.InvoiceNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldTransactions);

                    foreach (var item in existing.Items)
                    {
                        var product = await _context.Products.FindAsync(item.ProductId);
                        if (product != null)
                        {
                            product.CurrentStock += item.Quantity;
                        }
                    }
                }

                _context.SalesInvoiceItems.RemoveRange(existing.Items);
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

            // Only deduct stock if NOT covered by a Delivery Challan (Challan already dispatched physical inventory)
            var isCoveredByChallan = await IsInvoiceCoveredByDeliveryChallanAsync(invoice);
            if (!isCoveredByChallan)
            {
                foreach (var item in invoice.Items)
                {
                    var product = await _context.Products.FindAsync(item.ProductId);
                    if (product != null)
                    {
                        product.CurrentStock -= item.Quantity;
                        _context.StockTransactions.Add(new StockTransaction
                        {
                            TransactionDate = invoice.InvoiceDate,
                            TransactionType = "Sales",
                            ReferenceNumber = invoice.InvoiceNumber,
                            ProductId = item.ProductId,
                            Quantity = -item.Quantity,
                            Rate = item.Rate,
                            WarehouseId = product.WarehouseId,
                            Remarks = $"Sales Invoice {invoice.InvoiceNumber}"
                        });
                    }
                }
            }

            var customerLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName.Contains(customer.CustomerName) || (!string.IsNullOrEmpty(customer.CustomerCode) && l.LedgerCode == customer.CustomerCode));
            if (customerLedger == null)
            {
                customerLedger = new Ledger
                {
                    LedgerCode = !string.IsNullOrWhiteSpace(customer.CustomerCode) ? customer.CustomerCode : $"CUST-{customer.Id}",
                    LedgerName = customer.CustomerName,
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Sundry Debtors"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Dr"
                };
                _context.Ledgers.Add(customerLedger);
                await _context.SaveChangesAsync();
            }

            var salesLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName == "Sales Account");
            if (salesLedger == null)
            {
                salesLedger = new Ledger
                {
                    LedgerCode = "SALES-001",
                    LedgerName = "Sales Account",
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Sales Accounts"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Cr"
                };
                _context.Ledgers.Add(salesLedger);
                await _context.SaveChangesAsync();
            }

            var existingVoucher = await _context.Vouchers.Include(v => v.Items).FirstOrDefaultAsync(v => v.ReferenceNumber == invoice.InvoiceNumber);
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
                Narration = $"Sales invoice {invoice.InvoiceNumber} generated for customer {customer.CustomerName}",
                TotalAmount = invoice.GrandTotal
            };

            voucher.Items.Add(new VoucherItem
            {
                Id = 0,
                LedgerId = customerLedger.Id,
                DebitAmount = invoice.GrandTotal,
                CreditAmount = 0,
                Particulars = $"To Customer Sales Outstanding",
                SortOrder = 1
            });

            var totalCGST = invoice.Items.Sum(i => i.CGSTAmount);
            var totalSGST = invoice.Items.Sum(i => i.SGSTAmount);
            var totalIGST = invoice.Items.Sum(i => i.IGSTAmount);

            if (invoice.WithGST && (totalCGST > 0 || totalSGST > 0 || totalIGST > 0))
            {
                voucher.Items.Add(new VoucherItem
                {
                    Id = 0,
                    LedgerId = salesLedger.Id,
                    DebitAmount = 0,
                    CreditAmount = invoice.SubTotal,
                    Particulars = $"By Credit to Sales",
                    SortOrder = 2
                });

                var sort = 3;
                if (totalCGST > 0)
                {
                    var cgstLedger = await GetOrCreateLedgerAsync("GST-OUT-CGST", "Output CGST", "Duties & Taxes", "Liability", "Cr");
                    voucher.Items.Add(new VoucherItem
                    {
                        Id = 0,
                        LedgerId = cgstLedger.Id,
                        DebitAmount = 0,
                        CreditAmount = totalCGST,
                        Particulars = "By Output CGST",
                        SortOrder = sort++
                    });
                }

                if (totalSGST > 0)
                {
                    var sgstLedger = await GetOrCreateLedgerAsync("GST-OUT-SGST", "Output SGST", "Duties & Taxes", "Liability", "Cr");
                    voucher.Items.Add(new VoucherItem
                    {
                        Id = 0,
                        LedgerId = sgstLedger.Id,
                        DebitAmount = 0,
                        CreditAmount = totalSGST,
                        Particulars = "By Output SGST",
                        SortOrder = sort++
                    });
                }

                if (totalIGST > 0)
                {
                    var igstLedger = await GetOrCreateLedgerAsync("GST-OUT-IGST", "Output IGST", "Duties & Taxes", "Liability", "Cr");
                    voucher.Items.Add(new VoucherItem
                    {
                        Id = 0,
                        LedgerId = igstLedger.Id,
                        DebitAmount = 0,
                        CreditAmount = totalIGST,
                        Particulars = "By Output IGST",
                        SortOrder = sort++
                    });
                }
            }
            else
            {
                voucher.Items.Add(new VoucherItem
                {
                    Id = 0,
                    LedgerId = salesLedger.Id,
                    DebitAmount = 0,
                    CreditAmount = invoice.GrandTotal,
                    Particulars = $"By Credit to Sales",
                    SortOrder = 2
                });
            }

            _context.Vouchers.Add(voucher);

            // Update linked SalesOrder status if applicable
            if (invoice.SalesOrderId.HasValue && invoice.SalesOrderId.Value > 0)
            {
                var order = await _context.SalesOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == invoice.SalesOrderId.Value);
                if (order != null)
                {
                    var allDelivered = order.Items.All(oi => oi.DeliveredQuantity >= oi.Quantity);
                    order.Status = allDelivered ? "Completed" : "Invoiced";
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
            var item = await _context.SalesInvoices.Include(i => i.Items).FirstOrDefaultAsync(i => i.Id == id);
            if (item == null) return (false, "Sales Invoice not found or already removed.");

            if (item.Status == "Paid")
                return (false, $"Sales Invoice '{item.InvoiceNumber}' cannot be deleted because it is already Paid.");

            item.IsActive = false;

            var isCoveredByChallan = await IsInvoiceCoveredByDeliveryChallanAsync(item);
            if (!isCoveredByChallan)
            {
                foreach (var line in item.Items)
                {
                    var product = await _context.Products.FindAsync(line.ProductId);
                    if (product != null)
                    {
                        product.CurrentStock += line.Quantity;
                    }
                }

                var stockTxns = await _context.StockTransactions
                    .Where(t => t.TransactionType == "Sales" && t.ReferenceNumber == item.InvoiceNumber)
                    .ToListAsync();
                _context.StockTransactions.RemoveRange(stockTxns);
            }

            var voucher = await _context.Vouchers.Include(v => v.Items).FirstOrDefaultAsync(v => v.ReferenceNumber == item.InvoiceNumber);
            if (voucher != null)
            {
                _context.Vouchers.Remove(voucher);
            }

            if (item.SalesOrderId.HasValue && item.SalesOrderId.Value > 0)
            {
                var order = await _context.SalesOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == item.SalesOrderId.Value);
                if (order != null)
                {
                    var allDelivered = order.Items.All(oi => oi.DeliveredQuantity >= oi.Quantity);
                    var anyDelivered = order.Items.Any(oi => oi.DeliveredQuantity > 0);
                    if (allDelivered) order.Status = "Delivered";
                    else if (anyDelivered) order.Status = "Partially Delivered";
                    else order.Status = "Pending";
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return (true, $"Sales Invoice '{item.InvoiceNumber}' deleted and stock reverted successfully.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return (false, $"Failed to delete invoice: {ex.Message}");
        }
    }

    // Sales Return
    public async Task<List<SalesReturn>> GetReturnsAsync()
    {
        return await _context.SalesReturns.Include(r => r.Customer).Where(r => r.IsActive).ToListAsync();
    }

    public async Task<SalesReturn?> GetReturnByIdAsync(int id)
    {
        return await _context.SalesReturns
            .Include(r => r.Customer)
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    public async Task<List<SalesInvoice>> GetInvoicesByCustomerIdAsync(int customerId)
    {
        return await _context.SalesInvoices
            .Where(i => i.CustomerId == customerId && i.IsActive && i.Status != "Cancelled")
            .OrderByDescending(i => i.InvoiceDate)
            .ToListAsync();
    }

    public async Task<List<ERP.ViewModels.ReturnItemDto>> GetReturnableInvoiceItemsAsync(int invoiceId, int? excludeReturnId = null)
    {
        var invoice = await _context.SalesInvoices
            .Include(i => i.Items)
            .ThenInclude(it => it.Product)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.IsActive);

        if (invoice == null) return new List<ERP.ViewModels.ReturnItemDto>();

        var previousReturnItems = await _context.SalesReturnItems
            .Include(ri => ri.SalesReturn)
            .Where(ri => ri.SalesReturn != null && ri.SalesReturn.SalesInvoiceId == invoiceId &&
                         ri.SalesReturn.IsActive && (!excludeReturnId.HasValue || ri.SalesReturnId != excludeReturnId.Value))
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

    public async Task<SalesReturn> SaveReturnAsync(SalesReturn salesReturn)
    {
        if (salesReturn.CustomerId <= 0)
            throw new InvalidOperationException("Customer selection is required.");
        if (salesReturn.Items == null || !salesReturn.Items.Any() || salesReturn.Items.Any(i => i.Quantity <= 0))
            throw new InvalidOperationException("Please add at least one line item with valid return quantity > 0.");

        if (salesReturn.Id == 0 && !string.IsNullOrWhiteSpace(salesReturn.ReturnNumber))
        {
            var exists = await _context.SalesReturns.AnyAsync(r => r.ReturnNumber == salesReturn.ReturnNumber && r.IsActive);
            if (exists)
                throw new InvalidOperationException($"Sales Return '{salesReturn.ReturnNumber}' already exists.");
        }

        var customer = await _context.Customers.FindAsync(salesReturn.CustomerId);
        if (customer == null)
            throw new InvalidOperationException("Customer not found.");

        SalesInvoice? invoice = null;
        if (salesReturn.SalesInvoiceId.HasValue && salesReturn.SalesInvoiceId.Value > 0)
        {
            invoice = await _context.SalesInvoices
                .Include(i => i.Items)
                .FirstOrDefaultAsync(i => i.Id == salesReturn.SalesInvoiceId.Value && i.IsActive);

            if (invoice == null)
                throw new InvalidOperationException("Selected Sales Invoice was not found or is inactive.");

            if (invoice.CustomerId != salesReturn.CustomerId)
                throw new InvalidOperationException("Selected sales invoice does not belong to the selected customer.");

            // Validate return quantities against remaining returnable quantities on the original invoice
            var previousReturnItems = await _context.SalesReturnItems
                .Include(ri => ri.SalesReturn)
                .Where(ri => ri.SalesReturn != null && ri.SalesReturn.SalesInvoiceId == invoice.Id &&
                             ri.SalesReturn.IsActive && (salesReturn.Id == 0 || ri.SalesReturnId != salesReturn.Id))
                .GroupBy(ri => ri.ProductId)
                .Select(g => new { ProductId = g.Key, TotalReturned = g.Sum(x => x.Quantity) })
                .ToDictionaryAsync(x => x.ProductId, x => x.TotalReturned);

            foreach (var item in salesReturn.Items)
            {
                var origLine = invoice.Items.FirstOrDefault(i => i.ProductId == item.ProductId);
                if (origLine == null)
                    throw new InvalidOperationException($"Product ID #{item.ProductId} ('{item.ProductName}') does not belong to Sales Invoice '{invoice.InvoiceNumber}'.");

                previousReturnItems.TryGetValue(item.ProductId, out var prevReturned);
                var maxAvailable = origLine.Quantity - prevReturned;
                if (item.Quantity > maxAvailable)
                {
                    throw new InvalidOperationException($"Return quantity {item.Quantity} for product '{origLine.ProductName}' exceeds maximum returnable quantity ({maxAvailable}) for invoice '{invoice.InvoiceNumber}'.");
                }

                if (item.Rate <= 0) item.Rate = origLine.Rate;
                if (item.TaxPercentage == 0 && salesReturn.WithGST) item.TaxPercentage = origLine.TaxPercentage;
            }
        }

        // Recalculate item taxes and amounts
        foreach (var item in salesReturn.Items)
        {
            var lineSubTotal = item.Quantity * item.Rate;
            item.TaxAmount = salesReturn.WithGST ? Math.Round(lineSubTotal * (item.TaxPercentage / 100m), 2) : 0m;
            item.Amount = lineSubTotal + item.TaxAmount;
        }

        salesReturn.SubTotal = salesReturn.Items.Sum(i => i.Quantity * i.Rate);
        salesReturn.TaxAmount = salesReturn.WithGST ? salesReturn.Items.Sum(i => i.TaxAmount) : 0m;
        salesReturn.GrandTotal = salesReturn.SubTotal + salesReturn.TaxAmount;

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (salesReturn.Id == 0)
            {
                _context.SalesReturns.Add(salesReturn);
                await _context.SaveChangesAsync();
            }
            else
            {
                var existing = await _context.SalesReturns
                    .Include(r => r.Items)
                    .FirstOrDefaultAsync(r => r.Id == salesReturn.Id);

                if (existing != null)
                {
                    // Revert old stock restoration
                    foreach (var oldItem in existing.Items)
                    {
                        var prod = await _context.Products.FindAsync(oldItem.ProductId);
                        if (prod != null)
                        {
                            prod.CurrentStock -= oldItem.Quantity;
                        }
                    }

                    // Remove old stock transactions
                    var oldStockTxns = await _context.StockTransactions
                        .Where(t => t.TransactionType == "Sales Return" && t.ReferenceNumber == existing.ReturnNumber)
                        .ToListAsync();
                    _context.StockTransactions.RemoveRange(oldStockTxns);

                    // Remove old vouchers
                    var oldVouchers = await _context.Vouchers
                        .Include(v => v.Items)
                        .Where(v => v.ReferenceNumber == existing.ReturnNumber && (v.VoucherType == "CreditNote" || v.VoucherType == "Journal"))
                        .ToListAsync();
                    _context.Vouchers.RemoveRange(oldVouchers);

                    // Revert invoice balance deduction if linked
                    if (existing.SalesInvoiceId.HasValue)
                    {
                        var oldInv = await _context.SalesInvoices.FindAsync(existing.SalesInvoiceId.Value);
                        if (oldInv != null)
                        {
                            oldInv.BalanceAmount += existing.GrandTotal;
                        }
                    }

                    _context.SalesReturnItems.RemoveRange(existing.Items);
                    salesReturn.CompanyId = existing.CompanyId;
                    _context.Entry(existing).CurrentValues.SetValues(salesReturn);
                    foreach (var item in salesReturn.Items)
                    {
                        existing.Items.Add(item);
                    }
                    salesReturn = existing;
                    await _context.SaveChangesAsync();
                }
            }

            // Restore saleable stock to the warehouse and record stock transactions
            foreach (var item in salesReturn.Items)
            {
                var prod = await _context.Products.FindAsync(item.ProductId);
                if (prod != null)
                {
                    prod.CurrentStock += item.Quantity;

                    _context.StockTransactions.Add(new StockTransaction
                    {
                        TransactionDate = salesReturn.ReturnDate,
                        TransactionType = "Sales Return",
                        ReferenceNumber = salesReturn.ReturnNumber,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        Rate = item.Rate,
                        WarehouseId = prod.WarehouseId,
                        Remarks = $"Sales Return {salesReturn.ReturnNumber} (Invoice: {invoice?.InvoiceNumber ?? "N/A"})"
                    });
                }
            }

            // Accounting Entries: Credit Note
            var customerLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName.Contains(customer.CustomerName) || (!string.IsNullOrEmpty(customer.CustomerCode) && l.LedgerCode == customer.CustomerCode));
            if (customerLedger == null)
            {
                customerLedger = new Ledger
                {
                    LedgerCode = !string.IsNullOrWhiteSpace(customer.CustomerCode) ? customer.CustomerCode : $"CUST-{customer.Id}",
                    LedgerName = customer.CustomerName,
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Sundry Debtors"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Dr"
                };
                _context.Ledgers.Add(customerLedger);
                await _context.SaveChangesAsync();
            }

            var salesReturnLedger = await _context.Ledgers.FirstOrDefaultAsync(l => l.LedgerName == "Sales Return Account" || l.LedgerName == "Sales Returns");
            if (salesReturnLedger == null)
            {
                salesReturnLedger = new Ledger
                {
                    LedgerCode = "SALES-RET-01",
                    LedgerName = "Sales Return Account",
                    AccountGroupId = (await _context.AccountGroups.FirstOrDefaultAsync(g => g.GroupName == "Sales Accounts"))?.Id ?? 1,
                    OpeningBalance = 0,
                    BalanceType = "Dr"
                };
                _context.Ledgers.Add(salesReturnLedger);
                await _context.SaveChangesAsync();
            }

            var voucher = new Voucher
            {
                VoucherNumber = "CN-" + salesReturn.ReturnNumber,
                VoucherDate = salesReturn.ReturnDate,
                VoucherType = "CreditNote",
                ReferenceNumber = salesReturn.ReturnNumber,
                Narration = $"Credit Note for Sales Return {salesReturn.ReturnNumber} against invoice {invoice?.InvoiceNumber ?? "N/A"} for customer {customer.CustomerName}",
                TotalAmount = salesReturn.GrandTotal
            };

            // Debit Sales Return Account
            voucher.Items.Add(new VoucherItem
            {
                LedgerId = salesReturnLedger.Id,
                DebitAmount = salesReturn.GrandTotal,
                CreditAmount = 0,
                Particulars = $"To Sales Return: {salesReturn.ReturnNumber}",
                SortOrder = 1
            });

            // Credit Customer Account (reduces receivable)
            voucher.Items.Add(new VoucherItem
            {
                LedgerId = customerLedger.Id,
                DebitAmount = 0,
                CreditAmount = salesReturn.GrandTotal,
                Particulars = $"By Customer Credit Note: {salesReturn.ReturnNumber}",
                SortOrder = 2
            });

            _context.Vouchers.Add(voucher);

            // Update original sales invoice balance amount
            if (invoice != null)
            {
                invoice.BalanceAmount = Math.Max(0m, invoice.BalanceAmount - salesReturn.GrandTotal);
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();
            throw;
        }

        return salesReturn;
    }

    public async Task<(bool Success, string Message)> DeleteReturnAsync(int id)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var item = await _context.SalesReturns.Include(r => r.Items).FirstOrDefaultAsync(r => r.Id == id);
            if (item == null) return (false, "Sales Return not found or already removed.");

            item.IsActive = false;

            // 1. Revert restored stock
            foreach (var line in item.Items)
            {
                var prod = await _context.Products.FindAsync(line.ProductId);
                if (prod != null)
                {
                    prod.CurrentStock -= line.Quantity;
                }
            }

            // 2. Remove stock transactions
            var stockTxns = await _context.StockTransactions
                .Where(t => t.TransactionType == "Sales Return" && t.ReferenceNumber == item.ReturnNumber)
                .ToListAsync();
            _context.StockTransactions.RemoveRange(stockTxns);

            // 3. Remove Credit Note vouchers
            var vouchers = await _context.Vouchers
                .Include(v => v.Items)
                .Where(v => v.ReferenceNumber == item.ReturnNumber && (v.VoucherType == "CreditNote" || v.VoucherType == "Journal"))
                .ToListAsync();
            _context.Vouchers.RemoveRange(vouchers);

            // 4. Revert invoice balance deduction
            if (item.SalesInvoiceId.HasValue)
            {
                var invoice = await _context.SalesInvoices.FindAsync(item.SalesInvoiceId.Value);
                if (invoice != null)
                {
                    invoice.BalanceAmount += item.GrandTotal;
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return (true, $"Sales Return '{item.ReturnNumber}' deleted, stock deducted and credit note reversed successfully.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return (false, $"Failed to delete sales return: {ex.Message}");
        }
    }

    private async Task<bool> IsInvoiceCoveredByDeliveryChallanAsync(SalesInvoice invoice)
    {
        if (!string.IsNullOrWhiteSpace(invoice.ReferenceNumber))
        {
            var matchChallanNo = await _context.DeliveryChallans
                .AnyAsync(c => c.IsActive && c.ChallanNumber.ToLower() == invoice.ReferenceNumber.Trim().ToLower());
            if (matchChallanNo) return true;
        }

        if (invoice.SalesOrderId.HasValue && invoice.SalesOrderId.Value > 0)
        {
            var matchOrderId = await _context.DeliveryChallans
                .AnyAsync(c => c.IsActive && c.SalesOrderId == invoice.SalesOrderId.Value);
            if (matchOrderId) return true;
        }

        return false;
    }

    public async Task<SalesOrder> ConvertQuotationToOrderAsync(int quotationId)
    {
        var quotation = await _context.SalesQuotations
            .Include(q => q.Items)
            .FirstOrDefaultAsync(q => q.Id == quotationId && q.IsActive);

        if (quotation == null)
            throw new InvalidOperationException("Sales Quotation not found.");
        if (quotation.Status == "Converted")
            throw new InvalidOperationException($"Sales Quotation '{quotation.QuotationNumber}' has already been converted to an order.");
        if (quotation.Status == "Cancelled")
            throw new InvalidOperationException($"Sales Quotation '{quotation.QuotationNumber}' is cancelled and cannot be converted.");

        var existingOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(o => o.QuotationId == quotation.Id && o.IsActive);
        if (existingOrder != null)
            throw new InvalidOperationException($"Sales Order '{existingOrder.OrderNumber}' already exists for Quotation '{quotation.QuotationNumber}'.");

        var orderCount = await _context.SalesOrders.CountAsync() + 1;
        var order = new SalesOrder
        {
            CompanyId = quotation.CompanyId,
            OrderNumber = $"SO-{DateTime.Today:yyyyMMdd}-{orderCount:D4}",
            OrderDate = DateTime.Today,
            CustomerId = quotation.CustomerId,
            QuotationId = quotation.Id,
            ReferenceNumber = quotation.QuotationNumber,
            Salesperson = quotation.Salesperson,
            Status = "Pending",
            Notes = $"Converted from Quotation {quotation.QuotationNumber}. {quotation.Notes}",
            WithGST = quotation.WithGST,
            SubTotal = quotation.SubTotal,
            TaxAmount = quotation.TaxAmount,
            DiscountAmount = quotation.DiscountAmount,
            GrandTotal = quotation.GrandTotal
        };

        foreach (var qItem in quotation.Items)
        {
            order.Items.Add(new SalesOrderItem
            {
                ProductId = qItem.ProductId,
                ProductName = qItem.ProductName,
                UnitName = qItem.UnitName,
                Quantity = qItem.Quantity,
                DeliveredQuantity = 0,
                Rate = qItem.Rate,
                Discount = qItem.Discount,
                TaxPercentage = qItem.TaxPercentage,
                TaxAmount = qItem.TaxAmount,
                Amount = qItem.Amount,
                SortOrder = qItem.SortOrder
            });
        }

        _context.SalesOrders.Add(order);
        quotation.Status = "Converted";
        await _context.SaveChangesAsync();
        return order;
    }

    public async Task<DeliveryChallan> ConvertOrderToChallanAsync(int orderId)
    {
        var order = await _context.SalesOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.IsActive);

        if (order == null)
            throw new InvalidOperationException("Sales Order not found.");
        if (order.Status == "Cancelled")
            throw new InvalidOperationException($"Sales Order '{order.OrderNumber}' is cancelled.");
        if (order.Status == "Delivered" || order.Status == "Completed")
            throw new InvalidOperationException($"Sales Order '{order.OrderNumber}' has already been fully delivered.");

        var pendingItems = order.Items.Where(i => i.Quantity > i.DeliveredQuantity).ToList();
        if (!pendingItems.Any())
            throw new InvalidOperationException($"All items in Sales Order '{order.OrderNumber}' have already been delivered.");

        var challanCount = await _context.DeliveryChallans.CountAsync() + 1;
        var challan = new DeliveryChallan
        {
            CompanyId = order.CompanyId,
            ChallanNumber = $"DC-{DateTime.Today:yyyyMMdd}-{challanCount:D4}",
            ChallanDate = DateTime.Today,
            CustomerId = order.CustomerId,
            SalesOrderId = order.Id,
            Status = "Dispatched",
            Notes = $"Delivery Challan against Sales Order {order.OrderNumber}. {order.Notes}",
            WithGST = order.WithGST
        };

        foreach (var oItem in pendingItems)
        {
            var undeliveredQty = oItem.Quantity - oItem.DeliveredQuantity;
            var lineTax = order.WithGST ? Math.Round(undeliveredQty * oItem.Rate * (oItem.TaxPercentage / 100m), 2) : 0m;
            challan.Items.Add(new DeliveryChallanItem
            {
                ProductId = oItem.ProductId,
                ProductName = oItem.ProductName,
                UnitName = oItem.UnitName,
                Quantity = undeliveredQty,
                Rate = oItem.Rate,
                TaxPercentage = oItem.TaxPercentage,
                TaxAmount = lineTax,
                Amount = (undeliveredQty * oItem.Rate) + lineTax,
                SortOrder = oItem.SortOrder
            });
        }

        challan.SubTotal = challan.Items.Sum(i => i.Quantity * i.Rate);
        challan.TaxAmount = order.WithGST ? challan.Items.Sum(i => i.TaxAmount) : 0m;
        challan.GrandTotal = challan.SubTotal + challan.TaxAmount;

        return await SaveDeliveryChallanAsync(challan);
    }

    public async Task<SalesInvoice> ConvertOrderToInvoiceAsync(int orderId)
    {
        var order = await _context.SalesOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.IsActive);

        if (order == null)
            throw new InvalidOperationException("Sales Order not found.");
        if (order.Status == "Cancelled")
            throw new InvalidOperationException($"Sales Order '{order.OrderNumber}' is cancelled.");
        if (order.Status == "Invoiced" || order.Status == "Completed")
            throw new InvalidOperationException($"Sales Order '{order.OrderNumber}' has already been invoiced.");

        var existingInvoice = await _context.SalesInvoices
            .FirstOrDefaultAsync(i => i.SalesOrderId == order.Id && i.IsActive && i.Status != "Cancelled");
        if (existingInvoice != null)
            throw new InvalidOperationException($"Sales Invoice '{existingInvoice.InvoiceNumber}' already exists for Sales Order '{order.OrderNumber}'.");

        var billNumber = await GenerateBillNumberAsync("sales");

        var invoice = new SalesInvoice
        {
            CompanyId = order.CompanyId,
            InvoiceNumber = billNumber,
            InvoiceDate = DateTime.Today,
            CustomerId = order.CustomerId,
            SalesOrderId = order.Id,
            ReferenceNumber = order.OrderNumber,
            Salesperson = order.Salesperson,
            Status = "Posted",
            Notes = $"Invoice against Sales Order {order.OrderNumber}. {order.Notes}",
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
            invoice.Items.Add(new SalesInvoiceItem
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

    public async Task<List<SalesQuotation>> GetQuotationsByCustomerIdAsync(int customerId)
    {
        return await _context.SalesQuotations
            .Where(q => q.CustomerId == customerId && q.IsActive && q.Status != "Cancelled")
            .OrderByDescending(q => q.QuotationDate)
            .ToListAsync();
    }

    public async Task<List<SalesOrder>> GetOrdersByCustomerIdAsync(int customerId)
    {
        return await _context.SalesOrders
            .Where(o => o.CustomerId == customerId && o.IsActive && o.Status != "Cancelled")
            .OrderByDescending(o => o.OrderDate)
            .ToListAsync();
    }

    public async Task<List<DeliveryChallan>> GetChallansByCustomerIdAsync(int customerId)
    {
        return await _context.DeliveryChallans
            .Where(c => c.CustomerId == customerId && c.IsActive && c.Status != "Cancelled")
            .OrderByDescending(c => c.ChallanDate)
            .ToListAsync();
    }

    public async Task<List<ERP.ViewModels.OrderItemPendingDto>> GetOrderPendingItemsForDeliveryAsync(int orderId)
    {
        var order = await _context.SalesOrders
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
            FulfilledQuantity = i.DeliveredQuantity,
            PendingQuantity = Math.Max(0m, i.Quantity - i.DeliveredQuantity),
            Rate = i.Rate,
            Discount = i.Discount,
            TaxPercentage = i.TaxPercentage,
            TaxAmount = i.TaxAmount,
            Amount = i.Amount,
            SortOrder = i.SortOrder
        }).ToList();
    }

    public async Task<List<ERP.ViewModels.OrderItemPendingDto>> GetOrderItemsForInvoicingAsync(int orderId)
    {
        var order = await _context.SalesOrders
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
            FulfilledQuantity = i.DeliveredQuantity,
            PendingQuantity = i.Quantity,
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
