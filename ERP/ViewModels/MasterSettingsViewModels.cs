using System.ComponentModel.DataAnnotations;
using ERP.Models;

namespace ERP.ViewModels;

public class MasterSettingsViewModel
{
    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string CompanyCode { get; set; } = string.Empty;
    public int? SelectedBranchId { get; set; }
    public string ScopeMode { get; set; } = "Company"; // "System", "Company", "Branch"
    public string ActiveTab { get; set; } = "company-branch";
    public bool IsAdvancedMode { get; set; } = false;
    public string? SearchQuery { get; set; }

    public string? ConcurrencyStamp { get; set; }
    public bool ForceOverwrite { get; set; } = false;
    public bool HasSavedSmtpPassword { get; set; }
    public bool HasSavedSmsApiKey { get; set; }
    public bool ClearSmtpPassword { get; set; }
    public bool ClearSmsApiKey { get; set; }

    public bool IsSuperAdmin { get; set; }
    public bool IsCompanyAdmin { get; set; }
    public Company? ActiveCompanyProfile { get; set; }
    public int RecentAuditCount { get; set; }

    // Keys explicitly overridden at the current scope (e.g. Branch override vs Company default)
    public HashSet<string> OverriddenKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // Company default values for comparison when in Branch scope
    public Dictionary<string, string> ParentCompanyValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Dropdown Source Lists
    public List<Company> AvailableCompanies { get; set; } = new();
    public List<Branch> AvailableBranches { get; set; } = new();
    public List<Warehouse> AvailableWarehouses { get; set; } = new();
    public List<Tax> AvailableTaxes { get; set; } = new();
    public List<PaymentMode> AvailablePaymentModes { get; set; } = new();
    public List<Unit> AvailableUnits { get; set; } = new();

    // 14 Category Models
    public CompanyBranchSettingsModel CompanyBranch { get; set; } = new();
    public GstTaxSettingsModel GstTax { get; set; } = new();
    public DocumentNumberingSettingsModel DocumentNumbering { get; set; } = new();
    public InventorySettingsModel Inventory { get; set; } = new();
    public PricingDiscountSettingsModel PricingDiscount { get; set; } = new();
    public PaymentSettingsModel Payment { get; set; } = new();
    public CustomerSupplierSettingsModel CustomerSupplier { get; set; } = new();
    public InvoicePrintingSettingsModel InvoicePrinting { get; set; } = new();
    public NotificationSettingsModel Notification { get; set; } = new();
    public SecurityApprovalSettingsModel SecurityApproval { get; set; } = new();
    public BarcodeProductSettingsModel BarcodeProduct { get; set; } = new();
    public LoyaltyRewardsSettingsModel LoyaltyRewards { get; set; } = new();
    public ShiftCashSettingsModel ShiftCash { get; set; } = new();
    public SystemPreferencesModel SystemPreferences { get; set; } = new();
}

public class CompanyBranchSettingsModel
{
    [Display(Name = "Enable Multi-Branch Operation")]
    public bool MultiBranchEnabled { get; set; } = true;

    [Display(Name = "Default Branch")]
    public int? DefaultBranchId { get; set; }

    [Display(Name = "Branch Auto-Code Prefix")]
    [MaxLength(20)]
    public string BranchCodePrefix { get; set; } = "BR-";

    [Display(Name = "Auto-Approve Inter-Branch Stock Transfers")]
    public bool AutoApproveBranchTransfers { get; set; } = false;

    [Display(Name = "Auto-Receive Inter-Branch Transfers")]
    public bool AutoReceiveBranchTransfers { get; set; } = false;

    [Display(Name = "Enable Branch-Specific Product Pricing")]
    public bool BranchSpecificPricing { get; set; } = false;

    [Display(Name = "Enable Branch-Specific Document Prefixes")]
    public bool BranchSpecificDocumentPrefixes { get; set; } = false;

    [Display(Name = "Allow Centralized Customer Sharing")]
    public bool CentralizedCustomerSharing { get; set; } = true;
}

public class GstTaxSettingsModel
{
    [Display(Name = "Enable Goods & Services Tax (GST)")]
    public bool GstEnabled { get; set; } = true;

    [Display(Name = "Default Tax Rate (%)")]
    [Range(0, 100)]
    public decimal DefaultGstRate { get; set; } = 18.00m;

    [Display(Name = "Composition Scheme Registered Dealer")]
    public bool CompositionScheme { get; set; } = false;

    [Display(Name = "Reverse Charge Mechanism (RCM) Enabled")]
    public bool ReverseChargeMechanism { get; set; } = false;

    [Display(Name = "Product Prices are Tax-Inclusive by Default")]
    public bool TaxInclusivePricing { get; set; } = false;

    [Display(Name = "E-Way Bill Generation Threshold (₹)")]
    [Range(0, 10000000)]
    public decimal EWayBillThreshold { get; set; } = 50000.00m;

    [Display(Name = "E-Invoice Generation Threshold (₹)")]
    [Range(0, 1000000000)]
    public decimal EInvoiceThreshold { get; set; } = 5000000.00m;

    [Display(Name = "Default HSN / SAC Code")]
    [MaxLength(20)]
    public string DefaultHsnCode { get; set; } = "8471";

    [Display(Name = "Print HSN/SAC Summary Table on Invoices")]
    public bool PrintHsnSummary { get; set; } = true;

    [Display(Name = "Validate Customer GSTIN Before Invoice Save")]
    public bool ValidateCustomerGstin { get; set; } = true;

    [Display(Name = "Auto-Determine IGST vs CGST/SGST by State Code")]
    public bool AutoDetectGstType { get; set; } = true;
}

public class DocumentNumberingSettingsModel
{
    [Required, Display(Name = "Sales Invoice Prefix")]
    [MaxLength(20)]
    public string SalesInvoicePrefix { get; set; } = "INV-";

    [Display(Name = "Sales Invoice Suffix")]
    [MaxLength(20)]
    public string? SalesInvoiceSuffix { get; set; } = "";

    [Display(Name = "Sales Invoice Zero-Padding Digits")]
    [Range(1, 10)]
    public int SalesInvoicePadding { get; set; } = 6;

    [Display(Name = "Sales Invoice Next Number")]
    [Range(1, 9999999)]
    public int SalesInvoiceNextNumber { get; set; } = 1;

    [Display(Name = "Document Reset Frequency")]
    public string ResetFrequency { get; set; } = "Never"; // Never, Yearly, Monthly

    [Display(Name = "Sales Quotation Prefix")]
    [MaxLength(20)]
    public string QuotationPrefix { get; set; } = "QTN-";

    [Display(Name = "Sales Quotation Next Number")]
    [Range(1, 9999999)]
    public int QuotationNextNumber { get; set; } = 1;

    [Display(Name = "Sales Order Prefix")]
    [MaxLength(20)]
    public string SalesOrderPrefix { get; set; } = "SO-";

    [Display(Name = "Sales Order Next Number")]
    [Range(1, 9999999)]
    public int SalesOrderNextNumber { get; set; } = 1;

    [Display(Name = "Delivery Challan Prefix")]
    [MaxLength(20)]
    public string DeliveryChallanPrefix { get; set; } = "DC-";

    [Display(Name = "Delivery Challan Next Number")]
    [Range(1, 9999999)]
    public int DeliveryChallanNextNumber { get; set; } = 1;

    [Display(Name = "Purchase Order Prefix")]
    [MaxLength(20)]
    public string PurchaseOrderPrefix { get; set; } = "PO-";

    [Display(Name = "Purchase Order Next Number")]
    [Range(1, 9999999)]
    public int PurchaseOrderNextNumber { get; set; } = 1;

    [Display(Name = "Purchase Invoice Prefix")]
    [MaxLength(20)]
    public string PurchaseInvoicePrefix { get; set; } = "PINV-";

    [Display(Name = "Purchase Invoice Next Number")]
    [Range(1, 9999999)]
    public int PurchaseInvoiceNextNumber { get; set; } = 1;

    [Display(Name = "Receipt Voucher Prefix")]
    [MaxLength(20)]
    public string ReceiptVoucherPrefix { get; set; } = "RV-";

    [Display(Name = "Receipt Voucher Next Number")]
    [Range(1, 9999999)]
    public int ReceiptVoucherNextNumber { get; set; } = 1;

    [Display(Name = "Payment Voucher Prefix")]
    [MaxLength(20)]
    public string PaymentVoucherPrefix { get; set; } = "PV-";

    [Display(Name = "Payment Voucher Next Number")]
    [Range(1, 9999999)]
    public int PaymentVoucherNextNumber { get; set; } = 1;

    [Display(Name = "Strict Concurrency Locking on Reservation")]
    public bool EnforceConcurrencyLocking { get; set; } = true;

    [Display(Name = "Allow Manual Invoice Number Override")]
    public bool AllowManualNumberOverride { get; set; } = false;
}

public class InventorySettingsModel
{
    [Display(Name = "Allow Negative Stock Billing")]
    public bool AllowNegativeStock { get; set; } = false;

    [Display(Name = "Inventory Valuation Method")]
    public string ValuationMethod { get; set; } = "FIFO"; // FIFO, Weighted Average, LIFO

    [Display(Name = "Global Low Stock Warning Threshold")]
    [Range(0, 10000)]
    public decimal LowStockThreshold { get; set; } = 5.00m;

    [Display(Name = "Enable Real-time Low Stock Dashboard Alerts")]
    public bool EnableLowStockAlerts { get; set; } = true;

    [Display(Name = "Product Batch Tracking Enabled")]
    public bool BatchTrackingEnabled { get; set; } = true;

    [Display(Name = "Product Expiry Date Tracking Enabled")]
    public bool ExpiryTrackingEnabled { get; set; } = true;

    [Display(Name = "Prevent Sale of Expired Products")]
    public bool PreventExpiredProductSale { get; set; } = true;

    [Display(Name = "Product Serial Number Tracking Enabled")]
    public bool SerialNumberTrackingEnabled { get; set; } = false;

    [Display(Name = "Default Warehouse for Sales Invoicing")]
    public int? DefaultSalesWarehouseId { get; set; }

    [Display(Name = "Auto-Reserve Stock on Confirmed Sales Order")]
    public bool ReserveStockOnOrder { get; set; } = true;

    [Display(Name = "Physical Stock Verification Variance Tolerance (%)")]
    [Range(0, 100)]
    public decimal StockVerificationTolerancePercent { get; set; } = 1.00m;
}

public class PricingDiscountSettingsModel
{
    [Display(Name = "Enforce Maximum Retail Price (MRP) Cap")]
    public bool EnforceMrpCap { get; set; } = true;

    [Display(Name = "Allow Item-Level Discounts")]
    public bool AllowItemDiscounts { get; set; } = true;

    [Display(Name = "Allow Overall (Bill-Level) Discounts")]
    public bool AllowBillDiscounts { get; set; } = true;

    [Display(Name = "Max Discount % Allowed Without Manager Override")]
    [Range(0, 100)]
    public decimal MaxDiscountWithoutApproval { get; set; } = 15.00m;

    [Display(Name = "Enable Multiple Tiered Price Lists (Retail/Wholesale)")]
    public bool EnablePriceLists { get; set; } = false;

    [Display(Name = "Bill Total Rounding Rule")]
    public string RoundingMethod { get; set; } = "Normal"; // None, Normal, AlwaysUp, AlwaysDown

    [Display(Name = "Minimum Gross Profit Margin Warning (%)")]
    [Range(0, 100)]
    public decimal MinGrossProfitMarginWarn { get; set; } = 5.00m;

    [Display(Name = "Allow Selling Below Product Cost / Purchase Price")]
    public bool AllowSellBelowCost { get; set; } = false;
}

public class PaymentSettingsModel
{
    [Display(Name = "Default Invoicing Payment Mode")]
    public string DefaultPaymentMode { get; set; } = "Cash";

    [Display(Name = "Allow Split / Multiple Payment Modes on Single Bill")]
    public bool AllowSplitPayments { get; set; } = true;

    [Display(Name = "Default Customer Payment Terms")]
    public string DefaultPaymentTerms { get; set; } = "Immediate"; // Immediate, Net 15, Net 30, Net 45, Net 60

    [Display(Name = "Enable Dynamic UPI QR Code on Invoices")]
    public bool EnableUpiQrCode { get; set; } = true;

    [Display(Name = "UPI Virtual Payment Address (VPA / UPI ID)")]
    [MaxLength(100)]
    public string UpiVpaId { get; set; } = "billing@vmrqubrix";

    [Display(Name = "UPI Payee Business Name")]
    [MaxLength(100)]
    public string UpiPayeeName { get; set; } = "VMR Qubrix Enterprises";

    [Display(Name = "Display Bank Account Details on Printed Invoices")]
    public bool ShowBankDetailsOnInvoice { get; set; } = true;

    [Display(Name = "Auto-Generate Receipt Voucher Upon Full Payment")]
    public bool AutoGenerateReceiptVoucher { get; set; } = true;
}

public class CustomerSupplierSettingsModel
{
    [Display(Name = "Customer Credit Limit Enforcement")]
    public string CreditLimitEnforcement { get; set; } = "Warning Only"; // Strict Block, Warning Only, Disabled

    [Display(Name = "Default Customer Credit Limit (₹)")]
    [Range(0, 10000000)]
    public decimal DefaultCustomerCreditLimit { get; set; } = 25000.00m;

    [Display(Name = "Default Customer Credit Days")]
    [Range(0, 365)]
    public int DefaultCustomerCreditDays { get; set; } = 30;

    [Display(Name = "Require PAN for Cash Invoices Exceeding (₹)")]
    [Range(0, 10000000)]
    public decimal MandatoryPanThreshold { get; set; } = 50000.00m;

    [Display(Name = "Customer Phone Number is Mandatory on Invoices")]
    public bool RequireCustomerPhone { get; set; } = false;

    [Display(Name = "Allow Duplicate Customer Mobile Numbers")]
    public bool AllowDuplicateCustomerMobile { get; set; } = false;

    [Display(Name = "Customer Code Auto-Prefix")]
    [MaxLength(20)]
    public string CustomerCodePrefix { get; set; } = "CUST-";

    [Display(Name = "Supplier Code Auto-Prefix")]
    [MaxLength(20)]
    public string SupplierCodePrefix { get; set; } = "SUPP-";

    [Display(Name = "Enable Vendor Quality Rating & Evaluation")]
    public bool EnableSupplierRating { get; set; } = true;
}

public class InvoicePrintingSettingsModel
{
    [Display(Name = "Default Invoice Design Template")]
    public string InvoiceTemplate { get; set; } = "Standard"; // Standard, Modern, GST Tax Invoice, Thermal

    [Display(Name = "Default Paper Size")]
    public string PaperSize { get; set; } = "A4"; // A4, A5, Thermal 80mm

    [Display(Name = "Print Orientation")]
    public string PrintOrientation { get; set; } = "Portrait"; // Portrait, Landscape

    [Display(Name = "Print Company Logo on Invoices")]
    public bool PrintCompanyLogo { get; set; } = true;

    [Display(Name = "Invoice Watermark")]
    public string WatermarkType { get; set; } = "None"; // None, Paid, Draft, Original

    [Display(Name = "Number of Printed Copies")]
    public string PrintCopies { get; set; } = "1 (Original)"; // 1 (Original), 2 (Original + Duplicate), 3 (Triplicate)

    [Display(Name = "Display Terms & Conditions on Invoice")]
    public bool ShowTermsAndConditions { get; set; } = true;

    [Display(Name = "Default Terms & Conditions")]
    [MaxLength(1000)]
    public string TermsAndConditions { get; set; } = "1. Goods once sold will not be taken back.\n2. Interest @ 18% p.a. will be charged if payment not made within due date.\n3. Subject to local jurisdiction.";

    [Display(Name = "Official Invoice Header Title")]
    [MaxLength(100)]
    public string InvoiceHeaderTitle { get; set; } = "TAX INVOICE";

    [Display(Name = "Display HSN/SAC Code Column in Item Table")]
    public bool ShowHsnColumn { get; set; } = true;

    [Display(Name = "Display Customer Outstanding Balance in Footer")]
    public bool ShowCustomerBalanceInFooter { get; set; } = true;

    [Display(Name = "Authorized Signatory Declaration Label")]
    [MaxLength(100)]
    public string AuthorizedSignatoryLabel { get; set; } = "For VMR Qubrix Enterprises";

    [Display(Name = "Invoice Footer Note")]
    [MaxLength(500)]
    public string BillFooterNote { get; set; } = "Thank you for your business! Visit us again.";
}

public class NotificationSettingsModel
{
    [Display(Name = "Enable Email Dispatch Services")]
    public bool EmailEnabled { get; set; } = false;

    [Display(Name = "SMTP Server Host")]
    [MaxLength(150)]
    public string SmtpHost { get; set; } = "smtp.gmail.com";

    [Display(Name = "SMTP Server Port")]
    [Range(1, 65535)]
    public int SmtpPort { get; set; } = 587;

    [Display(Name = "SMTP Username / Email")]
    [MaxLength(150)]
    public string SmtpUsername { get; set; } = "notifications@vmrqubrix.com";

    [Display(Name = "SMTP Password")]
    [MaxLength(150)]
    public string SmtpPassword { get; set; } = "";

    [Display(Name = "Enable SSL/TLS for SMTP Transport")]
    public bool SmtpEnableSsl { get; set; } = true;

    [Display(Name = "Sender Display Name")]
    [MaxLength(100)]
    public string SenderDisplayName { get; set; } = "VMR Qubrix ERP";

    [Display(Name = "Sender Email Address")]
    [MaxLength(150)]
    [EmailAddress]
    public string SenderEmail { get; set; } = "no-reply@vmrqubrix.com";

    [Display(Name = "Send PDF Invoice to Customer via Email on Creation")]
    public bool SendInvoiceEmailToCustomer { get; set; } = false;

    [Display(Name = "Send Payment Receipt Confirmation to Customer")]
    public bool SendReceiptEmailToCustomer { get; set; } = false;

    [Display(Name = "Send Daily Business Summary Report to Admins")]
    public bool SendDailySummaryEmail { get; set; } = false;

    [Display(Name = "Admin Notification Alert Recipients (Comma separated)")]
    [MaxLength(300)]
    public string AdminNotificationEmails { get; set; } = "admin@vmrqubrix.com";

    [Display(Name = "Send Email Alert When Product Reaches Low Stock")]
    public bool LowStockEmailAlerts { get; set; } = false;

    [Display(Name = "Enable SMS / WhatsApp Gateway")]
    public bool SmsGatewayEnabled { get; set; } = false;

    [Display(Name = "SMS Provider Gateway API Key")]
    [MaxLength(150)]
    public string SmsApiKey { get; set; } = "";
}

public class SecurityApprovalSettingsModel
{
    [Display(Name = "Enforce Two-Factor Authentication (2FA)")]
    public bool TwoFactorAuthEnforced { get; set; } = false;

    [Display(Name = "Session Idle Inactivity Timeout (Minutes)")]
    [Range(5, 480)]
    public int SessionTimeoutMinutes { get; set; } = 30;

    [Display(Name = "Password Rotation Policy (Days, 0 = Never)")]
    [Range(0, 365)]
    public int PasswordExpiryDays { get; set; } = 0;

    [Display(Name = "Minimum User Password Length")]
    [Range(6, 32)]
    public int MinPasswordLength { get; set; } = 6;

    [Display(Name = "Maximum Failed Login Attempts Before Lockout")]
    [Range(3, 10)]
    public int MaxFailedLoginAttempts { get; set; } = 5;

    [Display(Name = "Account Lockout Duration (Minutes)")]
    [Range(5, 120)]
    public int AccountLockoutMinutes { get; set; } = 15;

    [Display(Name = "Require Manager Approval for High Sales Discounts")]
    public bool RequireDiscountApproval { get; set; } = true;

    [Display(Name = "Discount Approval Required Above (%)")]
    [Range(1, 100)]
    public decimal DiscountApprovalThreshold { get; set; } = 10.00m;

    [Display(Name = "Sales Invoice Deletion / Voiding Authorization")]
    public string InvoiceDeletionPermission { get; set; } = "Only Super Admin"; // Only Super Admin, Admin and Manager, Not Allowed

    [Display(Name = "Purchase Order Approval Required Above Amount (₹)")]
    [Range(0, 100000000)]
    public decimal PoApprovalThresholdAmount { get; set; } = 100000.00m;

    [Display(Name = "Require Manager Approval for Manual Stock Adjustments")]
    public bool RequireStockAdjustmentApproval { get; set; } = false;

    [Display(Name = "Audit & Log All Screen Navigation Activities")]
    public bool LogScreenNavigationActivity { get; set; } = true;
}

public class BarcodeProductSettingsModel
{
    [Display(Name = "Enable Barcode Module")]
    public bool EnableBarcodeModule { get; set; } = true;

    [Display(Name = "Default Barcode Symbology")]
    public string DefaultBarcodeFormat { get; set; } = "Code 128"; // Code 128, EAN-13, UPC-A, Code 39, QR Code

    [Display(Name = "Allow Automatic Barcode Generation")]
    public bool AutoGenerateBarcode { get; set; } = true;

    [Display(Name = "Barcode Generation Prefix")]
    [MaxLength(20)]
    public string BarcodePrefix { get; set; } = "PRD";

    [Display(Name = "Allow Multiple Barcodes Per Product")]
    public bool AllowMultipleBarcodes { get; set; } = true;

    [Display(Name = "Enable Barcode Scanning in POS")]
    public bool EnablePosBarcodeScanning { get; set; } = true;

    [Display(Name = "Enable Camera Scanning (ZXing Browser)")]
    public bool EnableCameraScanning { get; set; } = true;

    [Display(Name = "Allow Unknown Barcode Registration")]
    public bool AllowUnknownBarcodeRegistration { get; set; } = true;

    [Display(Name = "Allow Duplicate Barcodes Across Products")]
    public bool AllowDuplicateBarcodes { get; set; } = false;

    [Display(Name = "Product Code Auto-Generation Prefix")]
    [MaxLength(20)]
    public string ProductCodePrefix { get; set; } = "P-";

    [Display(Name = "Product Code Zero-Padding Digits")]
    [Range(3, 10)]
    public int ProductCodePadding { get; set; } = 5;

    [Display(Name = "Default Unit of Measurement")]
    public string DefaultUnitOfMeasure { get; set; } = "PCS";

    [Display(Name = "Require Image for Product Creation")]
    public bool RequireProductImage { get; set; } = false;

    [Display(Name = "Weighing Scale Integration Enabled")]
    public bool WeighingScaleIntegration { get; set; } = false;

    [Display(Name = "Barcode Label Print Dimensions")]
    public string BarcodeLabelSize { get; set; } = "50x25mm"; // 50x25mm, 38x25mm, 100x50mm, 40x30mm
}

public class LoyaltyRewardsSettingsModel
{
    [Display(Name = "Enable Customer Loyalty & Rewards Program")]
    public bool LoyaltyProgramEnabled { get; set; } = false;

    [Display(Name = "Points Earned Per ₹100 Spent")]
    [Range(0.1, 100)]
    public decimal PointsPerHundredSpent { get; set; } = 1.00m;

    [Display(Name = "Redemption Value Per Point (₹)")]
    [Range(0.01, 100)]
    public decimal PointRedemptionValue { get; set; } = 1.00m;

    [Display(Name = "Minimum Points Balance Required to Redeem")]
    [Range(1, 10000)]
    public int MinPointsToRedeem { get; set; } = 100;

    [Display(Name = "Maximum Bill Discount % Payable via Points")]
    [Range(1, 100)]
    public decimal MaxRedemptionDiscountPercent { get; set; } = 50.00m;

    [Display(Name = "Points Expiration Validity (Months, 0 = No Expiry)")]
    [Range(0, 60)]
    public int PointsValidityMonths { get; set; } = 12;

    [Display(Name = "Allow Earning Points on Already Discounted Items")]
    public bool EarnPointsOnDiscountedItems { get; set; } = false;

    [Display(Name = "Customer Birthday Celebration Bonus Points")]
    [Range(0, 5000)]
    public int BirthdayBonusPoints { get; set; } = 50;
}

public class ShiftCashSettingsModel
{
    [Display(Name = "Enable Cashier POS Shift & Register Management")]
    public bool PosShiftManagementEnabled { get; set; } = false;

    [Display(Name = "Mandatory Opening Cash Entry on Shift Start")]
    public bool MandatoryOpeningCashEntry { get; set; } = true;

    [Display(Name = "Cash Drawer Holding Limit Alert (₹)")]
    [Range(1000, 10000000)]
    public decimal CashDrawerLimitAlert { get; set; } = 25000.00m;

    [Display(Name = "Blind Cash Reconciliation on Shift Closing")]
    public bool BlindCashReconciliation { get; set; } = true;

    [Display(Name = "Print Detailed Shift Handover / Z-Report on Close")]
    public bool PrintShiftHandoverReport { get; set; } = true;

    [Display(Name = "Maximum Allowed Cash Variance Before Manager Signoff (₹)")]
    [Range(0, 10000)]
    public decimal MaxAllowedCashVariance { get; set; } = 100.00m;

    [Display(Name = "Auto-Generate Contra Voucher for Cash Drop on Shift Close")]
    public bool AutoContraOnShiftClose { get; set; } = false;
}

public class SystemPreferencesModel
{
    [Display(Name = "Default Application Language")]
    public string DefaultLanguage { get; set; } = "en-US (English)";

    [Display(Name = "Date Display Format")]
    public string DateFormat { get; set; } = "DD/MM/YYYY"; // DD/MM/YYYY, YYYY-MM-DD, MM/DD/YYYY

    [Display(Name = "Time Display Format")]
    public string TimeFormat { get; set; } = "12-Hour (hh:mm AM/PM)"; // 12-Hour, 24-Hour

    [Display(Name = "Default Currency Code")]
    [MaxLength(10)]
    public string CurrencyCode { get; set; } = "INR";

    [Display(Name = "Default Currency Symbol")]
    [MaxLength(10)]
    public string CurrencySymbol { get; set; } = "₹";

    [Display(Name = "Decimal Places for Currency Amounts")]
    [Range(2, 4)]
    public int CurrencyDecimalPlaces { get; set; } = 2;

    [Display(Name = "Decimal Places for Product Quantities")]
    [Range(0, 4)]
    public int QuantityDecimalPlaces { get; set; } = 2;

    [Display(Name = "Default Dashboard View Mode")]
    public string DefaultViewMode { get; set; } = "Simple Mode"; // Simple Mode, Advanced Mode

    [Display(Name = "Default Theme Appearance")]
    public string DefaultTheme { get; set; } = "Light Mode"; // Light Mode, Dark Mode, System Default

    [Display(Name = "Default Page Size in Data Tables")]
    [Range(10, 100)]
    public int DefaultPageSize { get; set; } = 25;

    [Display(Name = "Dashboard Live Statistics Auto-Refresh Interval (Seconds)")]
    [Range(15, 600)]
    public int DashboardRefreshIntervalSeconds { get; set; } = 60;
}

public class SettingsSaveResult
{
    public bool Success { get; set; }
    public bool IsConcurrencyConflict { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? NewConcurrencyStamp { get; set; }
    public int ChangedCount { get; set; }
    public Dictionary<string, string> ValidationErrors { get; set; } = new();
}

