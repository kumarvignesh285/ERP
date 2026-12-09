using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Filters;
using ERP.Interfaces;
using ERP.Models;
using ERP.ViewModels;

namespace ERP.Controllers;

[Authorize]
[Permission("Accounts", "View")]
[Route("Accounts")]
public class AccountsController : Controller
{
    private readonly IAccountingService _accountingService;
    private readonly IMasterService _masterService;

    public AccountsController(IAccountingService accountingService, IMasterService masterService)
    {
        _accountingService = accountingService;
        _masterService = masterService;
    }

    private async Task<VoucherPageViewModel> BuildVoucherPageModel(string voucherType)
    {
        var ledgers = await _masterService.GetLedgersAsync();
        var paymentModes = await _masterService.GetPaymentModesAsync();

        var filteredLedgers = ledgers;
        if (voucherType == "Contra")
        {
            filteredLedgers = ledgers.Where(l =>
                l.IsActive && (
                    l.LedgerName.Contains("Cash", StringComparison.OrdinalIgnoreCase) ||
                    l.LedgerName.Contains("Bank", StringComparison.OrdinalIgnoreCase) ||
                    (l.AccountGroup != null && (
                        l.AccountGroup.GroupName.Contains("Cash", StringComparison.OrdinalIgnoreCase) ||
                        l.AccountGroup.GroupName.Contains("Bank", StringComparison.OrdinalIgnoreCase)
                    ))
                )
            ).ToList();
        }

        return new VoucherPageViewModel
        {
            Vouchers = await _accountingService.GetVouchersAsync(voucherType),
            PaymentModes = paymentModes,
            LedgerLookups = filteredLedgers.Select(l => new LedgerLookupViewModel
            {
                Id = l.Id,
                LedgerCode = l.LedgerCode,
                LedgerName = l.LedgerName,
                BalanceType = l.BalanceType
            }).ToList()
        };
    }

    // --- Receipt Voucher ---
    [HttpGet("ReceiptVoucher")]
    public async Task<IActionResult> ReceiptVoucher()
    {
        return View(await BuildVoucherPageModel("Receipt"));
    }

    // --- Payment Voucher ---
    [HttpGet("PaymentVoucher")]
    public async Task<IActionResult> PaymentVoucher()
    {
        return View(await BuildVoucherPageModel("Payment"));
    }

    // --- Contra Voucher ---
    [HttpGet("ContraVoucher")]
    public async Task<IActionResult> ContraVoucher()
    {
        return View(await BuildVoucherPageModel("Contra"));
    }

    // --- Journal Voucher ---
    [HttpGet("JournalVoucher")]
    public async Task<IActionResult> JournalVoucher()
    {
        return View(await BuildVoucherPageModel("Journal"));
    }

    // --- Debit Note ---
    [HttpGet("DebitNote")]
    public async Task<IActionResult> DebitNote()
    {
        return View(await BuildVoucherPageModel("DebitNote"));
    }

    // --- Credit Note ---
    [HttpGet("CreditNote")]
    public async Task<IActionResult> CreditNote()
    {
        return View(await BuildVoucherPageModel("CreditNote"));
    }

    private Dictionary<string, string> GetModelStateErrors() =>
        ModelState.Where(x => x.Value?.Errors.Count > 0)
                  .ToDictionary(
                      k => k.Key,
                      v => v.Value!.Errors.First().ErrorMessage
                  );

    [HttpPost("SaveVoucher")]
    public async Task<IActionResult> SaveVoucher([FromBody] Voucher voucher)
    {
        if (!ModelState.IsValid)
        {
            return Json(ApiResponse.Fail("Please correct the highlighted validation errors.", GetModelStateErrors()));
        }

        try
        {
            var saved = await _accountingService.SaveVoucherAsync(voucher);
            return Json(ApiResponse.Ok("Voucher saved successfully.", saved));
        }
        catch (Exception ex)
        {
            return Json(ApiResponse.Fail(ex.Message));
        }
    }

    [HttpPost("DeleteVoucher")]
    public async Task<IActionResult> DeleteVoucher(int id)
    {
        var (success, msg) = await _accountingService.DeleteVoucherAsync(id);
        return Json(success ? ApiResponse.Ok(msg) : ApiResponse.Fail(msg));
    }

    [HttpGet("GetVoucher/{id}")]
    public async Task<IActionResult> GetVoucher(int id)
    {
        var voucher = await _accountingService.GetVoucherByIdAsync(id);
        if (voucher == null) return NotFound(ApiResponse.Fail("Voucher not found."));

        var ledgers = await _masterService.GetLedgersAsync();
        foreach (var item in voucher.Items)
        {
            var ledger = ledgers.FirstOrDefault(l => l.Id == item.LedgerId);
            if (ledger != null)
            {
                item.Ledger = ledger;
            }
        }

        return Json(voucher);
    }

    // --- Cash Book ---
    [HttpGet("CashBook")]
    public async Task<IActionResult> CashBook(DateTime? startDate, DateTime? endDate)
    {
        var start = startDate ?? DateTime.Today.AddMonths(-1);
        var end = endDate ?? DateTime.Today;
        var stmt = await _accountingService.GetCashBookStatementAsync(start, end);
        return View(new BookPageViewModel
        {
            StartDate = start.ToString("yyyy-MM-dd"),
            EndDate = end.ToString("yyyy-MM-dd"),
            OpeningBalance = stmt.OpeningBalance,
            TotalDebit = stmt.TotalDebit,
            TotalCredit = stmt.TotalCredit,
            ClosingBalance = stmt.ClosingBalance,
            Entries = stmt.Entries,
            Items = stmt.Entries.Select(e => new VoucherItem
            {
                VoucherId = e.VoucherId,
                Voucher = new Voucher { Id = e.VoucherId, VoucherDate = e.Date, VoucherNumber = e.VoucherNumber, VoucherType = e.VoucherType, Narration = e.Narration },
                Particulars = e.CounterLedgerName,
                DebitAmount = e.Debit,
                CreditAmount = e.Credit
            }).ToList()
        });
    }

    // --- Bank Book ---
    [HttpGet("BankBook")]
    public async Task<IActionResult> BankBook(DateTime? startDate, DateTime? endDate, int? bankLedgerId = null)
    {
        var start = startDate ?? DateTime.Today.AddMonths(-1);
        var end = endDate ?? DateTime.Today;
        var stmt = await _accountingService.GetBankBookStatementAsync(start, end, bankLedgerId);
        var allLedgers = await _masterService.GetLedgersAsync();
        var bankLedgers = allLedgers
            .Where(l => l.IsActive && (l.LedgerName.Contains("Bank") || (l.AccountGroup != null && l.AccountGroup.GroupName.Contains("Bank"))))
            .ToList();

        return View(new BookPageViewModel
        {
            StartDate = start.ToString("yyyy-MM-dd"),
            EndDate = end.ToString("yyyy-MM-dd"),
            SelectedBankId = bankLedgerId,
            BankLedgers = bankLedgers,
            OpeningBalance = stmt.OpeningBalance,
            TotalDebit = stmt.TotalDebit,
            TotalCredit = stmt.TotalCredit,
            ClosingBalance = stmt.ClosingBalance,
            Entries = stmt.Entries,
            Items = stmt.Entries.Select(e => new VoucherItem
            {
                VoucherId = e.VoucherId,
                Voucher = new Voucher { Id = e.VoucherId, VoucherDate = e.Date, VoucherNumber = e.VoucherNumber, VoucherType = e.VoucherType, Narration = e.Narration },
                Particulars = e.CounterLedgerName,
                DebitAmount = e.Debit,
                CreditAmount = e.Credit
            }).ToList()
        });
    }
}
