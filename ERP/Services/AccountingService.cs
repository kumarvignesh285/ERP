using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Interfaces;
using ERP.Models;

namespace ERP.Services;

public class AccountingService : IAccountingService
{
    private readonly AppDbContext _context;

    public AccountingService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<Voucher>> GetVouchersAsync(string? type = null)
    {
        var query = _context.Vouchers.Where(v => v.IsActive);
        if (!string.IsNullOrEmpty(type))
        {
            query = query.Where(v => v.VoucherType == type);
        }
        return await query.OrderByDescending(v => v.VoucherDate).ToListAsync();
    }

    public async Task<Voucher?> GetVoucherByIdAsync(int id)
    {
        return await _context.Vouchers
            .Include(v => v.Items)
            .ThenInclude(i => i.Ledger)
            .FirstOrDefaultAsync(v => v.Id == id);
    }

    public async Task<Voucher> SaveVoucherAsync(Voucher voucher)
    {
        if (string.IsNullOrWhiteSpace(voucher.VoucherNumber))
            throw new InvalidOperationException("Voucher Number is required.");

        var vNumLower = voucher.VoucherNumber.Trim().ToLowerInvariant();
        var duplicateVoucher = await _context.Vouchers
            .AnyAsync(v => v.VoucherNumber.ToLower() == vNumLower && v.Id != voucher.Id && v.IsActive);
        if (duplicateVoucher)
            throw new InvalidOperationException($"Voucher number '{voucher.VoucherNumber}' already exists. Duplicate document numbers are not permitted.");

        if (voucher.Items == null || voucher.Items.Count < 2)
            throw new InvalidOperationException("An accounting voucher must contain at least two entries (Debit and Credit).");

        foreach (var item in voucher.Items)
        {
            if (item.LedgerId <= 0)
                throw new InvalidOperationException("Every voucher row must have a valid Ledger Account selected.");
            if (item.DebitAmount < 0 || item.CreditAmount < 0)
                throw new InvalidOperationException("Debit and Credit amounts cannot be negative.");
            if (item.DebitAmount == 0 && item.CreditAmount == 0)
                throw new InvalidOperationException("Each voucher row must have either a Debit or Credit amount greater than 0.");
        }

        var totalDebit = voucher.Items.Sum(i => i.DebitAmount);
        var totalCredit = voucher.Items.Sum(i => i.CreditAmount);

        if (Math.Abs(totalDebit - totalCredit) > 0.001m)
        {
            throw new InvalidOperationException($"Voucher is out of balance! Total Debit (₹{totalDebit:N2}) must equal Total Credit (₹{totalCredit:N2}). Difference: ₹{Math.Abs(totalDebit - totalCredit):N2}.");
        }

        if (string.Equals(voucher.VoucherType, "Contra", StringComparison.OrdinalIgnoreCase))
        {
            var ledgerIds = voucher.Items.Select(i => i.LedgerId).Distinct().ToList();
            var ledgers = await _context.Ledgers
                .Include(l => l.AccountGroup)
                .Where(l => ledgerIds.Contains(l.Id) && l.IsActive)
                .ToListAsync();

            foreach (var l in ledgers)
            {
                var isCashOrBank = l.LedgerName.Contains("Cash", StringComparison.OrdinalIgnoreCase) ||
                                   l.LedgerName.Contains("Bank", StringComparison.OrdinalIgnoreCase) ||
                                   (l.AccountGroup != null && (l.AccountGroup.GroupName.Contains("Cash", StringComparison.OrdinalIgnoreCase) || l.AccountGroup.GroupName.Contains("Bank", StringComparison.OrdinalIgnoreCase)));

                if (!isCashOrBank)
                {
                    throw new InvalidOperationException($"Invalid ledger '{l.LedgerName}' selected for Contra Voucher. Contra vouchers are strictly restricted to Cash and Bank accounts.");
                }
            }
        }

        voucher.TotalAmount = totalDebit;

        if (voucher.Id == 0)
        {
            _context.Vouchers.Add(voucher);
        }
        else
        {
            var existing = await _context.Vouchers.Include(v => v.Items).FirstOrDefaultAsync(v => v.Id == voucher.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("Voucher not found or access denied for the current company context.");
            }

            _context.VoucherItems.RemoveRange(existing.Items);
            voucher.CompanyId = existing.CompanyId;
            voucher.CreatedAt = existing.CreatedAt;
            voucher.CreatedBy = existing.CreatedBy;
            _context.Entry(existing).CurrentValues.SetValues(voucher);
            foreach (var item in voucher.Items)
            {
                existing.Items.Add(item);
            }
            voucher = existing;
        }
        await _context.SaveChangesAsync();
        return voucher;
    }

    public async Task<(bool Success, string Message)> DeleteVoucherAsync(int id)
    {
        var item = await _context.Vouchers.FindAsync(id);
        if (item == null) return (false, "Voucher not found or already removed.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, $"Voucher '{item.VoucherNumber}' deleted successfully.");
    }

    public async Task<List<LedgerBalance>> GetTrialBalanceAsync()
    {
        var ledgers = await _context.Ledgers.Include(l => l.AccountGroup).Where(l => l.IsActive).ToListAsync();
        var voucherItems = await _context.VoucherItems.Include(vi => vi.Voucher).Where(vi => vi.Voucher!.IsActive).ToListAsync();

        var result = new List<LedgerBalance>();
        foreach (var l in ledgers)
        {
            var debit = voucherItems.Where(vi => vi.LedgerId == l.Id).Sum(vi => vi.DebitAmount);
            var credit = voucherItems.Where(vi => vi.LedgerId == l.Id).Sum(vi => vi.CreditAmount);

            decimal bal = l.OpeningBalance;
            if (l.BalanceType == "Dr")
                bal += (debit - credit);
            else
                bal += (credit - debit);

            result.Add(new LedgerBalance
            {
                LedgerId = l.Id,
                LedgerCode = l.LedgerCode,
                LedgerName = l.LedgerName,
                GroupName = l.AccountGroup?.GroupName ?? "Unknown",
                GroupType = l.AccountGroup?.GroupType ?? "Asset",
                Debit = debit,
                Credit = credit,
                Balance = Math.Abs(bal),
                BalanceType = bal >= 0 ? l.BalanceType : (l.BalanceType == "Dr" ? "Cr" : "Dr")
            });
        }
        return result;
    }

    public async Task<ProfitAndLossStatement> GetProfitAndLossAsync(DateTime startDate, DateTime endDate)
    {
        var balances = await GetTrialBalanceAsync();
        var pnl = new ProfitAndLossStatement();

        var salesLedgers = balances.Where(b => b.GroupType == "Income" || b.GroupName.Contains("Sales") || b.GroupName.Contains("Revenue")).ToList();
        pnl.GrossSales = salesLedgers.Sum(s => s.Credit - s.Debit);

        var purchaseLedgers = balances.Where(b => b.GroupName.Contains("Purchase") || b.GroupName.Contains("Direct Expense") || b.GroupName.Contains("Cost of Goods")).ToList();
        pnl.CostOfGoodsSold = purchaseLedgers.Sum(p => p.Debit - p.Credit);

        pnl.IndirectExpenses = balances.Where(b =>
            !purchaseLedgers.Any(pl => pl.LedgerId == b.LedgerId) &&
            (b.GroupType == "Expense" || b.GroupName.Contains("Indirect Expense") || b.GroupName.Contains("Administrative") || b.GroupName.Contains("Operating"))).ToList();
        pnl.TotalIndirectExpenses = pnl.IndirectExpenses.Sum(e => e.Balance);

        pnl.IndirectIncomes = balances.Where(b =>
            !salesLedgers.Any(sl => sl.LedgerId == b.LedgerId) &&
            (b.GroupName.Contains("Indirect Income") || b.GroupName.Contains("Other Income"))).ToList();
        pnl.TotalIndirectIncomes = pnl.IndirectIncomes.Sum(i => i.Balance);

        return pnl;
    }

    public async Task<BalanceSheetStatement> GetBalanceSheetAsync(DateTime date)
    {
        var balances = await GetTrialBalanceAsync();
        var bs = new BalanceSheetStatement();

        bs.Assets = balances.Where(b =>
            b.GroupType == "Asset" ||
            b.GroupName.Contains("Asset") ||
            b.GroupName.Contains("Debtors") ||
            b.GroupName.Contains("Bank") ||
            b.GroupName.Contains("Cash") ||
            (b.GroupName.Contains("Duties & Taxes") && b.BalanceType == "Dr")).ToList();
        bs.TotalAssets = bs.Assets.Sum(a => a.Balance);

        bs.Liabilities = balances.Where(b =>
            b.GroupType == "Liability" ||
            b.GroupName.Contains("Liability") ||
            b.GroupName.Contains("Creditors") ||
            b.GroupName.Contains("Loan") ||
            (b.GroupName.Contains("Duties & Taxes") && b.BalanceType == "Cr")).ToList();
        bs.TotalLiabilities = bs.Liabilities.Sum(l => l.Balance);

        bs.Equities = balances.Where(b =>
            b.GroupType == "Equity" ||
            b.GroupName.Contains("Capital") ||
            b.GroupName.Contains("Equity") ||
            b.GroupName.Contains("Reserves")).ToList();

        // Current-period profit/loss dynamically transferred into equity without creating duplicate closing vouchers
        var pnl = await GetProfitAndLossAsync(DateTime.MinValue, date);
        var netProfit = pnl.NetProfit;
        if (netProfit != 0)
        {
            bs.Equities.Add(new LedgerBalance
            {
                LedgerCode = "PL-CURRENT",
                LedgerName = netProfit >= 0 ? "Profit & Loss Account (Current Period Profit)" : "Profit & Loss Account (Current Period Loss)",
                GroupName = "Reserves & Surplus",
                GroupType = "Equity",
                Balance = Math.Abs(netProfit),
                BalanceType = netProfit >= 0 ? "Cr" : "Dr"
            });
        }

        // Net equities: Credits increase equity, Debits decrease equity
        bs.TotalEquities = bs.Equities.Sum(e => e.BalanceType == "Cr" ? e.Balance : -e.Balance);

        return bs;
    }

    public async Task<BookStatementResult> GetCashBookStatementAsync(DateTime startDate, DateTime endDate)
    {
        var start = startDate.Date;
        var end = endDate.Date.AddDays(1).AddTicks(-1);

        var cashLedgers = await _context.Ledgers
            .Include(l => l.AccountGroup)
            .Where(l => l.IsActive && (l.LedgerName.Contains("Cash") || (l.AccountGroup != null && l.AccountGroup.GroupName.Contains("Cash"))))
            .ToListAsync();

        var cashLedgerIds = cashLedgers.Select(l => l.Id).ToHashSet();

        decimal initialBal = cashLedgers.Sum(l => l.BalanceType == "Dr" ? l.OpeningBalance : -l.OpeningBalance);

        var priorItems = await _context.VoucherItems
            .Include(vi => vi.Voucher)
            .Where(vi => vi.Voucher != null && vi.Voucher.IsActive && cashLedgerIds.Contains(vi.LedgerId) && vi.Voucher.VoucherDate < start)
            .ToListAsync();

        decimal priorMovements = priorItems.Sum(vi => vi.DebitAmount - vi.CreditAmount);
        decimal openingBalance = initialBal + priorMovements;

        var vouchers = await _context.Vouchers
            .Include(v => v.Items)
                .ThenInclude(i => i.Ledger)
            .Where(v => v.IsActive && v.VoucherDate >= start && v.VoucherDate <= end &&
                        v.Items.Any(i => cashLedgerIds.Contains(i.LedgerId)))
            .OrderBy(v => v.VoucherDate)
            .ThenBy(v => v.Id)
            .ToListAsync();

        var entries = new List<BookEntryDto>();
        decimal runningBalance = openingBalance;
        decimal totalDebit = 0m;
        decimal totalCredit = 0m;

        foreach (var v in vouchers)
        {
            var cashItems = v.Items.Where(i => cashLedgerIds.Contains(i.LedgerId)).ToList();
            var debit = cashItems.Sum(i => i.DebitAmount);
            var credit = cashItems.Sum(i => i.CreditAmount);

            var counterItems = v.Items.Where(i => !cashLedgerIds.Contains(i.LedgerId)).ToList();
            string counterLedgerName;
            if (counterItems.Any())
            {
                counterLedgerName = string.Join(", ", counterItems
                    .Select(c => c.Ledger?.LedgerName)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .Distinct());
            }
            else
            {
                counterLedgerName = string.Join(", ", cashItems.Select(c => c.Ledger?.LedgerName).Distinct());
            }

            if (string.IsNullOrWhiteSpace(counterLedgerName))
            {
                counterLedgerName = v.Narration ?? "Cash Transaction";
            }

            runningBalance += (debit - credit);
            totalDebit += debit;
            totalCredit += credit;

            entries.Add(new BookEntryDto
            {
                VoucherId = v.Id,
                Date = v.VoucherDate,
                VoucherNumber = v.VoucherNumber,
                VoucherType = v.VoucherType,
                CounterLedgerName = counterLedgerName,
                Narration = v.Narration,
                Debit = debit,
                Credit = credit,
                RunningBalance = runningBalance
            });
        }

        return new BookStatementResult
        {
            OpeningBalance = openingBalance,
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            ClosingBalance = runningBalance,
            Entries = entries
        };
    }

    public async Task<BookStatementResult> GetBankBookStatementAsync(DateTime startDate, DateTime endDate, int? bankLedgerId = null)
    {
        var start = startDate.Date;
        var end = endDate.Date.AddDays(1).AddTicks(-1);

        var query = _context.Ledgers
            .Include(l => l.AccountGroup)
            .Where(l => l.IsActive && (l.LedgerName.Contains("Bank") || (l.AccountGroup != null && l.AccountGroup.GroupName.Contains("Bank"))));

        if (bankLedgerId.HasValue && bankLedgerId.Value > 0)
        {
            query = query.Where(l => l.Id == bankLedgerId.Value);
        }

        var bankLedgers = await query.ToListAsync();
        var bankLedgerIds = bankLedgers.Select(l => l.Id).ToHashSet();

        decimal initialBal = bankLedgers.Sum(l => l.BalanceType == "Dr" ? l.OpeningBalance : -l.OpeningBalance);

        var priorItems = await _context.VoucherItems
            .Include(vi => vi.Voucher)
            .Where(vi => vi.Voucher != null && vi.Voucher.IsActive && bankLedgerIds.Contains(vi.LedgerId) && vi.Voucher.VoucherDate < start)
            .ToListAsync();

        decimal priorMovements = priorItems.Sum(vi => vi.DebitAmount - vi.CreditAmount);
        decimal openingBalance = initialBal + priorMovements;

        var vouchers = await _context.Vouchers
            .Include(v => v.Items)
                .ThenInclude(i => i.Ledger)
            .Where(v => v.IsActive && v.VoucherDate >= start && v.VoucherDate <= end &&
                        v.Items.Any(i => bankLedgerIds.Contains(i.LedgerId)))
            .OrderBy(v => v.VoucherDate)
            .ThenBy(v => v.Id)
            .ToListAsync();

        var entries = new List<BookEntryDto>();
        decimal runningBalance = openingBalance;
        decimal totalDebit = 0m;
        decimal totalCredit = 0m;

        foreach (var v in vouchers)
        {
            var bankItems = v.Items.Where(i => bankLedgerIds.Contains(i.LedgerId)).ToList();
            var debit = bankItems.Sum(i => i.DebitAmount);
            var credit = bankItems.Sum(i => i.CreditAmount);

            var counterItems = v.Items.Where(i => !bankLedgerIds.Contains(i.LedgerId)).ToList();
            string counterLedgerName;
            if (counterItems.Any())
            {
                counterLedgerName = string.Join(", ", counterItems
                    .Select(c => c.Ledger?.LedgerName)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .Distinct());
            }
            else
            {
                counterLedgerName = string.Join(", ", bankItems.Select(c => c.Ledger?.LedgerName).Distinct());
            }

            if (string.IsNullOrWhiteSpace(counterLedgerName))
            {
                counterLedgerName = v.Narration ?? "Bank Transaction";
            }

            runningBalance += (debit - credit);
            totalDebit += debit;
            totalCredit += credit;

            entries.Add(new BookEntryDto
            {
                VoucherId = v.Id,
                Date = v.VoucherDate,
                VoucherNumber = v.VoucherNumber,
                VoucherType = v.VoucherType,
                CounterLedgerName = counterLedgerName,
                Narration = v.Narration,
                Debit = debit,
                Credit = credit,
                RunningBalance = runningBalance
            });
        }

        return new BookStatementResult
        {
            OpeningBalance = openingBalance,
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            ClosingBalance = runningBalance,
            Entries = entries
        };
    }

    public async Task<List<VoucherItem>> GetCashBookAsync(DateTime startDate, DateTime endDate)
    {
        var stmt = await GetCashBookStatementAsync(startDate, endDate);
        return stmt.Entries.Select(e => new VoucherItem
        {
            VoucherId = e.VoucherId,
            Voucher = new Voucher
            {
                Id = e.VoucherId,
                VoucherDate = e.Date,
                VoucherNumber = e.VoucherNumber,
                VoucherType = e.VoucherType,
                Narration = e.Narration
            },
            Particulars = e.CounterLedgerName,
            DebitAmount = e.Debit,
            CreditAmount = e.Credit
        }).ToList();
    }

    public async Task<List<VoucherItem>> GetBankBookAsync(DateTime startDate, DateTime endDate)
    {
        var stmt = await GetBankBookStatementAsync(startDate, endDate);
        return stmt.Entries.Select(e => new VoucherItem
        {
            VoucherId = e.VoucherId,
            Voucher = new Voucher
            {
                Id = e.VoucherId,
                VoucherDate = e.Date,
                VoucherNumber = e.VoucherNumber,
                VoucherType = e.VoucherType,
                Narration = e.Narration
            },
            Particulars = e.CounterLedgerName,
            DebitAmount = e.Debit,
            CreditAmount = e.Credit
        }).ToList();
    }

    public async Task<List<VoucherItem>> GetLedgerReportAsync(int ledgerId, DateTime startDate, DateTime endDate)
    {
        return await _context.VoucherItems
            .Include(vi => vi.Voucher)
            .Include(vi => vi.Ledger)
            .Where(vi => vi.LedgerId == ledgerId && vi.Voucher!.IsActive && vi.Voucher.VoucherDate >= startDate && vi.Voucher.VoucherDate <= endDate)
            .OrderBy(vi => vi.Voucher!.VoucherDate)
            .ToListAsync();
    }
}
