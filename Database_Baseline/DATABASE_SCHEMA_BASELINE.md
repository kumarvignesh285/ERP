# Database Baseline Schema Snapshot
**Database:** db65465
**Host:** 5.9.179.194
**Engine:** Microsoft SQL Server 2025 Express Edition
**Snapshot Timestamp:** 2026-11-23 10:59:56
**Remote Verified Backup:** D:\Services\MSSQL\Backup\db65465_baseline_20261123.bak

## Table Inventory & Record Counts
| Table Name | Record Count |
|:---|---:|
| __EFMigrationsHistory | 17 |
| AccountGroups | 10 |
| AdminRoles | 3 |
| AdminUsers | 1 |
| AspNetRoleClaims | 0 |
| AspNetRoles | 13 |
| AspNetUserClaims | 0 |
| AspNetUserLogins | 0 |
| AspNetUserRoles | 9 |
| AspNetUsers | 7 |
| AspNetUserTokens | 0 |
| AuditLogs | 114 |
| Banks | 1 |
| BlogCategories | 3 |
| BlogPosts | 3 |
| Brands | 47 |
| Categories | 2 |
| Companies | 2 |
| ContactEnquiries | 0 |
| Customers | 3 |
| DeliveryChallanItems | 0 |
| DeliveryChallans | 0 |
| DemoRequests | 0 |
| DemoVideos | 3 |
| EmailHistories | 11 |
| Employees | 1 |
| FAQs | 6 |
| FollowUps | 1 |
| GoodsReceiptNoteItems | 0 |
| GoodsReceiptNotes | 0 |
| Industries | 6 |
| JobApplications | 21 |
| Leads | 1 |
| Ledgers | 8 |
| LoginHistories | 81 |
| MediaFiles | 0 |
| ModuleFeatures | 21 |
| ModuleImages | 0 |
| NavigationMenus | 8 |
| Notifications | 0 |
| Opportunities | 0 |
| PaymentModes | 5 |
| PhysicalStockVerificationItems | 0 |
| PhysicalStockVerifications | 0 |
| PricingFeatures | 21 |
| PricingPlans | 3 |
| ProductMasterFieldSettings | 12 |
| Products | 278 |
| PurchaseInvoiceItems | 0 |
| PurchaseInvoices | 0 |
| PurchaseOrderItems | 0 |
| PurchaseOrders | 0 |
| PurchaseReturnItems | 0 |
| PurchaseReturns | 0 |
| Resumes | 3 |
| SalesInvoiceItems | 0 |
| SalesInvoices | 3 |
| SalesOrderItems | 0 |
| SalesOrders | 1 |
| SalesPayments | 0 |
| SalesQuotationItems | 0 |
| SalesQuotations | 1 |
| SalesReturnItems | 0 |
| SalesReturns | 0 |
| ScreenPermissions | 282 |
| SeoMetadata | 3 |
| StockAdjustmentItems | 0 |
| StockAdjustments | 0 |
| StockTransactions | 1 |
| StockTransferItems | 0 |
| StockTransfers | 0 |
| Suppliers | 1 |
| Taxes | 5 |
| Testimonials | 3 |
| Units | 3 |
| UserActivityLogs | 15 |
| UserSettings | 1 |
| VoucherItems | 6 |
| Vouchers | 3 |
| Warehouses | 2 |
| WebsiteModules | 8 |
| WebsitePages | 0 |
| WebsiteSettings | 15 |
| WhatsAppMessageLogs | 0 |

## Applied EF Core Migrations
| Migration ID | Product Version |
|:---|:---|
| 20260617144756_InitialCreate | 9.0.0 |
| 20260702134521_AddDocumentPathToProductAndPO | 9.0.0 |
| 20260705135958_AddScreenPermissions | 9.0.0 |
| 20260705142954_AddClearTextPasswordToAppUser | 9.0.0 |
| 20260705144431_ChangeScreenPermissionToUserBased | 9.0.0 |
| 20260712061709_AddWithGSTToTransactions | 9.0.0 |
| 20260826131110_UpdateMonsterASP | 9.0.0 |
| 20260827104616__v11New | 9.0.0 |
| 20260828121045_AddWhatsAppIntegration | 9.0.0 |
| 20260830170828_MultiCompanyFoundation | 9.0.0 |
| 20260830172008_AddCompanyBusinessTypeAndAlternatePhone | 9.0.0 |
| 20260830175510_AddLoginHistoryAndUserActivityLog | 9.0.0 |
| 20260830180900_AddCompanyCurrencyAndFinancialYear | 9.0.0 |
| 20260830191941_AddAuditLogsAndIndexes | 9.0.0 |
| 20261004171716_InitialCreate | 8.0.10 |
| 20261005081503_ExpandJobApplicationLimits | 8.0.10 |
| 20261121104230_InitialWebsiteDb | 9.0.0 |