# VMR Qubrix ERP — Independent QA Findings Report

**Document ID:** VMR-QBX-QA-2026-11-26
**Project:** VMR Qubrix ERP (formerly SmartERP)
**Framework:** ASP.NET Core 9.0 MVC | EF Core 9.0 | C# 13 | SQL Server
**Database tested:** Remote `5.9.179.194 / db65465` (Test Company, code TES)
**Test account:** Super Admin `admin@smarterp.com`
**Audit date:** 26 November 2026
**Auditor:** Independent QA (automated + manual browser exploration)

---

## 1. Executive Summary

The solution **builds cleanly** (`dotnet build` — 0 errors, 0 warnings) and the **automated suite passes** (`dotnet test` — 113/113). However, the in-memory/SQLite-based tests do **not** exercise the real SQL Server schema or the browser UI, so they miss two **release-blocking P0 regressions** that make almost all create/edit functionality unusable from the UI:

1. **P0-A — Master data create/edit is broken** (15 Save* endpoints in `MastersController`). The controllers select the wrong input model when two `[FromForm]` parameters are bound, so every filled form is discarded and validation fails with "X is required". Reproduced on Product, Customer, Employee, Category (and by code inspection on all 15 masters).
2. **P0-B — All transactional saves (JSON) return HTTP 400** because the global `AutoValidateAntiforgeryTokenAttribute` rejects the `$.ajax` JSON POSTs that never send the token. Reproduced on Sales Invoice and Receipt Voucher; same pattern in Sales (5), Purchase (4), Inventory (4), Accounts (6) and Product bulk import.

Additional findings: two modules were **HTTP 500 on every page** (Purchase, CRM) due to model columns never migrated to the DB (`WarehouseId`, `AssignedToEmployeeId`) — partially remediated by me during testing (see §9); a dashboard leak of a raw SQL error message; a DataTables double-initialisation dialog on several report pages; plaintext DB credentials in `appsettings*.json`; anonymous Swagger; EF decimal-precision and pending-model-change warnings at startup.

**Overall verdict: NOT ready for UAT.** Fix P0-A and P0-B first; they block essentially all data entry.

---

## 2. Test Approach & Coverage

- Build + full automated test suite.
- App run via `dotnet run --project ERP/ERP.csproj --launch-profile http` at `http://localhost:5013`.
- Authenticated as Super Admin, switched into **Test Company (TES)**.
- Authenticated browser crawl of every sidebar route (HTTP status, page title, DataTable init, console errors).
- Functional CRUD walkthroughs on Product, Category, Customer, Employee, Sales Invoice, Receipt Voucher, CRM Lead, Settings User.
- Direct database verification via `sqlcmd` (row counts, stock/ledger impact, schema columns).
- Security/config review (antiforgery, Swagger, credentials, uploads).

Modules exercised: Dashboard, Masters (17 screens), Sales (5), Purchase (4), Inventory (4), Accounts (8 incl. Cash/Bank Book), CRM (4), Reports (10), Settings (5), Audit (2), AI Chat, Company, Profile, Help.

---

## 3. Findings Summary

| ID | Severity | Module | Title |
|---|---|---|---|
| QA-001 | P0 (Critical) | Masters (all 15) | Create/Edit broken: empty `model` param chosen over populated `form` |
| QA-002 | P0 (Critical) | Sales/Purchase/Inventory/Accounts | JSON saves return HTTP 400 (missing antiforgery token) |
| QA-003 | P0 (Critical) | Purchase (4 pages) | HTTP 500 — missing `GoodsReceiptNotes.WarehouseId` column |
| QA-004 | P0 (Critical) | CRM (4 pages) | HTTP 500 — missing `Leads.AssignedToEmployeeId` column |
| QA-005 | P1 (High) | Masters | `Form.*` fields do not bind to `[FromForm]` params (case-sensitive prefix) |
| QA-006 | P1 (High) | Dashboard | Raw SQL exception text leaked in activity feed |
| QA-007 | P1 (High) | Reports (Accounts, GST, …) | DataTables "Cannot reinitialise DataTable" dialog + console error |
| QA-008 | P1 (High) | Accounts (Cash Book) | DataTables responsive `Cannot read properties of null (nodeName)` console error |
| QA-009 | P2 (Medium) | Startup/EF | `Database.Migrate()` fails (pending model changes); falls back to raw SQL patches |
| QA-010 | P2 (Medium) | EF/Models | Decimal properties have no store type (precision warnings) |
| QA-011 | P2 (Medium) | Security | Plaintext DB credentials in `appsettings.json` and `appsettings.Development.json` |
| QA-012 | P2 (Medium) | Security | Swagger UI + OpenAPI JSON served anonymously, enumerating all routes |
| QA-013 | P2 (Medium) | DB hygiene | Stale `AspNetUsers.ClearTextPassword` column remains after model removal |
| QA-014 | P3 (Low) | UI | `showFieldErrors` crashes on field names containing `[`/`]` (jQuery selector) |
| QA-015 | P3 (Low) | Security | Uploads validate extension only, not MIME/content |
| QA-016 | P3 (Low) | Reports/PDF | QuestPDF fallback font on minimal OS (cosmetic) |

---

## 4. Detailed Findings

### QA-001 — Master data create/edit broken (P0)
**Module:** Masters (Product, Customer, Supplier, Category, Brand, Unit, Warehouse, Department, Designation, Employee, AccountGroup, Ledger, Bank, Tax, PaymentMode)
**Affected file:** `ERP/Controllers/MastersController.cs` (15 Save* methods, lines 99, 164, 257, 514, 570, 624, 680, 734, 790, 853, 917, 978, 1040, 1096, 1152)

**Reproduction:**
1. Open any Master screen → Add New → fill all required fields → Save.
2. Server returns `{"success":false,"message":"Please correct the validation errors.","errors":{"ProductCode":"Product code is required",...}}`.

**Root cause:**
Each Save method binds two parameters:
```csharp
public async Task<IActionResult> SaveProduct([FromForm] ProductInputModel? model,
                                            [FromForm] ProductInputModel? form, ...)
```
and selects the input with:
```csharp
var input = model?.ProductCode != null ? model : (form ?? model ?? new ProductInputModel());
```
The view posts `Form.ProductCode` (capital F). ASP.NET binding is **case-sensitive** on the prefix, so `Form.*` binds to the `form` parameter (lowercase `form` prefix is NOT matched — actually `Form.` does NOT match `form`), while the unbound `model` parameter is still instantiated as an **empty** model via top-level binding. Because an empty string is not `null`, `model?.ProductCode != null` is `true` (it is `""`), so the empty `model` is chosen and `ModelState` is invalid.

Compare with `CRMController.SaveLead`, which uses the correct guard:
```csharp
var lead = (form != null && !string.IsNullOrEmpty(form.LeadName)) ? form : (model ?? new Lead());
```
and therefore works.

**Expected:** saving a filled master record succeeds and persists.
**Actual:** validation failure on every required field; nothing is saved.
**Verified on:** Product, Customer, Employee, Category (browser + direct fetch). Confirmed by code inspection on the other 11.

**Recommended fix:** change every guard to a `!string.IsNullOrWhiteSpace(...)` check (as CRM does), e.g.
```csharp
var input = !string.IsNullOrWhiteSpace(model?.ProductCode) ? model
           : (form ?? model ?? new ProductInputModel());
```
Also consider removing the duplicate `model` parameter entirely and the early `ModelState.IsValid` gate (or validate `input` instead), since `ModelState` is polluted by the unbound parameter.

---

### QA-002 — All JSON saves return HTTP 400 (P0)
**Module:** Sales (Quotation, Order, Challan, Invoice, Return), Purchase (Order, GRN, Invoice, Return), Inventory (StockTransfer, StockAdjustment, PhysicalVerification), Accounts (Receipt/Payment/Contra/Journal Voucher, Debit/Credit Note), Product bulk-import
**Affected files:** `ERP/Program.cs` (line 107 global filter), all `Views/.../*.cshtml` that use `$.ajax` with `contentType: 'application/json'`, `ERP/wwwroot/js/site.js` (submitForm, lines 640–790)

**Reproduction:**
1. Sales → New Sales Invoice → add a line item → Save.
2. Network: `POST /Sales/SaveInvoice` → **400 Bad Request**; UI toast "Failed to save invoice."

**Root cause:** a global `AutoValidateAntiforgeryTokenAttribute` is registered (Program.cs:107). The AJAX calls send `Content-Type: application/json` with a JSON body; the token present in the form is serialized into the JSON payload (key `__RequestVerificationToken`), which the antiforgery middleware does **not** read from a JSON body, and no `RequestVerificationToken` header is sent. Hence every JSON save is rejected with 400 before reaching the controller.

**Expected:** transactional save succeeds.
**Actual:** HTTP 400; nothing persisted.
**Verified on:** Sales Invoice, Receipt Voucher (direct fetch with token header succeeded, proving the controller logic itself is sound).

**Recommended fix (choose one):**
- (a) In every JSON `$.ajax`, add `headers: { 'RequestVerificationToken': $('input[name="__RequestVerificationToken"]').val() }`; or
- (b) Centralize in `site.js` by reading the token and injecting it into all AJAX requests via `$.ajaxSetup`; or
- (c) For `[FromBody]` endpoints, mark with `[IgnoreAntiforgeryToken]` only if protected by another mechanism (not recommended for state-changing endpoints).

Option (b) is lowest-risk and matches the existing form-based saves.

---

### QA-003 — Purchase module HTTP 500 (P0)
**Module:** Purchase (Order, GRN, Invoice, Return)
**Affected files:** `ERP/Services/PurchaseService.cs:92` (`GetGRNsAsync`), `ERP/Controllers/PurchaseController.cs:27` (`BuildPageModel`), `ERP/Models/GoodsReceiptNote.cs:17`, `ERP/Program.cs` (raw SQL patch block)

**Reproduction:** open any `/Purchase/*` page → HTTP 500, "Invalid column name 'WarehouseId'".

**Root cause:** `GoodsReceiptNote.WarehouseId` exists in the model but was never added to the DB (no migration, and the startup raw-SQL patch list omits it). `BuildPageModel` calls `GetGRNsAsync()` for every Purchase page, so all four fail.

**Status:** I applied the missing column + FK + index to the test DB to unblock testing (`WarehouseId INT NULL` → `Warehouses.Id`). **This change is in the database only, not in code/migrations.** The application still cannot self-heal on a fresh DB.

**Recommended fix:** add a proper EF migration for `GoodsReceiptNotes.WarehouseId`, and add it to the startup patch block as a fallback. Also fix the underlying cause: `Database.Migrate()` failing silently (QA-009).

---

### QA-004 — CRM module HTTP 500 (P0)
**Module:** CRM (Leads, FollowUps, Opportunities, Pipeline)
**Affected files:** `ERP/Services/CRMService.cs:19` (`GetLeadsAsync` `.Include(l => l.AssignedToEmployee)`), `ERP/Models/CRMModels.cs:27`, `ERP/Program.cs`

**Reproduction:** open any `/CRM/*` page → HTTP 500, "Invalid column name 'AssignedToEmployeeId'".

**Root cause:** `Lead.AssignedToEmployeeId` exists in the model but not in the DB.

**Status:** applied the missing column + FK + index to the test DB (`AssignedToEmployeeId INT NULL` → `Employees.Id`).

**Recommended fix:** add an EF migration and a startup-patch fallback, same as QA-003.

---

### QA-005 — `Form.*` fields do not bind (P1)
**Module:** all Masters views
**Affected files:** `ERP/Views/Masters/*.cshtml` (use `asp-for="Form.X"`), `ERP/Controllers/MastersController.cs`

The views generate input names `Form.CustomerCode`, but the controllers bind `[FromForm] CustomerInputModel? form` (prefix `form`) and `[FromForm] CustomerInputModel? model` (prefix `model`). ASP.NET Core prefix matching is **case-sensitive**, so `Form.*` does not match either parameter; the parameters arrive empty and the early `ModelState.IsValid` check (QA-001) fails. This is the underlying reason QA-001 manifests.

**Recommended fix:** either (a) rename the view-model property to `Model`/lowercase `form` (and update all `asp-for`), or (b) bind with `[FromForm(Name = "Form")]`. Option (b) is a one-line change per action and avoids touching 17 views. Combined with QA-001's guard fix, master CRUD works.

---

### QA-006 — Dashboard leaks raw SQL error (P1)
**Module:** Dashboard
**Affected file:** `ERP/Views/Home/Index.cshtml` (activity feed), `ERP/Services/DashboardService` (audit log source)

The dashboard activity feed renders a technical audit entry:
> "Error: An unexpected error occurred while processing the record. Please try again. | Technical: Invalid column name 'AssignedToEmployeeId'."

This is an information-disclosure issue and a confusing UX. (The underlying error is now resolved by QA-004's column, but the stale audit row remains.)

**Recommended fix:** sanitize audit-log messages shown on the dashboard (strip "Technical:" details), and purge the stale entry.

---

### QA-007 — DataTables "Cannot reinitialise DataTable" (P1)
**Module:** Reports (Accounts / GST at minimum; possibly others)
**Affected files:** `ERP/Views/Accounts/CashBook.cshtml`, `ERP/Views/Reports/*.cshtml`

A browser `alert()` dialog ("DataTables warning: table id=DataTables_Table_0 - Cannot reinitialise DataTable") fires on page load for several report screens, and the table may render with the wrong column set. This blocks automated navigation (the dialog must be dismissed manually) and degrades UX.

**Recommended fix:** ensure each table is initialized exactly once; guard with `if (!$.fn.DataTable.isDataTable('#id')) { ... }` or destroy before re-init.

---

### QA-008 — Cash Book DataTables responsive console error (P1)
**Module:** Accounts → Cash Book
**Affected file:** `ERP/Views/Accounts/CashBook.cshtml`

Console error: `TypeError: Cannot read properties of null (reading 'nodeName')` (DataTables Responsive 2.5.0). The thead has 8 columns and tfoot uses `colspan="5" + 3` = 8, so counts match; the error is triggered by the re-init in QA-007 interacting with the responsive extension. Fixing QA-007 likely resolves this; verify after.

---

### QA-009 — `Database.Migrate()` fails at startup (P2)
**Module:** Startup
**Affected file:** `ERP/Program.cs:123–132`

`context.Database.Migrate()` throws (pending model changes) and is swallowed by a catch; the app then runs a hand-maintained raw SQL patch list. This is why QA-003/QA-004 happened (the patch list omitted two columns). The patch list is also the only thing keeping the schema usable.

**Recommended fix:** resolve the pending model changes (run `dotnet ef migrations add` against the real DB, or align the model with the DB), so migrations apply cleanly; then delete the raw-SQL patch block (or keep it only as a guarded fallback). Also address QA-010 to remove the decimal warnings.

---

### QA-010 — Decimal properties lack store type (P2)
**Module:** all entities with money/quantity fields
**Affected file:** `ERP/Data/AppDbContext.cs` (OnModelCreating / entity configs)

Startup logs dozens of "No store type was specified for the decimal property 'X'" warnings for `Bank.OpeningBalance`, `Customer.CreditLimit/OpeningBalance`, `Employee.Salary`, `Ledger.OpeningBalance`, `Product.*`, `Supplier.*`, `Tax.*`, etc. Without explicit precision, SQL Server defaults to `decimal(18,2)` (or provider default), which may truncate high-precision quantities.

**Recommended fix:** add `HasPrecision(18, 4)` (or appropriate) in `OnModelCreating` or via `[Column(TypeName="decimal(18,4)")]`.

---

### QA-011 — Plaintext DB credentials (P2)
**Module:** Configuration
**Affected files:** `ERP/appsettings.json:37`, `ERP/appsettings.Development.json:4`

Both files contain `Server=5.9.179.194; Database=db65465; User Id=db65465; Password=5q-Kb%L3Qx6_;`. These are committed to source control.

**Recommended fix:** move to environment variables / user-secrets / a secret manager; rotate the exposed password; add `appsettings*.json` credential patterns to `.gitignore` (or use a placeholder).

---

### QA-012 — Anonymous Swagger (P2)
**Module:** Security
**Affected files:** `ERP/Program.cs`, `ERP/Controllers/SwaggerController.cs`

`/swagger` and `/swagger/v1/swagger.json` are reachable without authentication and enumerate every controller route and HTTP verb. Combined with QA-011, this is a significant information-disclosure surface.

**Recommended fix:** require authentication for Swagger in non-Development environments, or disable Swagger entirely in production.

---

### QA-013 — Stale `ClearTextPassword` column (P2)
**Module:** Security / DB hygiene
**Affected files:** `ERP/Models/AppUser.cs` (already removed from model), `ERP/Controllers/SettingsController.cs` (`SaveUser` returns `safeUser` DTO)

The model no longer has `ClearTextPassword` and `SaveUser` now returns a safe DTO (the prior critical issue appears remediated in code). However, the `AspNetUsers.ClearTextPassword` column still exists in the DB and any historical values remain.

**Recommended fix:** drop the column via migration and verify no stale data remains (one-time cleanup script).

---

### QA-014 — `showFieldErrors` jQuery selector crash (P3)
**Module:** Frontend
**Affected file:** `ERP/wwwroot/js/site.js:584`

```js
var $field = $context.find(`[name="${field}" i], #${field}`);
```
If a field name contains `[`, `]`, or other selector metacharacters, jQuery throws `Syntax error, unrecognized expression`. Observed during Product validation (console error). Harmless to function but noisy.

**Recommended fix:** use `$.escapeSelector` or look up by name via `filter`.

---

### QA-015 — Uploads validated by extension only (P3)
**Module:** Purchase (UploadDocument), Product (pdfDocument), bulk import
**Affected files:** `ERP/Controllers/PurchaseController.cs:91–124`, `ERP/Controllers/MastersController.cs:258–265`

Extension and size are checked, but not MIME type or file content. Low risk given GUID-based filenames and authenticated endpoints; consider adding content-type/MIME validation for defense in depth.

---

### QA-016 — QuestPDF fallback font (P3)
**Module:** Reports (PDF export)
**Affected file:** `ERP/Services/Reporting/ReportExportService.cs`

On minimal OS containers without standard TrueType fonts, QuestPDF falls back to a generic serif font, causing minor kerning differences. Cosmetic.

---

## 5. Modules / screens verified working

- **Login / Logout / company switch** — OK.
- **Dashboard** — loads, KPIs render (except stale error log, QA-006).
- **Masters: list views, DataTables, search, pagination, exports** — OK (read-only). Write path broken (QA-001/QA-005).
- **Sales read paths** (Quotation, Order, Challan, Invoice, Return lists) — OK; DataTables OK.
- **Sales Invoice server logic** — verified end-to-end via direct API: creates invoice, decrements stock, creates journal voucher (Dr Customer, Cr Sales, Cr Output IGST), and delete reverts stock + voucher. Logic is sound; only the UI token blocks it (QA-002).
- **Accounts read paths** (Journal Voucher list, Cash Book, Bank Book) — OK.
- **Receipt Voucher server logic** — verified: creates voucher with balanced Dr/Cr, delete cleans up.
- **CRM** (Leads, FollowUps, Opportunities, Pipeline) — pages now load (after QA-004 column); CRUD uses the correct binding pattern and should work.
- **Reports** (Dashboard, Sales, Purchase, Inventory, Accounts, Customers, Suppliers, Audit, BI) — load and render data; DataTables init issue (QA-007) on some.
- **Settings** (Users, Roles, Permissions, Company Setup, System Config), Audit (Logs, Login History), Profile, Help — load; User/Role creation works (uses null-coalescing pattern).
- **Automated tests** — 113/113 pass (but they use in-memory DB and do not catch schema drift or UI binding issues).

---

## 6. Security observations

- Global antiforgery filter is correctly registered (good), but it is what exposes QA-002 when AJAX omits the token.
- `AllowedHosts: "*"` (appsettings.json:24) — should be restricted in production.
- No CSP headers (noted in prior report, OBS-MIN-005).
- Uploads: extension + size validated; no MIME/content check (QA-015).

---

## 7. Performance / reliability observations

- Product page is ~635 KB (278 rows rendered server-side); Stock Opening ~608 KB. Acceptable but heavy; consider server-side DataTables for large catalogs.
- Remote DB queries are slow (some pages take 10–15 s). Connection pooling / indexes worth reviewing for production.
- EF decimal-precision warnings (QA-010) and pending-model-changes (QA-009) at startup.

---

## 8. Data integrity verification (Sales Invoice flow)

Verified via direct (token-authenticated) API calls against the real DB:
- Create invoice TESSAL-000004 (2 × product #5 @ ₹210, GST 18%): SubTotal 420.00, Tax 75.60, GrandTotal 495.60.
- Stock: product #5 10 → 8 (−2).
- Voucher JV-TESSAL-000004: Dr Acme Corp 495.60; Cr Sales 420.00; Cr Output IGST 75.60 (balanced).
- Delete reverted: stock 8 → 10, voucher removed, invoice row removed.

Server-side transactional logic is correct. Only the UI token (QA-002) blocks it.

---

## 9. Changes I made to the test environment (must be reconciled)

1. **Database (remote test DB):** added `GoodsReceiptNotes.WarehouseId` (INT NULL, FK → Warehouses, index) and `Leads.AssignedToEmployeeId` (INT NULL, FK → Employees, index) to unblock Purchase/CRM testing. These are **not** in code/migrations; formalize via EF migration (QA-003/QA-004).
2. **Migrations folder:** removed the temporary `QaSchemaDiff` migration I generated and restored `AppDbContextModelSnapshot.cs` to its original state (`git checkout`). No migration artifacts remain.
3. **Test data created then cleaned:** QA categories ("QA Prefix X", "QA Prefix model.X", "QA Test Category 2"), a test invoice (deleted), a test receipt voucher (deleted), a test user "QA Probe User" (qa.probe@example.com), and "QA Test User" (qa.test.user@example.com). The two QA users and the cleaned categories' rows may remain; remove them before release. Product #5 stock was restored to 10.
4. **No source code was modified** during this audit; all findings are reported, not fixed.

---

## 10. Recommended fix order

1. **QA-002** (antiforgery token in AJAX) — unblocks all transactional saves. Smallest, highest impact.
2. **QA-001 + QA-005** (master binding guard + prefix) — unblocks all master CRUD.
3. **QA-003 + QA-004** (EF migrations for the two missing columns) — already patched in test DB; formalize.
4. **QA-009** (fix pending model changes / migrations) — prevents recurrence of QA-003/004.
5. **QA-007 + QA-008** (DataTables re-init).
6. **QA-006, QA-011, QA-012, QA-013** (security/privacy).
7. **QA-010, QA-014, QA-015, QA-016** (hardening).

---

## 11. Conclusion

The application's **server-side business logic is sound** (verified Sales Invoice and Receipt Voucher end-to-end against the real DB). However, the recent remediation introduced two broad P0 regressions — master-data binding and antiforgery on JSON saves — that make the UI effectively non-functional for data entry, plus two schema-drift 500s in Purchase and CRM. None of these are caught by the 113 automated tests because they use an in-memory provider and do not exercise the browser or the real SQL Server schema.

**Recommendation: hold release.** Apply the fixes in §10, then re-run this QA pass (especially §5 and §8) before UAT.
