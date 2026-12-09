using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ERP.Data;
using ERP.Interfaces;
using ERP.Models;
using ERP.ViewModels;

namespace ERP.Services;

public class SettingsService : ISettingsService
{
    private readonly AppDbContext _context;
    private readonly ILogger<SettingsService> _logger;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> DocNumberLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim SystemInitLock = new(1, 1);
    private static readonly HashSet<string> SensitiveSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "SmtpPassword",
        "SmsApiKey"
    };

    public SettingsService(AppDbContext context, ILogger<SettingsService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task EnsureSystemSettingsInitializedAsync()
    {
        await SystemInitLock.WaitAsync();
        try
        {
            var existingKeys = await _context.SystemSettings
                .IgnoreQueryFilters()
                .Select(ss => ss.SettingKey)
                .ToHashSetAsync();

            var defaults = GetDefaultSettingsDefinitions();
            var toAdd = new List<SystemSetting>();

            foreach (var def in defaults)
            {
                if (!existingKeys.Contains(def.SettingKey))
                {
                    toAdd.Add(new SystemSetting
                    {
                        Category = def.Category,
                        SettingKey = def.SettingKey,
                        SettingValue = def.DefaultValue,
                        DataType = def.DataType,
                        DefaultValue = def.DefaultValue,
                        Description = def.Description,
                        IsAdvanced = def.IsAdvanced,
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = "System Initialization",
                        IsActive = true
                    });
                }
            }

            if (toAdd.Count > 0)
            {
                _context.SystemSettings.AddRange(toAdd);
                await _context.SaveChangesAsync();
            }
        }
        finally
        {
            SystemInitLock.Release();
        }
    }

    public async Task EnsureDefaultSettingsForCompanyAsync(int companyId)
    {
        await EnsureSystemSettingsInitializedAsync();

        var company = await _context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId);
        if (company == null) return;

        // Ensure at least one default branch exists for company
        var hasBranch = await _context.Branches.IgnoreQueryFilters().AnyAsync(b => b.CompanyId == companyId);
        if (!hasBranch)
        {
            var defaultWarehouse = await _context.Warehouses.IgnoreQueryFilters().FirstOrDefaultAsync(w => w.CompanyId == companyId);
            var mainBranch = new Branch
            {
                CompanyId = companyId,
                BranchCode = $"{company.CompanyCode}-HQ",
                BranchName = $"{company.CompanyName} - Main Branch",
                City = company.City,
                State = company.State,
                Phone = company.Phone,
                Email = company.Email,
                Address = company.Address,
                WarehouseId = defaultWarehouse?.Id,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "System Provisioning"
            };
            _context.Branches.Add(mainBranch);
            await _context.SaveChangesAsync();
        }

        // Load SystemSettings so new companies inherit administrator-configured system defaults
        var systemDefaults = await _context.SystemSettings
            .IgnoreQueryFilters()
            .ToDictionaryAsync(s => s.SettingKey, s => s.SettingValue ?? s.DefaultValue ?? "");

        // Check existing company settings keys — NEVER overwrite existing settings
        var existingKeys = await _context.CompanySettings
            .IgnoreQueryFilters()
            .Where(cs => cs.CompanyId == companyId)
            .Select(cs => cs.SettingKey)
            .ToHashSetAsync();

        var defaults = GetDefaultSettingsDefinitions();
        var toAdd = new List<CompanySetting>();

        foreach (var def in defaults)
        {
            if (!existingKeys.Contains(def.SettingKey))
            {
                var initialVal = systemDefaults.TryGetValue(def.SettingKey, out var sysVal) && !string.IsNullOrEmpty(sysVal)
                    ? sysVal
                    : def.DefaultValue;

                // Preserve existing Company table settings on initial migration
                initialVal = def.SettingKey switch
                {
                    "SalesInvoicePrefix" when !string.IsNullOrWhiteSpace(company.SalesBillPrefix) => company.SalesBillPrefix,
                    "SalesInvoiceNextNumber" when company.SalesBillNextNumber > 0 => company.SalesBillNextNumber.ToString(),
                    "PurchaseInvoicePrefix" when !string.IsNullOrWhiteSpace(company.PurchaseBillPrefix) => company.PurchaseBillPrefix,
                    "PurchaseInvoiceNextNumber" when company.PurchaseBillNextNumber > 0 => company.PurchaseBillNextNumber.ToString(),
                    "CurrencyCode" when !string.IsNullOrWhiteSpace(company.Currency) => company.Currency,
                    "BillFooterNote" when !string.IsNullOrWhiteSpace(company.BillFooterNote) => company.BillFooterNote,
                    "InvoiceHeaderTitle" when !string.IsNullOrWhiteSpace(company.BillType) => company.BillType.ToUpperInvariant(),
                    "UpiPayeeName" when !string.IsNullOrWhiteSpace(company.CompanyName) => company.CompanyName,
                    "AuthorizedSignatoryLabel" when !string.IsNullOrWhiteSpace(company.CompanyName) => $"For {company.CompanyName}",
                    "SenderEmail" when !string.IsNullOrWhiteSpace(company.Email) => company.Email,
                    "AdminNotificationEmails" when !string.IsNullOrWhiteSpace(company.Email) => company.Email,
                    _ => initialVal
                };

                toAdd.Add(new CompanySetting
                {
                    CompanyId = companyId,
                    Category = def.Category,
                    SettingKey = def.SettingKey,
                    SettingValue = initialVal,
                    DataType = def.DataType,
                    DefaultValue = def.DefaultValue,
                    Description = def.Description,
                    IsAdvanced = def.IsAdvanced,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = "System Provisioning",
                    IsActive = true
                });
            }
        }

        if (toAdd.Count > 0)
        {
            _context.CompanySettings.AddRange(toAdd);
            await _context.SaveChangesAsync();
        }
    }

    public async Task<MasterSettingsViewModel> GetMasterSettingsAsync(int companyId, int? branchId = null, string scopeMode = "Company")
    {
        await EnsureSystemSettingsInitializedAsync();

        var normalizedScope = NormalizeScopeMode(scopeMode, branchId);

        if (normalizedScope != "System")
        {
            await EnsureDefaultSettingsForCompanyAsync(companyId);
        }

        var company = await _context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId)
                      ?? new Company { Id = companyId, CompanyName = "System Defaults", CompanyCode = "SYS" };

        var vm = new MasterSettingsViewModel
        {
            CompanyId = companyId,
            CompanyName = normalizedScope == "System" ? "Global System Defaults" : company.CompanyName,
            CompanyCode = normalizedScope == "System" ? "SYSTEM" : company.CompanyCode,
            SelectedBranchId = normalizedScope == "Branch" ? branchId : null,
            ScopeMode = normalizedScope,
            ActiveCompanyProfile = normalizedScope == "System" ? null : company,
            AvailableCompanies = await _context.Companies.IgnoreQueryFilters().Where(c => c.IsActive).OrderBy(c => c.CompanyName).ToListAsync(),
            AvailableBranches = normalizedScope == "System" ? new List<Branch>() : await _context.Branches.IgnoreQueryFilters().Where(b => b.CompanyId == companyId && b.IsActive).OrderBy(b => b.BranchName).ToListAsync(),
            AvailableWarehouses = normalizedScope == "System" ? new List<Warehouse>() : await _context.Warehouses.IgnoreQueryFilters().Where(w => w.CompanyId == companyId && w.IsActive).OrderBy(w => w.WarehouseName).ToListAsync(),
            AvailableTaxes = normalizedScope == "System" ? new List<Tax>() : await _context.Taxes.IgnoreQueryFilters().Where(t => t.CompanyId == companyId && t.IsActive).OrderBy(t => t.TaxPercentage).ToListAsync(),
            AvailablePaymentModes = normalizedScope == "System" ? new List<PaymentMode>() : await _context.PaymentModes.IgnoreQueryFilters().Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.ModeName).ToListAsync(),
            AvailableUnits = normalizedScope == "System" ? new List<Unit>() : await _context.Units.IgnoreQueryFilters().Where(u => u.CompanyId == companyId && u.IsActive).OrderBy(u => u.UnitName).ToListAsync(),
            RecentAuditCount = await _context.SettingsAuditLogs.IgnoreQueryFilters()
                .CountAsync(l => normalizedScope == "System" ? l.Scope == "System" : l.CompanyId == companyId)
        };

        var systemSettings = await _context.SystemSettings
            .IgnoreQueryFilters()
            .ToDictionaryAsync(ss => ss.SettingKey, ss => ss.SettingValue ?? "");

        Dictionary<string, string> compSettings = new();
        Dictionary<string, string> branchSettings = new();

        if (normalizedScope != "System")
        {
            compSettings = await _context.CompanySettings
                .IgnoreQueryFilters()
                .Where(cs => cs.CompanyId == companyId)
                .ToDictionaryAsync(cs => cs.SettingKey, cs => cs.SettingValue ?? "");

            vm.ParentCompanyValues = new Dictionary<string, string>(compSettings, StringComparer.OrdinalIgnoreCase);

            if (normalizedScope == "Branch" && branchId.HasValue && branchId.Value > 0)
            {
                branchSettings = await _context.BranchSettings
                    .IgnoreQueryFilters()
                    .Where(bs => bs.CompanyId == companyId && bs.BranchId == branchId.Value)
                    .ToDictionaryAsync(bs => bs.SettingKey, bs => bs.SettingValue ?? "");

                vm.OverriddenKeys = new HashSet<string>(branchSettings.Keys, StringComparer.OrdinalIgnoreCase);
            }
        }

        string ResolveValue(string key, string fallback)
        {
            if (normalizedScope == "System")
            {
                return systemSettings.TryGetValue(key, out var sVal) ? sVal : fallback;
            }
            if (normalizedScope == "Branch" && branchSettings.TryGetValue(key, out var bVal))
            {
                return bVal;
            }
            if (compSettings.TryGetValue(key, out var cVal))
            {
                return cVal;
            }
            if (systemSettings.TryGetValue(key, out var sysFallback))
            {
                return sysFallback;
            }
            return fallback;
        }

        PopulateCategoryModels(vm, ResolveValue, company, normalizedScope == "System");

        // Never leak secrets to raw HTML fields; flag whether they exist
        var savedSmtpPwd = ResolveValue("SmtpPassword", "");
        var savedSmsKey = ResolveValue("SmsApiKey", "");
        vm.HasSavedSmtpPassword = !string.IsNullOrEmpty(savedSmtpPwd);
        vm.HasSavedSmsApiKey = !string.IsNullOrEmpty(savedSmsKey);

        vm.ConcurrencyStamp = await ComputeConcurrencyStampAsync(companyId, vm.SelectedBranchId, normalizedScope);
        return vm;
    }

    public async Task<bool> SaveMasterSettingsAsync(MasterSettingsViewModel model, string userId, string userName, string? ipAddress, string? userAgent)
    {
        var result = await SaveMasterSettingsWithValidationAsync(model, userId, userName, ipAddress, userAgent);
        if (!result.Success)
        {
            if (result.IsConcurrencyConflict)
            {
                throw new DbUpdateConcurrencyException(result.Message);
            }
            throw new InvalidOperationException(result.Message);
        }
        return true;
    }

    public async Task<SettingsSaveResult> SaveMasterSettingsWithValidationAsync(MasterSettingsViewModel model, string userId, string userName, string? ipAddress, string? userAgent)
    {
        var validationErrors = ValidateMasterSettings(model);
        if (validationErrors.Count > 0)
        {
            return new SettingsSaveResult
            {
                Success = false,
                Message = string.Join(" ", validationErrors.Values.Take(3)),
                ValidationErrors = validationErrors
            };
        }

        var scopeMode = NormalizeScopeMode(model.ScopeMode, model.SelectedBranchId);
        var companyId = model.CompanyId;
        var branchId = scopeMode == "Branch" ? model.SelectedBranchId : null;

        // Optimistic concurrency guard: never silently overwrite changes made by another user
        if (!string.IsNullOrEmpty(model.ConcurrencyStamp) && !model.ForceOverwrite)
        {
            var currentStamp = await ComputeConcurrencyStampAsync(companyId, branchId, scopeMode);
            if (!string.Equals(model.ConcurrencyStamp, currentStamp, StringComparison.Ordinal))
            {
                return new SettingsSaveResult
                {
                    Success = false,
                    IsConcurrencyConflict = true,
                    Message = "These settings were modified by another administrator after you loaded this page. Reload to view their changes, or confirm overwrite to save yours."
                };
            }
        }

        var categoryMap = ExtractSettingValues(model);
        var auditLogs = new List<SettingsAuditLog>();
        var defaultsByKey = GetDefaultSettingsDefinitions().ToDictionary(d => d.SettingKey);

        if (scopeMode == "System")
        {
            var existingSysSettings = await _context.SystemSettings
                .IgnoreQueryFilters()
                .ToDictionaryAsync(ss => ss.SettingKey);

            // Preserve secrets when not explicitly updated or cleared
            PreserveOrClearSecrets(categoryMap, model, k => existingSysSettings.TryGetValue(k, out var s) ? s.SettingValue : null);

            foreach (var (category, settings) in categoryMap)
            {
                foreach (var (key, val) in settings)
                {
                    if (existingSysSettings.TryGetValue(key, out var existing))
                    {
                        if (!SettingValuesEqual(existing.SettingValue, val))
                        {
                            auditLogs.Add(CreateAuditEntry(null, null, "System", category, key, existing.SettingValue, val, userId, userName, ipAddress, userAgent, "Updated"));
                            existing.SettingValue = val;
                            existing.UpdatedAt = DateTime.UtcNow;
                            existing.UpdatedBy = userName;
                        }
                    }
                    else
                    {
                        defaultsByKey.TryGetValue(key, out var def);
                        _context.SystemSettings.Add(new SystemSetting
                        {
                            Category = category,
                            SettingKey = key,
                            SettingValue = val,
                            DataType = def?.DataType ?? "String",
                            DefaultValue = def?.DefaultValue ?? val,
                            Description = def?.Description,
                            IsAdvanced = def?.IsAdvanced ?? false,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = userName,
                            IsActive = true
                        });
                        auditLogs.Add(CreateAuditEntry(null, null, "System", category, key, null, val, userId, userName, ipAddress, userAgent, "Created"));
                    }
                }
            }
        }
        else if (scopeMode == "Branch" && branchId.HasValue && branchId.Value > 0)
        {
            await EnsureDefaultSettingsForCompanyAsync(companyId);

            var companyValues = await _context.CompanySettings
                .IgnoreQueryFilters()
                .Where(cs => cs.CompanyId == companyId)
                .ToDictionaryAsync(cs => cs.SettingKey, cs => cs.SettingValue ?? "");

            var existingBranchSettings = await _context.BranchSettings
                .IgnoreQueryFilters()
                .Where(bs => bs.CompanyId == companyId && bs.BranchId == branchId.Value)
                .ToDictionaryAsync(bs => bs.SettingKey);

            PreserveOrClearSecrets(categoryMap, model, k =>
                existingBranchSettings.TryGetValue(k, out var b) ? b.SettingValue :
                companyValues.TryGetValue(k, out var c) ? c : null);

            foreach (var (category, settings) in categoryMap)
            {
                foreach (var (key, val) in settings)
                {
                    var companyVal = companyValues.TryGetValue(key, out var cv) ? cv : "";
                    var matchesCompanyDefault = SettingValuesEqual(val, companyVal);

                    if (existingBranchSettings.TryGetValue(key, out var existingOverride))
                    {
                        if (matchesCompanyDefault)
                        {
                            // Remove redundant override row to avoid duplicate configuration records
                            auditLogs.Add(CreateAuditEntry(companyId, branchId, "Branch", category, key, existingOverride.SettingValue, companyVal, userId, userName, ipAddress, userAgent, "RevertedToCompanyDefault"));
                            _context.BranchSettings.Remove(existingOverride);
                        }
                        else if (!SettingValuesEqual(existingOverride.SettingValue, val))
                        {
                            auditLogs.Add(CreateAuditEntry(companyId, branchId, "Branch", category, key, existingOverride.SettingValue, val, userId, userName, ipAddress, userAgent, "Updated"));
                            existingOverride.SettingValue = val;
                            existingOverride.UpdatedAt = DateTime.UtcNow;
                            existingOverride.UpdatedBy = userName;
                        }
                    }
                    else if (!matchesCompanyDefault)
                    {
                        // Store ONLY actual overrides that differ from Company default
                        _context.BranchSettings.Add(new BranchSetting
                        {
                            CompanyId = companyId,
                            BranchId = branchId.Value,
                            Category = category,
                            SettingKey = key,
                            SettingValue = val,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = userName,
                            IsActive = true
                        });
                        auditLogs.Add(CreateAuditEntry(companyId, branchId, "Branch", category, key, companyVal, val, userId, userName, ipAddress, userAgent, "Created"));
                    }
                }
            }
        }
        else
        {
            await EnsureDefaultSettingsForCompanyAsync(companyId);

            var existingCompSettings = await _context.CompanySettings
                .IgnoreQueryFilters()
                .Where(cs => cs.CompanyId == companyId)
                .ToDictionaryAsync(cs => cs.SettingKey);

            PreserveOrClearSecrets(categoryMap, model, k => existingCompSettings.TryGetValue(k, out var c) ? c.SettingValue : null);

            foreach (var (category, settings) in categoryMap)
            {
                foreach (var (key, val) in settings)
                {
                    if (existingCompSettings.TryGetValue(key, out var existing))
                    {
                        if (!SettingValuesEqual(existing.SettingValue, val))
                        {
                            auditLogs.Add(CreateAuditEntry(companyId, null, "Company", category, key, existing.SettingValue, val, userId, userName, ipAddress, userAgent, "Updated"));
                            existing.SettingValue = val;
                            existing.UpdatedAt = DateTime.UtcNow;
                            existing.UpdatedBy = userName;
                        }
                    }
                    else
                    {
                        defaultsByKey.TryGetValue(key, out var def);
                        _context.CompanySettings.Add(new CompanySetting
                        {
                            CompanyId = companyId,
                            Category = category,
                            SettingKey = key,
                            SettingValue = val,
                            DataType = def?.DataType ?? "String",
                            DefaultValue = def?.DefaultValue ?? val,
                            Description = def?.Description,
                            IsAdvanced = def?.IsAdvanced ?? false,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = userName,
                            IsActive = true
                        });
                        auditLogs.Add(CreateAuditEntry(companyId, null, "Company", category, key, null, val, userId, userName, ipAddress, userAgent, "Created"));
                    }
                }
            }

            // Sync with existing Company table columns to maintain 100% backward compatibility
            var company = await _context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId);
            if (company != null)
            {
                if (!string.IsNullOrWhiteSpace(model.DocumentNumbering.SalesInvoicePrefix))
                    company.SalesBillPrefix = model.DocumentNumbering.SalesInvoicePrefix.Trim();
                if (model.DocumentNumbering.SalesInvoiceNextNumber > 0)
                    company.SalesBillNextNumber = model.DocumentNumbering.SalesInvoiceNextNumber;
                if (!string.IsNullOrWhiteSpace(model.DocumentNumbering.PurchaseInvoicePrefix))
                    company.PurchaseBillPrefix = model.DocumentNumbering.PurchaseInvoicePrefix.Trim();
                if (model.DocumentNumbering.PurchaseInvoiceNextNumber > 0)
                    company.PurchaseBillNextNumber = model.DocumentNumbering.PurchaseInvoiceNextNumber;
                if (!string.IsNullOrWhiteSpace(model.InvoicePrinting.BillFooterNote))
                    company.BillFooterNote = NormalizeLineEndings(model.InvoicePrinting.BillFooterNote);
                if (!string.IsNullOrWhiteSpace(model.InvoicePrinting.InvoiceHeaderTitle))
                    company.BillType = model.InvoicePrinting.InvoiceHeaderTitle;
                if (!string.IsNullOrWhiteSpace(model.SystemPreferences.CurrencyCode))
                    company.Currency = model.SystemPreferences.CurrencyCode.Trim();
                company.UpdatedAt = DateTime.UtcNow;
                company.UpdatedBy = userName;
            }
        }

        if (auditLogs.Count > 0)
        {
            _context.SettingsAuditLogs.AddRange(auditLogs);
        }

        await _context.SaveChangesAsync();

        var newStamp = await ComputeConcurrencyStampAsync(companyId, branchId, scopeMode);
        return new SettingsSaveResult
        {
            Success = true,
            Message = auditLogs.Count > 0
                ? $"Master Settings saved ({auditLogs.Count} setting change{(auditLogs.Count == 1 ? "" : "s")} audited)."
                : "Settings are already up to date (no changes detected).",
            NewConcurrencyStamp = newStamp,
            ChangedCount = auditLogs.Count
        };
    }

    public async Task<bool> ResetCategoryToDefaultsAsync(int companyId, int? branchId, string category, string userId, string userName, string? ipAddress, string scopeMode = "Company")
    {
        var normalizedScope = NormalizeScopeMode(scopeMode, branchId);
        var defaults = GetDefaultSettingsDefinitions()
            .Where(d => d.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (defaults.Count == 0) return false;

        var auditLogs = new List<SettingsAuditLog>();

        if (normalizedScope == "System")
        {
            var sysSettings = await _context.SystemSettings
                .IgnoreQueryFilters()
                .Where(ss => ss.Category == category)
                .ToDictionaryAsync(ss => ss.SettingKey);

            foreach (var def in defaults)
            {
                if (sysSettings.TryGetValue(def.SettingKey, out var existing) && existing.SettingValue != def.DefaultValue)
                {
                    auditLogs.Add(CreateAuditEntry(null, null, "System", category, def.SettingKey, existing.SettingValue, def.DefaultValue, userId, userName, ipAddress, null, "ResetToDefault"));
                    existing.SettingValue = def.DefaultValue;
                    existing.UpdatedAt = DateTime.UtcNow;
                    existing.UpdatedBy = userName;
                }
            }
        }
        else if (normalizedScope == "Branch" && branchId.HasValue && branchId.Value > 0)
        {
            var branchSettings = await _context.BranchSettings
                .IgnoreQueryFilters()
                .Where(bs => bs.CompanyId == companyId && bs.BranchId == branchId.Value && bs.Category == category)
                .ToListAsync();

            foreach (var bs in branchSettings)
            {
                auditLogs.Add(CreateAuditEntry(companyId, branchId, "Branch", category, bs.SettingKey, bs.SettingValue, null, userId, userName, ipAddress, null, "ResetToDefault"));
            }
            _context.BranchSettings.RemoveRange(branchSettings);
        }
        else
        {
            var systemDefaults = await _context.SystemSettings
                .IgnoreQueryFilters()
                .ToDictionaryAsync(ss => ss.SettingKey, ss => ss.SettingValue ?? ss.DefaultValue ?? "");

            var compSettings = await _context.CompanySettings
                .IgnoreQueryFilters()
                .Where(cs => cs.CompanyId == companyId && cs.Category == category)
                .ToDictionaryAsync(cs => cs.SettingKey);

            foreach (var def in defaults)
            {
                var targetDefault = systemDefaults.TryGetValue(def.SettingKey, out var sysVal) && !string.IsNullOrEmpty(sysVal)
                    ? sysVal
                    : def.DefaultValue;

                if (compSettings.TryGetValue(def.SettingKey, out var existing) && existing.SettingValue != targetDefault)
                {
                    auditLogs.Add(CreateAuditEntry(companyId, null, "Company", category, def.SettingKey, existing.SettingValue, targetDefault, userId, userName, ipAddress, null, "ResetToDefault"));
                    existing.SettingValue = targetDefault;
                    existing.UpdatedAt = DateTime.UtcNow;
                    existing.UpdatedBy = userName;
                }
            }

            if (category.Equals("DocumentNumbering", StringComparison.OrdinalIgnoreCase))
            {
                var company = await _context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId);
                if (company != null)
                {
                    company.SalesBillPrefix = "INV-";
                    company.PurchaseBillPrefix = "PINV-";
                    company.UpdatedAt = DateTime.UtcNow;
                    company.UpdatedBy = userName;
                }
            }
        }

        if (auditLogs.Count > 0)
        {
            _context.SettingsAuditLogs.AddRange(auditLogs);
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ResetAllToDefaultsAsync(int companyId, int? branchId, string userId, string userName, string? ipAddress, string scopeMode = "Company")
    {
        var categories = GetDefaultSettingsDefinitions().Select(d => d.Category).Distinct().ToList();
        foreach (var cat in categories)
        {
            await ResetCategoryToDefaultsAsync(companyId, branchId, cat, userId, userName, ipAddress, scopeMode);
        }
        return true;
    }

    public async Task<bool> RevertBranchOverrideAsync(int companyId, int branchId, string settingKey, string userId, string userName, string? ipAddress)
    {
        var existing = await _context.BranchSettings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(bs => bs.CompanyId == companyId && bs.BranchId == branchId && bs.SettingKey == settingKey);

        if (existing == null) return false;

        var companyVal = await _context.CompanySettings
            .IgnoreQueryFilters()
            .Where(cs => cs.CompanyId == companyId && cs.SettingKey == settingKey)
            .Select(cs => cs.SettingValue)
            .FirstOrDefaultAsync();

        _context.SettingsAuditLogs.Add(CreateAuditEntry(
            companyId, branchId, "Branch", existing.Category, settingKey,
            existing.SettingValue, companyVal, userId, userName, ipAddress, null, "RevertedToCompanyDefault"));

        _context.BranchSettings.Remove(existing);
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<string> GetSettingValueAsync(string key, int? companyId = null, int? branchId = null, string defaultValue = "")
    {
        // 1. Branch override
        if (branchId.HasValue && branchId.Value > 0)
        {
            var bVal = await _context.BranchSettings
                .IgnoreQueryFilters()
                .Where(bs => bs.BranchId == branchId.Value && bs.SettingKey == key)
                .Select(bs => bs.SettingValue)
                .FirstOrDefaultAsync();
            if (bVal != null && !string.IsNullOrEmpty(bVal)) return bVal;
        }

        // 2. Company level
        if (companyId.HasValue && companyId.Value > 0)
        {
            var cVal = await _context.CompanySettings
                .IgnoreQueryFilters()
                .Where(cs => cs.CompanyId == companyId.Value && cs.SettingKey == key)
                .Select(cs => cs.SettingValue)
                .FirstOrDefaultAsync();
            if (cVal != null && !string.IsNullOrEmpty(cVal)) return cVal;
        }

        // 3. System level
        var sVal = await _context.SystemSettings
            .IgnoreQueryFilters()
            .Where(ss => ss.SettingKey == key)
            .Select(ss => ss.SettingValue)
            .FirstOrDefaultAsync();
        if (sVal != null && !string.IsNullOrEmpty(sVal)) return sVal;

        // 4. Fallback from definitions
        var def = GetDefaultSettingsDefinitions().FirstOrDefault(d => d.SettingKey == key);
        return def?.DefaultValue ?? defaultValue;
    }

    public async Task<T> GetSettingValueAsync<T>(string key, int? companyId = null, int? branchId = null, T defaultValue = default!)
    {
        var strVal = await GetSettingValueAsync(key, companyId, branchId, defaultValue?.ToString() ?? "");
        if (string.IsNullOrEmpty(strVal)) return defaultValue;

        try
        {
            var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (targetType == typeof(bool))
            {
                return (T)(object)bool.Parse(strVal);
            }
            if (targetType == typeof(decimal))
            {
                return (T)(object)decimal.Parse(strVal, CultureInfo.InvariantCulture);
            }
            if (targetType == typeof(int))
            {
                return (T)(object)int.Parse(strVal);
            }
            return (T)Convert.ChangeType(strVal, targetType, CultureInfo.InvariantCulture);
        }
        catch
        {
            return defaultValue;
        }
    }

    public async Task<Dictionary<string, string>> GetCategorySettingsAsync(int companyId, int? branchId, string category)
    {
        var sysSettings = await _context.SystemSettings
            .IgnoreQueryFilters()
            .Where(ss => ss.Category == category)
            .ToDictionaryAsync(ss => ss.SettingKey, ss => ss.SettingValue ?? "");

        var compSettings = await _context.CompanySettings
            .IgnoreQueryFilters()
            .Where(cs => cs.CompanyId == companyId && cs.Category == category)
            .ToDictionaryAsync(cs => cs.SettingKey, cs => cs.SettingValue ?? "");

        foreach (var kvp in compSettings)
        {
            sysSettings[kvp.Key] = kvp.Value;
        }

        if (branchId.HasValue && branchId.Value > 0)
        {
            var branchSettings = await _context.BranchSettings
                .IgnoreQueryFilters()
                .Where(bs => bs.CompanyId == companyId && bs.BranchId == branchId.Value && bs.Category == category)
                .ToDictionaryAsync(bs => bs.SettingKey, bs => bs.SettingValue ?? "");

            foreach (var kvp in branchSettings)
            {
                sysSettings[kvp.Key] = kvp.Value;
            }
        }

        return sysSettings;
    }

    public async Task<Dictionary<string, string>> GetEffectiveSettingsDictionaryAsync(int companyId, int? branchId = null)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var def in GetDefaultSettingsDefinitions())
        {
            result[def.SettingKey] = def.DefaultValue;
        }

        var sysSettings = await _context.SystemSettings
            .IgnoreQueryFilters()
            .ToListAsync();
        foreach (var ss in sysSettings)
        {
            if (ss.SettingValue != null)
                result[ss.SettingKey] = ss.SettingValue;
        }

        if (companyId > 0)
        {
            var compSettings = await _context.CompanySettings
                .IgnoreQueryFilters()
                .Where(cs => cs.CompanyId == companyId)
                .ToListAsync();
            foreach (var cs in compSettings)
            {
                if (cs.SettingValue != null)
                    result[cs.SettingKey] = cs.SettingValue;
            }
        }

        if (branchId.HasValue && branchId.Value > 0)
        {
            var branchSettings = await _context.BranchSettings
                .IgnoreQueryFilters()
                .Where(bs => bs.CompanyId == companyId && bs.BranchId == branchId.Value)
                .ToListAsync();
            foreach (var bs in branchSettings)
            {
                if (bs.SettingValue != null)
                    result[bs.SettingKey] = bs.SettingValue;
            }
        }

        return result;
    }

    public Dictionary<string, string> ValidateMasterSettings(MasterSettingsViewModel model)
    {
        var errors = new Dictionary<string, string>();

        void ValidateNumberSeries(string keyPrefix, string label, string? prefix, string? suffix, int padding, int nextNum)
        {
            if (string.IsNullOrWhiteSpace(prefix))
            {
                errors[keyPrefix] = $"{label} prefix is required.";
                return;
            }
            if (nextNum < 1)
            {
                errors[$"{keyPrefix}Next"] = $"{label} next number must be at least 1.";
            }
            if (padding is < 1 or > 10)
            {
                errors[$"{keyPrefix}Pad"] = $"{label} zero-padding must be between 1 and 10 digits.";
            }
            var totalLen = prefix.Trim().Length + padding + (suffix?.Trim().Length ?? 0);
            if (totalLen > 20)
            {
                errors[$"{keyPrefix}Len"] = $"{label} formatted number length ({totalLen}) exceeds the 20-character database limit.";
            }
        }

        ValidateNumberSeries("SalesInvoice", "Sales Invoice", model.DocumentNumbering.SalesInvoicePrefix, model.DocumentNumbering.SalesInvoiceSuffix, model.DocumentNumbering.SalesInvoicePadding, model.DocumentNumbering.SalesInvoiceNextNumber);
        ValidateNumberSeries("Quotation", "Sales Quotation", model.DocumentNumbering.QuotationPrefix, null, 6, model.DocumentNumbering.QuotationNextNumber);
        ValidateNumberSeries("SalesOrder", "Sales Order", model.DocumentNumbering.SalesOrderPrefix, null, 6, model.DocumentNumbering.SalesOrderNextNumber);
        ValidateNumberSeries("DeliveryChallan", "Delivery Challan", model.DocumentNumbering.DeliveryChallanPrefix, null, 6, model.DocumentNumbering.DeliveryChallanNextNumber);
        ValidateNumberSeries("PurchaseOrder", "Purchase Order", model.DocumentNumbering.PurchaseOrderPrefix, null, 6, model.DocumentNumbering.PurchaseOrderNextNumber);
        ValidateNumberSeries("PurchaseInvoice", "Purchase Invoice", model.DocumentNumbering.PurchaseInvoicePrefix, null, 6, model.DocumentNumbering.PurchaseInvoiceNextNumber);
        ValidateNumberSeries("ReceiptVoucher", "Receipt Voucher", model.DocumentNumbering.ReceiptVoucherPrefix, null, 6, model.DocumentNumbering.ReceiptVoucherNextNumber);
        ValidateNumberSeries("PaymentVoucher", "Payment Voucher", model.DocumentNumbering.PaymentVoucherPrefix, null, 6, model.DocumentNumbering.PaymentVoucherNextNumber);

        if (model.GstTax.DefaultGstRate is < 0 or > 100)
            errors["DefaultGstRate"] = "Default GST Rate must be between 0% and 100%.";
        if (model.GstTax.EWayBillThreshold < 0)
            errors["EWayBillThreshold"] = "E-Way Bill Threshold cannot be negative.";
        if (model.GstTax.EInvoiceThreshold < 0)
            errors["EInvoiceThreshold"] = "E-Invoice Threshold cannot be negative.";

        if (model.Inventory.LowStockThreshold < 0)
            errors["LowStockThreshold"] = "Low Stock Threshold cannot be negative.";
        if (model.Inventory.StockVerificationTolerancePercent is < 0 or > 100)
            errors["StockVerificationTolerancePercent"] = "Stock verification tolerance must be between 0% and 100%.";

        if (model.PricingDiscount.MaxDiscountWithoutApproval is < 0 or > 100)
            errors["MaxDiscountWithoutApproval"] = "Max Discount Without Approval must be between 0% and 100%.";
        if (model.PricingDiscount.MinGrossProfitMarginWarn is < 0 or > 100)
            errors["MinGrossProfitMarginWarn"] = "Min Gross Profit Margin Warning must be between 0% and 100%.";

        if (model.Payment.EnableUpiQrCode && !string.IsNullOrWhiteSpace(model.Payment.UpiVpaId))
        {
            if (!model.Payment.UpiVpaId.Contains('@') || model.Payment.UpiVpaId.Contains(' '))
                errors["UpiVpaId"] = "UPI VPA ID must be a valid virtual address (e.g. billing@bank).";
        }

        if (model.CustomerSupplier.DefaultCustomerCreditLimit < 0)
            errors["DefaultCustomerCreditLimit"] = "Default Customer Credit Limit cannot be negative.";
        if (model.CustomerSupplier.DefaultCustomerCreditDays is < 0 or > 365)
            errors["DefaultCustomerCreditDays"] = "Default Customer Credit Days must be between 0 and 365.";
        if (model.CustomerSupplier.MandatoryPanThreshold < 0)
            errors["MandatoryPanThreshold"] = "Mandatory PAN Threshold cannot be negative.";

        if (model.Notification.SmtpPort is < 1 or > 65535)
            errors["SmtpPort"] = "SMTP Port must be between 1 and 65535.";
        if (model.Notification.EmailEnabled)
        {
            if (string.IsNullOrWhiteSpace(model.Notification.SmtpHost))
                errors["SmtpHost"] = "SMTP Server Host is required when Email Dispatch is enabled.";
            if (string.IsNullOrWhiteSpace(model.Notification.SenderEmail) || !IsValidEmail(model.Notification.SenderEmail))
                errors["SenderEmail"] = "A valid Sender Email Address is required when Email Dispatch is enabled.";
        }

        if (model.SecurityApproval.SessionTimeoutMinutes is < 5 or > 480)
            errors["SessionTimeoutMinutes"] = "Session Timeout must be between 5 and 480 minutes.";
        if (model.SecurityApproval.MinPasswordLength is < 6 or > 32)
            errors["MinPasswordLength"] = "Minimum Password Length must be between 6 and 32 characters.";
        if (model.SecurityApproval.MaxFailedLoginAttempts is < 3 or > 10)
            errors["MaxFailedLoginAttempts"] = "Max Failed Login Attempts must be between 3 and 10.";
        if (model.SecurityApproval.AccountLockoutMinutes is < 5 or > 120)
            errors["AccountLockoutMinutes"] = "Account Lockout Duration must be between 5 and 120 minutes.";
        if (model.SecurityApproval.DiscountApprovalThreshold is < 1 or > 100)
            errors["DiscountApprovalThreshold"] = "Discount Approval Threshold must be between 1% and 100%.";
        if (model.SecurityApproval.PoApprovalThresholdAmount < 0)
            errors["PoApprovalThresholdAmount"] = "PO Approval Threshold Amount cannot be negative.";

        if (model.BarcodeProduct.ProductCodePadding is < 3 or > 10)
            errors["ProductCodePadding"] = "Product Code Padding must be between 3 and 10 digits.";

        if (model.LoyaltyRewards.PointsPerHundredSpent < 0)
            errors["PointsPerHundredSpent"] = "Points earned per 100 spent cannot be negative.";
        if (model.LoyaltyRewards.PointRedemptionValue < 0)
            errors["PointRedemptionValue"] = "Point redemption value cannot be negative.";
        if (model.LoyaltyRewards.MinPointsToRedeem < 1)
            errors["MinPointsToRedeem"] = "Minimum points to redeem must be at least 1.";
        if (model.LoyaltyRewards.MaxRedemptionDiscountPercent is < 1 or > 100)
            errors["MaxRedemptionDiscountPercent"] = "Max redemption discount % must be between 1% and 100%.";

        if (model.ShiftCash.CashDrawerLimitAlert < 0)
            errors["CashDrawerLimitAlert"] = "Cash drawer limit alert cannot be negative.";
        if (model.ShiftCash.MaxAllowedCashVariance < 0)
            errors["MaxAllowedCashVariance"] = "Max allowed cash variance cannot be negative.";

        if (string.IsNullOrWhiteSpace(model.SystemPreferences.CurrencyCode))
            errors["CurrencyCode"] = "Default Currency Code is required.";
        if (string.IsNullOrWhiteSpace(model.SystemPreferences.CurrencySymbol))
            errors["CurrencySymbol"] = "Default Currency Symbol is required.";
        if (model.SystemPreferences.CurrencyDecimalPlaces is < 2 or > 4)
            errors["CurrencyDecimalPlaces"] = "Currency Decimal Places must be between 2 and 4.";
        if (model.SystemPreferences.QuantityDecimalPlaces is < 0 or > 4)
            errors["QuantityDecimalPlaces"] = "Quantity Decimal Places must be between 0 and 4.";
        if (model.SystemPreferences.DefaultPageSize is < 10 or > 100)
            errors["DefaultPageSize"] = "Default Page Size must be between 10 and 100.";
        if (model.SystemPreferences.DashboardRefreshIntervalSeconds is < 15 or > 600)
            errors["DashboardRefreshIntervalSeconds"] = "Dashboard refresh interval must be between 15 and 600 seconds.";

        return errors;
    }

    public async Task<List<SettingsAuditLog>> GetAuditLogsAsync(int? companyId = null, string? category = null, int limit = 100)
    {
        var query = _context.SettingsAuditLogs.IgnoreQueryFilters().AsQueryable();

        if (companyId.HasValue && companyId.Value > 0)
        {
            query = query.Where(l => l.CompanyId == null || l.CompanyId == companyId.Value);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(l => l.Category == category);
        }

        return await query
            .OrderByDescending(l => l.Timestamp)
            .ThenByDescending(l => l.Id)
            .Take(limit)
            .ToListAsync();
    }

    public async Task<List<Branch>> GetBranchesAsync(int companyId)
    {
        return await _context.Branches
            .IgnoreQueryFilters()
            .Where(b => b.CompanyId == companyId && b.IsActive)
            .Include(b => b.Warehouse)
            .OrderBy(b => b.BranchName)
            .ToListAsync();
    }

    public async Task<Branch?> GetBranchByIdAsync(int branchId, int companyId)
    {
        return await _context.Branches
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.CompanyId == companyId);
    }

    public async Task<Branch> SaveBranchAsync(Branch branch, string userId)
    {
        if (string.IsNullOrWhiteSpace(branch.BranchCode) || string.IsNullOrWhiteSpace(branch.BranchName))
            throw new InvalidOperationException("Branch Code and Branch Name are required.");

        branch.BranchCode = branch.BranchCode.Trim().ToUpperInvariant();
        branch.BranchName = branch.BranchName.Trim();

        var duplicateCode = await _context.Branches
            .IgnoreQueryFilters()
            .AnyAsync(b => b.CompanyId == branch.CompanyId && b.BranchCode == branch.BranchCode && b.Id != branch.Id && b.IsActive);
        if (duplicateCode)
            throw new InvalidOperationException($"Branch Code '{branch.BranchCode}' already exists for this company.");

        if (branch.Id > 0)
        {
            var existing = await _context.Branches.IgnoreQueryFilters().FirstOrDefaultAsync(b => b.Id == branch.Id && b.CompanyId == branch.CompanyId);
            if (existing == null) throw new InvalidOperationException("Branch not found.");

            existing.BranchCode = branch.BranchCode;
            existing.BranchName = branch.BranchName;
            existing.Address = branch.Address;
            existing.City = branch.City;
            existing.State = branch.State;
            existing.Pincode = branch.Pincode;
            existing.Phone = branch.Phone;
            existing.Email = branch.Email;
            existing.WarehouseId = branch.WarehouseId;
            existing.IsActive = branch.IsActive;
            existing.UpdatedAt = DateTime.UtcNow;
            existing.UpdatedBy = userId;
            await _context.SaveChangesAsync();
            return existing;
        }
        else
        {
            branch.CreatedAt = DateTime.UtcNow;
            branch.CreatedBy = userId;
            branch.IsActive = true;
            _context.Branches.Add(branch);
            await _context.SaveChangesAsync();
            return branch;
        }
    }

    public async Task<bool> DeleteBranchAsync(int branchId, int companyId)
    {
        var branch = await _context.Branches.IgnoreQueryFilters().FirstOrDefaultAsync(b => b.Id == branchId && b.CompanyId == companyId);
        if (branch == null) return false;

        branch.IsActive = false;
        branch.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<string> ReserveNextDocumentNumberAsync(int companyId, int? branchId, string documentType)
    {
        var normalizedDocType = NormalizeDocType(documentType);
        var lockKey = $"{companyId}:{branchId ?? 0}:{normalizedDocType}";
        var gate = DocNumberLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync();
        IDbContextTransaction? localTransaction = null;
        try
        {
            // On SQL Server, use Serializable isolation when no outer transaction is active
            if (_context.Database.IsSqlServer() && _context.Database.CurrentTransaction == null)
            {
                localTransaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            }

            var keyPrefix = $"{normalizedDocType}Prefix";
            var keyNextNumber = $"{normalizedDocType}NextNumber";
            var keyPadding = $"{normalizedDocType}Padding";
            var keySuffix = $"{normalizedDocType}Suffix";

            var isSalesInvoice = normalizedDocType.Equals("SalesInvoice", StringComparison.OrdinalIgnoreCase);
            var isPurchaseInvoice = normalizedDocType.Equals("PurchaseInvoice", StringComparison.OrdinalIgnoreCase);

            var company = await _context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId);

            var defaultPrefix = GetDefaultPrefixForDocType(normalizedDocType);
            var prefix = await GetSettingValueAsync(keyPrefix, companyId, branchId, defaultPrefix);
            var suffix = normalizedDocType.Equals("SalesInvoice", StringComparison.OrdinalIgnoreCase)
                ? await GetSettingValueAsync(keySuffix, companyId, branchId, "")
                : "";

            // Support optional branch prefix injection if enabled and branch didn't customize prefix
            if (branchId.HasValue && branchId.Value > 0)
            {
                var useBranchPrefixes = await GetSettingValueAsync("BranchSpecificDocumentPrefixes", companyId, branchId, false);
                var hasBranchPrefixOverride = await _context.BranchSettings
                    .IgnoreQueryFilters()
                    .AnyAsync(bs => bs.BranchId == branchId.Value && bs.SettingKey == keyPrefix);

                if (useBranchPrefixes && !hasBranchPrefixOverride)
                {
                    var branch = await _context.Branches.IgnoreQueryFilters().FirstOrDefaultAsync(b => b.Id == branchId.Value);
                    if (branch != null && !string.IsNullOrWhiteSpace(branch.BranchCode))
                    {
                        var shortCode = branch.BranchCode.Length > 4 ? branch.BranchCode[..4] : branch.BranchCode;
                        prefix = $"{shortCode}-{prefix}";
                    }
                }
            }

            var nextNumStr = await GetSettingValueAsync(keyNextNumber, companyId, branchId, "1");
            var paddingStr = await GetSettingValueAsync(keyPadding, companyId, branchId, "6");

            if (!int.TryParse(nextNumStr, out var nextNum) || nextNum < 1) nextNum = 1;
            if (!int.TryParse(paddingStr, out var padding) || padding < 1) padding = 6;

            if (isSalesInvoice && company != null && company.SalesBillNextNumber > nextNum)
            {
                nextNum = company.SalesBillNextNumber;
            }
            else if (isPurchaseInvoice && company != null && company.PurchaseBillNextNumber > nextNum)
            {
                nextNum = company.PurchaseBillNextNumber;
            }

            string formattedNumber;
            int safetyAttempts = 0;
            do
            {
                formattedNumber = FormatDocumentNumber(prefix, nextNum, padding, suffix);
                if (!await DocumentNumberExistsAsync(companyId, normalizedDocType, formattedNumber))
                {
                    break;
                }
                nextNum++;
                safetyAttempts++;
            }
            while (safetyAttempts < 500);

            var incremented = nextNum + 1;

            if (branchId.HasValue && branchId.Value > 0 && await _context.BranchSettings.IgnoreQueryFilters().AnyAsync(bs => bs.BranchId == branchId.Value && bs.SettingKey == keyNextNumber))
            {
                var branchSetting = await _context.BranchSettings
                    .IgnoreQueryFilters()
                    .FirstAsync(bs => bs.BranchId == branchId.Value && bs.SettingKey == keyNextNumber);
                branchSetting.SettingValue = incremented.ToString();
                branchSetting.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                var compSetting = await _context.CompanySettings
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(cs => cs.CompanyId == companyId && cs.SettingKey == keyNextNumber);

                if (compSetting != null)
                {
                    compSetting.SettingValue = incremented.ToString();
                    compSetting.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    _context.CompanySettings.Add(new CompanySetting
                    {
                        CompanyId = companyId,
                        Category = "DocumentNumbering",
                        SettingKey = keyNextNumber,
                        SettingValue = incremented.ToString(),
                        DefaultValue = "1",
                        CreatedAt = DateTime.UtcNow,
                        IsActive = true
                    });
                }
            }

            if (company != null)
            {
                if (isSalesInvoice)
                {
                    company.SalesBillNextNumber = incremented;
                    company.UpdatedAt = DateTime.UtcNow;
                }
                else if (isPurchaseInvoice)
                {
                    company.PurchaseBillNextNumber = incremented;
                    company.UpdatedAt = DateTime.UtcNow;
                }
            }

            await _context.SaveChangesAsync();

            if (localTransaction != null)
            {
                await localTransaction.CommitAsync();
            }

            return formattedNumber;
        }
        catch
        {
            if (localTransaction != null)
            {
                await localTransaction.RollbackAsync();
            }
            throw;
        }
        finally
        {
            if (localTransaction != null)
            {
                await localTransaction.DisposeAsync();
            }
            gate.Release();
        }
    }

    public async Task<string> PreviewNextDocumentNumberAsync(int companyId, int? branchId, string documentType)
    {
        var normalizedDocType = NormalizeDocType(documentType);
        var keyPrefix = $"{normalizedDocType}Prefix";
        var keyNextNumber = $"{normalizedDocType}NextNumber";
        var keyPadding = $"{normalizedDocType}Padding";
        var keySuffix = $"{normalizedDocType}Suffix";

        var prefix = await GetSettingValueAsync(keyPrefix, companyId, branchId, GetDefaultPrefixForDocType(normalizedDocType));
        var suffix = normalizedDocType.Equals("SalesInvoice", StringComparison.OrdinalIgnoreCase)
            ? await GetSettingValueAsync(keySuffix, companyId, branchId, "")
            : "";
        var nextNumStr = await GetSettingValueAsync(keyNextNumber, companyId, branchId, "1");
        var paddingStr = await GetSettingValueAsync(keyPadding, companyId, branchId, "6");

        if (!int.TryParse(nextNumStr, out var nextNum) || nextNum < 1) nextNum = 1;
        if (!int.TryParse(paddingStr, out var padding) || padding < 1) padding = 6;

        return FormatDocumentNumber(prefix, nextNum, padding, suffix);
    }

    // --- Private Helpers ---

    private async Task<bool> DocumentNumberExistsAsync(int companyId, string docType, string number)
    {
        var normalized = number.Trim().ToLowerInvariant();
        return docType switch
        {
            "SalesInvoice" => await _context.SalesInvoices.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.InvoiceNumber.ToLower() == normalized),
            "PurchaseInvoice" => await _context.PurchaseInvoices.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.InvoiceNumber.ToLower() == normalized),
            "Quotation" => await _context.SalesQuotations.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.QuotationNumber.ToLower() == normalized),
            "SalesOrder" => await _context.SalesOrders.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.OrderNumber.ToLower() == normalized),
            "DeliveryChallan" => await _context.DeliveryChallans.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.ChallanNumber.ToLower() == normalized),
            "PurchaseOrder" => await _context.PurchaseOrders.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.OrderNumber.ToLower() == normalized),
            "ReceiptVoucher" or "PaymentVoucher" => await _context.Vouchers.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == companyId && x.VoucherNumber.ToLower() == normalized),
            _ => false
        };
    }

    private static string FormatDocumentNumber(string prefix, int nextNum, int padding, string? suffix)
    {
        var raw = $"{prefix}{nextNum.ToString().PadLeft(padding, '0')}{suffix}";
        return raw.Length <= 20 ? raw : raw[..20];
    }

    private static string NormalizeDocType(string documentType)
    {
        if (string.IsNullOrWhiteSpace(documentType)) return "SalesInvoice";
        return documentType.Trim().ToLowerInvariant() switch
        {
            "sales" or "salesinvoice" => "SalesInvoice",
            "purchase" or "purchaseinvoice" => "PurchaseInvoice",
            "quotation" or "salesquotation" => "Quotation",
            "salesorder" or "so" => "SalesOrder",
            "deliverychallan" or "challan" or "dc" => "DeliveryChallan",
            "purchaseorder" or "po" => "PurchaseOrder",
            "receipt" or "receiptvoucher" or "rv" => "ReceiptVoucher",
            "payment" or "paymentvoucher" or "pv" => "PaymentVoucher",
            _ => documentType
        };
    }

    private static string GetDefaultPrefixForDocType(string docType) => docType switch
    {
        "SalesInvoice" => "INV-",
        "PurchaseInvoice" => "PINV-",
        "Quotation" => "QTN-",
        "SalesOrder" => "SO-",
        "DeliveryChallan" => "DC-",
        "PurchaseOrder" => "PO-",
        "ReceiptVoucher" => "RV-",
        "PaymentVoucher" => "PV-",
        _ => "DOC-"
    };

    private static string NormalizeScopeMode(string? scopeMode, int? branchId)
    {
        if (string.Equals(scopeMode, "System", StringComparison.OrdinalIgnoreCase))
            return "System";
        if (branchId.HasValue && branchId.Value > 0)
            return "Branch";
        return "Company";
    }

    private async Task<string> ComputeConcurrencyStampAsync(int companyId, int? branchId, string scopeMode)
    {
        var sb = new StringBuilder();
        sb.Append(scopeMode).Append('|').Append(companyId).Append('|').Append(branchId ?? 0).Append('|');

        if (scopeMode == "System")
        {
            var rows = await _context.SystemSettings.IgnoreQueryFilters()
                .OrderBy(x => x.SettingKey)
                .Select(x => new { x.SettingKey, x.SettingValue, x.UpdatedAt })
                .ToListAsync();
            foreach (var r in rows)
                sb.Append(r.SettingKey).Append('=').Append(r.SettingValue).Append('@').Append(r.UpdatedAt?.Ticks ?? 0).Append(';');
        }
        else if (scopeMode == "Branch" && branchId.HasValue && branchId.Value > 0)
        {
            var rows = await _context.BranchSettings.IgnoreQueryFilters()
                .Where(x => x.CompanyId == companyId && x.BranchId == branchId.Value)
                .OrderBy(x => x.SettingKey)
                .Select(x => new { x.SettingKey, x.SettingValue, x.UpdatedAt })
                .ToListAsync();
            foreach (var r in rows)
                sb.Append(r.SettingKey).Append('=').Append(r.SettingValue).Append('@').Append(r.UpdatedAt?.Ticks ?? 0).Append(';');
        }
        else
        {
            var rows = await _context.CompanySettings.IgnoreQueryFilters()
                .Where(x => x.CompanyId == companyId)
                .OrderBy(x => x.SettingKey)
                .Select(x => new { x.SettingKey, x.SettingValue, x.UpdatedAt })
                .ToListAsync();
            foreach (var r in rows)
                sb.Append(r.SettingKey).Append('=').Append(r.SettingValue).Append('@').Append(r.UpdatedAt?.Ticks ?? 0).Append(';');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes);
    }

    private static void PreserveOrClearSecrets(
        Dictionary<string, Dictionary<string, string>> categoryMap,
        MasterSettingsViewModel model,
        Func<string, string?> getExistingValue)
    {
        if (!categoryMap.TryGetValue("Notification", out var notif)) return;

        if (!model.ClearSmtpPassword && string.IsNullOrEmpty(model.Notification.SmtpPassword))
        {
            var existingPwd = getExistingValue("SmtpPassword");
            if (!string.IsNullOrEmpty(existingPwd))
                notif["SmtpPassword"] = existingPwd;
        }
        else if (model.ClearSmtpPassword)
        {
            notif["SmtpPassword"] = "";
        }

        if (!model.ClearSmsApiKey && string.IsNullOrEmpty(model.Notification.SmsApiKey))
        {
            var existingKey = getExistingValue("SmsApiKey");
            if (!string.IsNullOrEmpty(existingKey))
                notif["SmsApiKey"] = existingKey;
        }
        else if (model.ClearSmsApiKey)
        {
            notif["SmsApiKey"] = "";
        }
    }

    private static SettingsAuditLog CreateAuditEntry(
        int? companyId, int? branchId, string scope, string category, string key,
        string? oldValue, string? newValue, string userId, string userName,
        string? ipAddress, string? userAgent, string action)
    {
        var isSensitive = SensitiveSettingKeys.Contains(key);
        return new SettingsAuditLog
        {
            CompanyId = companyId,
            BranchId = branchId,
            Scope = scope,
            Category = category,
            SettingKey = key,
            OldValue = isSensitive && !string.IsNullOrEmpty(oldValue) ? "********" : oldValue,
            NewValue = isSensitive && !string.IsNullOrEmpty(newValue) ? "********" : newValue,
            ChangedByUserId = userId,
            ChangedByUserName = userName,
            Timestamp = DateTime.UtcNow,
            IPAddress = ipAddress,
            UserAgent = userAgent != null && userAgent.Length > 300 ? userAgent[..300] : userAgent,
            Action = action
        };
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            var addr = new MailAddress(email);
            return addr.Address == email.Trim();
        }
        catch
        {
            return false;
        }
    }

    private static void PopulateCategoryModels(MasterSettingsViewModel vm, Func<string, string, string> ResolveValue, Company company, bool isSystemScope)
    {
        // 1. Company & Branch
        vm.CompanyBranch.MultiBranchEnabled = bool.TryParse(ResolveValue("MultiBranchEnabled", "true"), out var mb) ? mb : true;
        vm.CompanyBranch.DefaultBranchId = int.TryParse(ResolveValue("DefaultBranchId", ""), out var dbId) ? dbId : (int?)null;
        vm.CompanyBranch.BranchCodePrefix = ResolveValue("BranchCodePrefix", "BR-");
        vm.CompanyBranch.AutoApproveBranchTransfers = bool.TryParse(ResolveValue("AutoApproveBranchTransfers", "false"), out var aabt) ? aabt : false;
        vm.CompanyBranch.AutoReceiveBranchTransfers = bool.TryParse(ResolveValue("AutoReceiveBranchTransfers", "false"), out var arbt) ? arbt : false;
        vm.CompanyBranch.BranchSpecificPricing = bool.TryParse(ResolveValue("BranchSpecificPricing", "false"), out var bsp) ? bsp : false;
        vm.CompanyBranch.BranchSpecificDocumentPrefixes = bool.TryParse(ResolveValue("BranchSpecificDocumentPrefixes", "false"), out var bsdp) ? bsdp : false;
        vm.CompanyBranch.CentralizedCustomerSharing = bool.TryParse(ResolveValue("CentralizedCustomerSharing", "true"), out var ccs) ? ccs : true;

        // 2. GST & Tax
        vm.GstTax.GstEnabled = bool.TryParse(ResolveValue("GstEnabled", "true"), out var ge) ? ge : true;
        vm.GstTax.DefaultGstRate = decimal.TryParse(ResolveValue("DefaultGstRate", "18.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var dgr) ? dgr : 18.00m;
        vm.GstTax.CompositionScheme = bool.TryParse(ResolveValue("CompositionScheme", "false"), out var cs) ? cs : false;
        vm.GstTax.ReverseChargeMechanism = bool.TryParse(ResolveValue("ReverseChargeMechanism", "false"), out var rcm) ? rcm : false;
        vm.GstTax.TaxInclusivePricing = bool.TryParse(ResolveValue("TaxInclusivePricing", "false"), out var tip) ? tip : false;
        vm.GstTax.EWayBillThreshold = decimal.TryParse(ResolveValue("EWayBillThreshold", "50000.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var ewt) ? ewt : 50000.00m;
        vm.GstTax.EInvoiceThreshold = decimal.TryParse(ResolveValue("EInvoiceThreshold", "5000000.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var eit) ? eit : 5000000.00m;
        vm.GstTax.DefaultHsnCode = ResolveValue("DefaultHsnCode", "8471");
        vm.GstTax.PrintHsnSummary = bool.TryParse(ResolveValue("PrintHsnSummary", "true"), out var phs) ? phs : true;
        vm.GstTax.ValidateCustomerGstin = bool.TryParse(ResolveValue("ValidateCustomerGstin", "true"), out var vcg) ? vcg : true;
        vm.GstTax.AutoDetectGstType = bool.TryParse(ResolveValue("AutoDetectGstType", "true"), out var adgt) ? adgt : true;

        // 3. Document Numbering
        vm.DocumentNumbering.SalesInvoicePrefix = ResolveValue("SalesInvoicePrefix", isSystemScope ? "INV-" : (company.SalesBillPrefix ?? "INV-"));
        vm.DocumentNumbering.SalesInvoiceSuffix = ResolveValue("SalesInvoiceSuffix", "");
        vm.DocumentNumbering.SalesInvoicePadding = int.TryParse(ResolveValue("SalesInvoicePadding", "6"), out var sip) ? sip : 6;
        vm.DocumentNumbering.SalesInvoiceNextNumber = int.TryParse(ResolveValue("SalesInvoiceNextNumber", isSystemScope ? "1" : (company.SalesBillNextNumber > 0 ? company.SalesBillNextNumber.ToString() : "1")), out var sinn) ? sinn : 1;
        vm.DocumentNumbering.ResetFrequency = ResolveValue("ResetFrequency", "Never");
        vm.DocumentNumbering.QuotationPrefix = ResolveValue("QuotationPrefix", "QTN-");
        vm.DocumentNumbering.QuotationNextNumber = int.TryParse(ResolveValue("QuotationNextNumber", "1"), out var qnn) ? qnn : 1;
        vm.DocumentNumbering.SalesOrderPrefix = ResolveValue("SalesOrderPrefix", "SO-");
        vm.DocumentNumbering.SalesOrderNextNumber = int.TryParse(ResolveValue("SalesOrderNextNumber", "1"), out var sonn) ? sonn : 1;
        vm.DocumentNumbering.DeliveryChallanPrefix = ResolveValue("DeliveryChallanPrefix", "DC-");
        vm.DocumentNumbering.DeliveryChallanNextNumber = int.TryParse(ResolveValue("DeliveryChallanNextNumber", "1"), out var dcnn) ? dcnn : 1;
        vm.DocumentNumbering.PurchaseOrderPrefix = ResolveValue("PurchaseOrderPrefix", "PO-");
        vm.DocumentNumbering.PurchaseOrderNextNumber = int.TryParse(ResolveValue("PurchaseOrderNextNumber", "1"), out var ponn) ? ponn : 1;
        vm.DocumentNumbering.PurchaseInvoicePrefix = ResolveValue("PurchaseInvoicePrefix", isSystemScope ? "PINV-" : (company.PurchaseBillPrefix ?? "PINV-"));
        vm.DocumentNumbering.PurchaseInvoiceNextNumber = int.TryParse(ResolveValue("PurchaseInvoiceNextNumber", isSystemScope ? "1" : (company.PurchaseBillNextNumber > 0 ? company.PurchaseBillNextNumber.ToString() : "1")), out var pinn) ? pinn : 1;
        vm.DocumentNumbering.ReceiptVoucherPrefix = ResolveValue("ReceiptVoucherPrefix", "RV-");
        vm.DocumentNumbering.ReceiptVoucherNextNumber = int.TryParse(ResolveValue("ReceiptVoucherNextNumber", "1"), out var rvnn) ? rvnn : 1;
        vm.DocumentNumbering.PaymentVoucherPrefix = ResolveValue("PaymentVoucherPrefix", "PV-");
        vm.DocumentNumbering.PaymentVoucherNextNumber = int.TryParse(ResolveValue("PaymentVoucherNextNumber", "1"), out var pvnn) ? pvnn : 1;
        vm.DocumentNumbering.EnforceConcurrencyLocking = bool.TryParse(ResolveValue("EnforceConcurrencyLocking", "true"), out var ecl) ? ecl : true;
        vm.DocumentNumbering.AllowManualNumberOverride = bool.TryParse(ResolveValue("AllowManualNumberOverride", "false"), out var amno) ? amno : false;

        // 4. Inventory
        vm.Inventory.AllowNegativeStock = bool.TryParse(ResolveValue("AllowNegativeStock", "false"), out var ans) ? ans : false;
        vm.Inventory.ValuationMethod = ResolveValue("ValuationMethod", "FIFO");
        vm.Inventory.LowStockThreshold = decimal.TryParse(ResolveValue("LowStockThreshold", "5.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var lst) ? lst : 5.00m;
        vm.Inventory.EnableLowStockAlerts = bool.TryParse(ResolveValue("EnableLowStockAlerts", "true"), out var elsa) ? elsa : true;
        vm.Inventory.BatchTrackingEnabled = bool.TryParse(ResolveValue("BatchTrackingEnabled", "true"), out var bte) ? bte : true;
        vm.Inventory.ExpiryTrackingEnabled = bool.TryParse(ResolveValue("ExpiryTrackingEnabled", "true"), out var ete) ? ete : true;
        vm.Inventory.PreventExpiredProductSale = bool.TryParse(ResolveValue("PreventExpiredProductSale", "true"), out var peps) ? peps : true;
        vm.Inventory.SerialNumberTrackingEnabled = bool.TryParse(ResolveValue("SerialNumberTrackingEnabled", "false"), out var snte) ? snte : false;
        vm.Inventory.DefaultSalesWarehouseId = int.TryParse(ResolveValue("DefaultSalesWarehouseId", ""), out var dsw) ? dsw : (int?)null;
        vm.Inventory.ReserveStockOnOrder = bool.TryParse(ResolveValue("ReserveStockOnOrder", "true"), out var rso) ? rso : true;
        vm.Inventory.StockVerificationTolerancePercent = decimal.TryParse(ResolveValue("StockVerificationTolerancePercent", "1.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var svt) ? svt : 1.00m;

        // 5. Pricing & Discounts
        vm.PricingDiscount.EnforceMrpCap = bool.TryParse(ResolveValue("EnforceMrpCap", "true"), out var emc) ? emc : true;
        vm.PricingDiscount.AllowItemDiscounts = bool.TryParse(ResolveValue("AllowItemDiscounts", "true"), out var aid) ? aid : true;
        vm.PricingDiscount.AllowBillDiscounts = bool.TryParse(ResolveValue("AllowBillDiscounts", "true"), out var abd) ? abd : true;
        vm.PricingDiscount.MaxDiscountWithoutApproval = decimal.TryParse(ResolveValue("MaxDiscountWithoutApproval", "15.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var mdwa) ? mdwa : 15.00m;
        vm.PricingDiscount.EnablePriceLists = bool.TryParse(ResolveValue("EnablePriceLists", "false"), out var epl) ? epl : false;
        vm.PricingDiscount.RoundingMethod = ResolveValue("RoundingMethod", "Normal");
        vm.PricingDiscount.MinGrossProfitMarginWarn = decimal.TryParse(ResolveValue("MinGrossProfitMarginWarn", "5.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var mgp) ? mgp : 5.00m;
        vm.PricingDiscount.AllowSellBelowCost = bool.TryParse(ResolveValue("AllowSellBelowCost", "false"), out var asbc) ? asbc : false;

        // 6. Payment
        vm.Payment.DefaultPaymentMode = ResolveValue("DefaultPaymentMode", "Cash");
        vm.Payment.AllowSplitPayments = bool.TryParse(ResolveValue("AllowSplitPayments", "true"), out var asp) ? asp : true;
        vm.Payment.DefaultPaymentTerms = ResolveValue("DefaultPaymentTerms", "Immediate");
        vm.Payment.EnableUpiQrCode = bool.TryParse(ResolveValue("EnableUpiQrCode", "true"), out var euq) ? euq : true;
        vm.Payment.UpiVpaId = ResolveValue("UpiVpaId", "billing@vmrqubrix");
        vm.Payment.UpiPayeeName = ResolveValue("UpiPayeeName", isSystemScope ? "VMR Qubrix Enterprises" : (company.CompanyName ?? "VMR Qubrix Enterprises"));
        vm.Payment.ShowBankDetailsOnInvoice = bool.TryParse(ResolveValue("ShowBankDetailsOnInvoice", "true"), out var sbdi) ? sbdi : true;
        vm.Payment.AutoGenerateReceiptVoucher = bool.TryParse(ResolveValue("AutoGenerateReceiptVoucher", "true"), out var agrv) ? agrv : true;

        // 7. Customer & Supplier
        vm.CustomerSupplier.CreditLimitEnforcement = ResolveValue("CreditLimitEnforcement", "Warning Only");
        vm.CustomerSupplier.DefaultCustomerCreditLimit = decimal.TryParse(ResolveValue("DefaultCustomerCreditLimit", "25000.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var dccl) ? dccl : 25000.00m;
        vm.CustomerSupplier.DefaultCustomerCreditDays = int.TryParse(ResolveValue("DefaultCustomerCreditDays", "30"), out var dccd) ? dccd : 30;
        vm.CustomerSupplier.MandatoryPanThreshold = decimal.TryParse(ResolveValue("MandatoryPanThreshold", "50000.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var mpt) ? mpt : 50000.00m;
        vm.CustomerSupplier.RequireCustomerPhone = bool.TryParse(ResolveValue("RequireCustomerPhone", "false"), out var rcp) ? rcp : false;
        vm.CustomerSupplier.AllowDuplicateCustomerMobile = bool.TryParse(ResolveValue("AllowDuplicateCustomerMobile", "false"), out var adcm) ? adcm : false;
        vm.CustomerSupplier.CustomerCodePrefix = ResolveValue("CustomerCodePrefix", "CUST-");
        vm.CustomerSupplier.SupplierCodePrefix = ResolveValue("SupplierCodePrefix", "SUPP-");
        vm.CustomerSupplier.EnableSupplierRating = bool.TryParse(ResolveValue("EnableSupplierRating", "true"), out var esr) ? esr : true;

        // 8. Invoice & Printing
        vm.InvoicePrinting.InvoiceTemplate = ResolveValue("InvoiceTemplate", "Standard");
        vm.InvoicePrinting.PaperSize = ResolveValue("PaperSize", "A4");
        vm.InvoicePrinting.PrintOrientation = ResolveValue("PrintOrientation", "Portrait");
        vm.InvoicePrinting.PrintCompanyLogo = bool.TryParse(ResolveValue("PrintCompanyLogo", "true"), out var pcl) ? pcl : true;
        vm.InvoicePrinting.WatermarkType = ResolveValue("WatermarkType", "None");
        vm.InvoicePrinting.PrintCopies = ResolveValue("PrintCopies", "1 (Original)");
        vm.InvoicePrinting.ShowTermsAndConditions = bool.TryParse(ResolveValue("ShowTermsAndConditions", "true"), out var stc) ? stc : true;
        vm.InvoicePrinting.TermsAndConditions = ResolveValue("TermsAndConditions", "1. Goods once sold will not be taken back.\n2. Interest @ 18% p.a. will be charged if payment not made within due date.\n3. Subject to local jurisdiction.");
        vm.InvoicePrinting.InvoiceHeaderTitle = ResolveValue("InvoiceHeaderTitle", isSystemScope ? "TAX INVOICE" : (company.BillType ?? "TAX INVOICE"));
        vm.InvoicePrinting.ShowHsnColumn = bool.TryParse(ResolveValue("ShowHsnColumn", "true"), out var shc) ? shc : true;
        vm.InvoicePrinting.ShowCustomerBalanceInFooter = bool.TryParse(ResolveValue("ShowCustomerBalanceInFooter", "true"), out var scb) ? scb : true;
        vm.InvoicePrinting.AuthorizedSignatoryLabel = ResolveValue("AuthorizedSignatoryLabel", isSystemScope ? "For VMR Qubrix Enterprises" : $"For {company.CompanyName}");
        vm.InvoicePrinting.BillFooterNote = ResolveValue("BillFooterNote", isSystemScope ? "Thank you for your business! Visit us again." : (company.BillFooterNote ?? "Thank you for your business! Visit us again."));

        // 9. Notification
        vm.Notification.EmailEnabled = bool.TryParse(ResolveValue("EmailEnabled", "false"), out var ee) ? ee : false;
        vm.Notification.SmtpHost = ResolveValue("SmtpHost", "smtp.gmail.com");
        vm.Notification.SmtpPort = int.TryParse(ResolveValue("SmtpPort", "587"), out var sp) ? sp : 587;
        vm.Notification.SmtpUsername = ResolveValue("SmtpUsername", "notifications@vmrqubrix.com");
        vm.Notification.SmtpPassword = ""; // Never echo raw secrets back to HTML form value
        vm.Notification.SmtpEnableSsl = bool.TryParse(ResolveValue("SmtpEnableSsl", "true"), out var ses) ? ses : true;
        vm.Notification.SenderDisplayName = ResolveValue("SenderDisplayName", isSystemScope ? "VMR Qubrix ERP" : $"{company.CompanyName} ERP");
        vm.Notification.SenderEmail = ResolveValue("SenderEmail", isSystemScope ? "no-reply@vmrqubrix.com" : (company.Email ?? "no-reply@vmrqubrix.com"));
        vm.Notification.SendInvoiceEmailToCustomer = bool.TryParse(ResolveValue("SendInvoiceEmailToCustomer", "false"), out var siet) ? siet : false;
        vm.Notification.SendReceiptEmailToCustomer = bool.TryParse(ResolveValue("SendReceiptEmailToCustomer", "false"), out var sret) ? sret : false;
        vm.Notification.SendDailySummaryEmail = bool.TryParse(ResolveValue("SendDailySummaryEmail", "false"), out var sdse) ? sdse : false;
        vm.Notification.AdminNotificationEmails = ResolveValue("AdminNotificationEmails", isSystemScope ? "admin@vmrqubrix.com" : (company.Email ?? "admin@vmrqubrix.com"));
        vm.Notification.LowStockEmailAlerts = bool.TryParse(ResolveValue("LowStockEmailAlerts", "false"), out var lsea) ? lsea : false;
        vm.Notification.SmsGatewayEnabled = bool.TryParse(ResolveValue("SmsGatewayEnabled", "false"), out var sge) ? sge : false;
        vm.Notification.SmsApiKey = ""; // Never echo raw secrets back to HTML form value

        // 10. Security & Approval
        vm.SecurityApproval.TwoFactorAuthEnforced = bool.TryParse(ResolveValue("TwoFactorAuthEnforced", "false"), out var tfa) ? tfa : false;
        vm.SecurityApproval.SessionTimeoutMinutes = int.TryParse(ResolveValue("SessionTimeoutMinutes", "30"), out var stm) ? stm : 30;
        vm.SecurityApproval.PasswordExpiryDays = int.TryParse(ResolveValue("PasswordExpiryDays", "0"), out var ped) ? ped : 0;
        vm.SecurityApproval.MinPasswordLength = int.TryParse(ResolveValue("MinPasswordLength", "6"), out var mpl) ? mpl : 6;
        vm.SecurityApproval.MaxFailedLoginAttempts = int.TryParse(ResolveValue("MaxFailedLoginAttempts", "5"), out var mfla) ? mfla : 5;
        vm.SecurityApproval.AccountLockoutMinutes = int.TryParse(ResolveValue("AccountLockoutMinutes", "15"), out var alm) ? alm : 15;
        vm.SecurityApproval.RequireDiscountApproval = bool.TryParse(ResolveValue("RequireDiscountApproval", "true"), out var rda) ? rda : true;
        vm.SecurityApproval.DiscountApprovalThreshold = decimal.TryParse(ResolveValue("DiscountApprovalThreshold", "10.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var dat) ? dat : 10.00m;
        vm.SecurityApproval.InvoiceDeletionPermission = ResolveValue("InvoiceDeletionPermission", "Only Super Admin");
        vm.SecurityApproval.PoApprovalThresholdAmount = decimal.TryParse(ResolveValue("PoApprovalThresholdAmount", "100000.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var pot) ? pot : 100000.00m;
        vm.SecurityApproval.RequireStockAdjustmentApproval = bool.TryParse(ResolveValue("RequireStockAdjustmentApproval", "false"), out var rsaa) ? rsaa : false;
        vm.SecurityApproval.LogScreenNavigationActivity = bool.TryParse(ResolveValue("LogScreenNavigationActivity", "true"), out var lsna) ? lsna : true;

        // 11. Barcode & Product
        vm.BarcodeProduct.EnableBarcodeModule = bool.TryParse(ResolveValue("EnableBarcodeModule", "true"), out var ebm) ? ebm : true;
        vm.BarcodeProduct.DefaultBarcodeFormat = ResolveValue("DefaultBarcodeFormat", "Code 128");
        vm.BarcodeProduct.AutoGenerateBarcode = bool.TryParse(ResolveValue("AutoGenerateBarcode", "true"), out var agb) ? agb : true;
        vm.BarcodeProduct.BarcodePrefix = ResolveValue("BarcodePrefix", "PRD");
        vm.BarcodeProduct.AllowMultipleBarcodes = bool.TryParse(ResolveValue("AllowMultipleBarcodes", "true"), out var amb) ? amb : true;
        vm.BarcodeProduct.EnablePosBarcodeScanning = bool.TryParse(ResolveValue("EnablePosBarcodeScanning", "true"), out var epbs) ? epbs : true;
        vm.BarcodeProduct.EnableCameraScanning = bool.TryParse(ResolveValue("EnableCameraScanning", "true"), out var ecs) ? ecs : true;
        vm.BarcodeProduct.AllowUnknownBarcodeRegistration = bool.TryParse(ResolveValue("AllowUnknownBarcodeRegistration", "true"), out var aubr) ? aubr : true;
        vm.BarcodeProduct.AllowDuplicateBarcodes = bool.TryParse(ResolveValue("AllowDuplicateBarcodes", "false"), out var adb) ? adb : false;
        vm.BarcodeProduct.ProductCodePrefix = ResolveValue("ProductCodePrefix", "P-");
        vm.BarcodeProduct.ProductCodePadding = int.TryParse(ResolveValue("ProductCodePadding", "5"), out var pcp) ? pcp : 5;
        vm.BarcodeProduct.DefaultUnitOfMeasure = ResolveValue("DefaultUnitOfMeasure", "PCS");
        vm.BarcodeProduct.RequireProductImage = bool.TryParse(ResolveValue("RequireProductImage", "false"), out var rpi) ? rpi : false;
        vm.BarcodeProduct.WeighingScaleIntegration = bool.TryParse(ResolveValue("WeighingScaleIntegration", "false"), out var wsi) ? wsi : false;
        vm.BarcodeProduct.BarcodeLabelSize = ResolveValue("BarcodeLabelSize", "50x25mm");

        // 12. Loyalty & Rewards
        vm.LoyaltyRewards.LoyaltyProgramEnabled = bool.TryParse(ResolveValue("LoyaltyProgramEnabled", "false"), out var lpe) ? lpe : false;
        vm.LoyaltyRewards.PointsPerHundredSpent = decimal.TryParse(ResolveValue("PointsPerHundredSpent", "1.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var pphs) ? pphs : 1.00m;
        vm.LoyaltyRewards.PointRedemptionValue = decimal.TryParse(ResolveValue("PointRedemptionValue", "1.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var prv) ? prv : 1.00m;
        vm.LoyaltyRewards.MinPointsToRedeem = int.TryParse(ResolveValue("MinPointsToRedeem", "100"), out var mpr) ? mpr : 100;
        vm.LoyaltyRewards.MaxRedemptionDiscountPercent = decimal.TryParse(ResolveValue("MaxRedemptionDiscountPercent", "50.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var mrdp) ? mrdp : 50.00m;
        vm.LoyaltyRewards.PointsValidityMonths = int.TryParse(ResolveValue("PointsValidityMonths", "12"), out var pvm) ? pvm : 12;
        vm.LoyaltyRewards.EarnPointsOnDiscountedItems = bool.TryParse(ResolveValue("EarnPointsOnDiscountedItems", "false"), out var epd) ? epd : false;
        vm.LoyaltyRewards.BirthdayBonusPoints = int.TryParse(ResolveValue("BirthdayBonusPoints", "50"), out var bbp) ? bbp : 50;

        // 13. Shift & Cash
        vm.ShiftCash.PosShiftManagementEnabled = bool.TryParse(ResolveValue("PosShiftManagementEnabled", "false"), out var psme) ? psme : false;
        vm.ShiftCash.MandatoryOpeningCashEntry = bool.TryParse(ResolveValue("MandatoryOpeningCashEntry", "true"), out var moce) ? moce : true;
        vm.ShiftCash.CashDrawerLimitAlert = decimal.TryParse(ResolveValue("CashDrawerLimitAlert", "25000.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var cdla) ? cdla : 25000.00m;
        vm.ShiftCash.BlindCashReconciliation = bool.TryParse(ResolveValue("BlindCashReconciliation", "true"), out var bcr) ? bcr : true;
        vm.ShiftCash.PrintShiftHandoverReport = bool.TryParse(ResolveValue("PrintShiftHandoverReport", "true"), out var pshr) ? pshr : true;
        vm.ShiftCash.MaxAllowedCashVariance = decimal.TryParse(ResolveValue("MaxAllowedCashVariance", "100.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out var macv) ? macv : 100.00m;
        vm.ShiftCash.AutoContraOnShiftClose = bool.TryParse(ResolveValue("AutoContraOnShiftClose", "false"), out var acsc) ? acsc : false;

        // 14. System Preferences
        vm.SystemPreferences.DefaultLanguage = ResolveValue("DefaultLanguage", "en-US (English)");
        vm.SystemPreferences.DateFormat = ResolveValue("DateFormat", "DD/MM/YYYY");
        vm.SystemPreferences.TimeFormat = ResolveValue("TimeFormat", "12-Hour (hh:mm AM/PM)");
        vm.SystemPreferences.CurrencyCode = ResolveValue("CurrencyCode", isSystemScope ? "INR" : (company.Currency ?? "INR"));
        vm.SystemPreferences.CurrencySymbol = ResolveValue("CurrencySymbol", "₹");
        vm.SystemPreferences.CurrencyDecimalPlaces = int.TryParse(ResolveValue("CurrencyDecimalPlaces", "2"), out var cdp) ? cdp : 2;
        vm.SystemPreferences.QuantityDecimalPlaces = int.TryParse(ResolveValue("QuantityDecimalPlaces", "2"), out var qdp) ? qdp : 2;
        vm.SystemPreferences.DefaultViewMode = ResolveValue("DefaultViewMode", "Simple Mode");
        vm.SystemPreferences.DefaultTheme = ResolveValue("DefaultTheme", "Light Mode");
        vm.SystemPreferences.DefaultPageSize = int.TryParse(ResolveValue("DefaultPageSize", "25"), out var dps) ? dps : 25;
        vm.SystemPreferences.DashboardRefreshIntervalSeconds = int.TryParse(ResolveValue("DashboardRefreshIntervalSeconds", "60"), out var dris) ? dris : 60;
    }

    private static string NormalizeLineEndings(string? value)
        => (value ?? "").Replace("\r\n", "\n").Replace("\r", "\n");

    private static bool SettingValuesEqual(string? existingValue, string? incomingValue)
        => string.Equals(NormalizeLineEndings(existingValue), NormalizeLineEndings(incomingValue), StringComparison.Ordinal);

    private static Dictionary<string, Dictionary<string, string>> ExtractSettingValues(MasterSettingsViewModel model)
    {
        return new Dictionary<string, Dictionary<string, string>>
        {
            ["CompanyBranch"] = new()
            {
                ["MultiBranchEnabled"] = model.CompanyBranch.MultiBranchEnabled.ToString().ToLower(),
                ["DefaultBranchId"] = model.CompanyBranch.DefaultBranchId?.ToString() ?? "",
                ["BranchCodePrefix"] = (model.CompanyBranch.BranchCodePrefix ?? "BR-").Trim(),
                ["AutoApproveBranchTransfers"] = model.CompanyBranch.AutoApproveBranchTransfers.ToString().ToLower(),
                ["AutoReceiveBranchTransfers"] = model.CompanyBranch.AutoReceiveBranchTransfers.ToString().ToLower(),
                ["BranchSpecificPricing"] = model.CompanyBranch.BranchSpecificPricing.ToString().ToLower(),
                ["BranchSpecificDocumentPrefixes"] = model.CompanyBranch.BranchSpecificDocumentPrefixes.ToString().ToLower(),
                ["CentralizedCustomerSharing"] = model.CompanyBranch.CentralizedCustomerSharing.ToString().ToLower()
            },
            ["GstTax"] = new()
            {
                ["GstEnabled"] = model.GstTax.GstEnabled.ToString().ToLower(),
                ["DefaultGstRate"] = model.GstTax.DefaultGstRate.ToString("0.00", CultureInfo.InvariantCulture),
                ["CompositionScheme"] = model.GstTax.CompositionScheme.ToString().ToLower(),
                ["ReverseChargeMechanism"] = model.GstTax.ReverseChargeMechanism.ToString().ToLower(),
                ["TaxInclusivePricing"] = model.GstTax.TaxInclusivePricing.ToString().ToLower(),
                ["EWayBillThreshold"] = model.GstTax.EWayBillThreshold.ToString("0.00", CultureInfo.InvariantCulture),
                ["EInvoiceThreshold"] = model.GstTax.EInvoiceThreshold.ToString("0.00", CultureInfo.InvariantCulture),
                ["DefaultHsnCode"] = (model.GstTax.DefaultHsnCode ?? "8471").Trim(),
                ["PrintHsnSummary"] = model.GstTax.PrintHsnSummary.ToString().ToLower(),
                ["ValidateCustomerGstin"] = model.GstTax.ValidateCustomerGstin.ToString().ToLower(),
                ["AutoDetectGstType"] = model.GstTax.AutoDetectGstType.ToString().ToLower()
            },
            ["DocumentNumbering"] = new()
            {
                ["SalesInvoicePrefix"] = (model.DocumentNumbering.SalesInvoicePrefix ?? "INV-").Trim(),
                ["SalesInvoiceSuffix"] = (model.DocumentNumbering.SalesInvoiceSuffix ?? "").Trim(),
                ["SalesInvoicePadding"] = model.DocumentNumbering.SalesInvoicePadding.ToString(),
                ["SalesInvoiceNextNumber"] = model.DocumentNumbering.SalesInvoiceNextNumber.ToString(),
                ["ResetFrequency"] = model.DocumentNumbering.ResetFrequency ?? "Never",
                ["QuotationPrefix"] = (model.DocumentNumbering.QuotationPrefix ?? "QTN-").Trim(),
                ["QuotationNextNumber"] = model.DocumentNumbering.QuotationNextNumber.ToString(),
                ["SalesOrderPrefix"] = (model.DocumentNumbering.SalesOrderPrefix ?? "SO-").Trim(),
                ["SalesOrderNextNumber"] = model.DocumentNumbering.SalesOrderNextNumber.ToString(),
                ["DeliveryChallanPrefix"] = (model.DocumentNumbering.DeliveryChallanPrefix ?? "DC-").Trim(),
                ["DeliveryChallanNextNumber"] = model.DocumentNumbering.DeliveryChallanNextNumber.ToString(),
                ["PurchaseOrderPrefix"] = (model.DocumentNumbering.PurchaseOrderPrefix ?? "PO-").Trim(),
                ["PurchaseOrderNextNumber"] = model.DocumentNumbering.PurchaseOrderNextNumber.ToString(),
                ["PurchaseInvoicePrefix"] = (model.DocumentNumbering.PurchaseInvoicePrefix ?? "PINV-").Trim(),
                ["PurchaseInvoiceNextNumber"] = model.DocumentNumbering.PurchaseInvoiceNextNumber.ToString(),
                ["ReceiptVoucherPrefix"] = (model.DocumentNumbering.ReceiptVoucherPrefix ?? "RV-").Trim(),
                ["ReceiptVoucherNextNumber"] = model.DocumentNumbering.ReceiptVoucherNextNumber.ToString(),
                ["PaymentVoucherPrefix"] = (model.DocumentNumbering.PaymentVoucherPrefix ?? "PV-").Trim(),
                ["PaymentVoucherNextNumber"] = model.DocumentNumbering.PaymentVoucherNextNumber.ToString(),
                ["EnforceConcurrencyLocking"] = model.DocumentNumbering.EnforceConcurrencyLocking.ToString().ToLower(),
                ["AllowManualNumberOverride"] = model.DocumentNumbering.AllowManualNumberOverride.ToString().ToLower()
            },
            ["Inventory"] = new()
            {
                ["AllowNegativeStock"] = model.Inventory.AllowNegativeStock.ToString().ToLower(),
                ["ValuationMethod"] = model.Inventory.ValuationMethod ?? "FIFO",
                ["LowStockThreshold"] = model.Inventory.LowStockThreshold.ToString("0.00", CultureInfo.InvariantCulture),
                ["EnableLowStockAlerts"] = model.Inventory.EnableLowStockAlerts.ToString().ToLower(),
                ["BatchTrackingEnabled"] = model.Inventory.BatchTrackingEnabled.ToString().ToLower(),
                ["ExpiryTrackingEnabled"] = model.Inventory.ExpiryTrackingEnabled.ToString().ToLower(),
                ["PreventExpiredProductSale"] = model.Inventory.PreventExpiredProductSale.ToString().ToLower(),
                ["SerialNumberTrackingEnabled"] = model.Inventory.SerialNumberTrackingEnabled.ToString().ToLower(),
                ["DefaultSalesWarehouseId"] = model.Inventory.DefaultSalesWarehouseId?.ToString() ?? "",
                ["ReserveStockOnOrder"] = model.Inventory.ReserveStockOnOrder.ToString().ToLower(),
                ["StockVerificationTolerancePercent"] = model.Inventory.StockVerificationTolerancePercent.ToString("0.00", CultureInfo.InvariantCulture)
            },
            ["PricingDiscount"] = new()
            {
                ["EnforceMrpCap"] = model.PricingDiscount.EnforceMrpCap.ToString().ToLower(),
                ["AllowItemDiscounts"] = model.PricingDiscount.AllowItemDiscounts.ToString().ToLower(),
                ["AllowBillDiscounts"] = model.PricingDiscount.AllowBillDiscounts.ToString().ToLower(),
                ["MaxDiscountWithoutApproval"] = model.PricingDiscount.MaxDiscountWithoutApproval.ToString("0.00", CultureInfo.InvariantCulture),
                ["EnablePriceLists"] = model.PricingDiscount.EnablePriceLists.ToString().ToLower(),
                ["RoundingMethod"] = model.PricingDiscount.RoundingMethod ?? "Normal",
                ["MinGrossProfitMarginWarn"] = model.PricingDiscount.MinGrossProfitMarginWarn.ToString("0.00", CultureInfo.InvariantCulture),
                ["AllowSellBelowCost"] = model.PricingDiscount.AllowSellBelowCost.ToString().ToLower()
            },
            ["Payment"] = new()
            {
                ["DefaultPaymentMode"] = model.Payment.DefaultPaymentMode ?? "Cash",
                ["AllowSplitPayments"] = model.Payment.AllowSplitPayments.ToString().ToLower(),
                ["DefaultPaymentTerms"] = model.Payment.DefaultPaymentTerms ?? "Immediate",
                ["EnableUpiQrCode"] = model.Payment.EnableUpiQrCode.ToString().ToLower(),
                ["UpiVpaId"] = (model.Payment.UpiVpaId ?? "").Trim(),
                ["UpiPayeeName"] = (model.Payment.UpiPayeeName ?? "").Trim(),
                ["ShowBankDetailsOnInvoice"] = model.Payment.ShowBankDetailsOnInvoice.ToString().ToLower(),
                ["AutoGenerateReceiptVoucher"] = model.Payment.AutoGenerateReceiptVoucher.ToString().ToLower()
            },
            ["CustomerSupplier"] = new()
            {
                ["CreditLimitEnforcement"] = model.CustomerSupplier.CreditLimitEnforcement ?? "Warning Only",
                ["DefaultCustomerCreditLimit"] = model.CustomerSupplier.DefaultCustomerCreditLimit.ToString("0.00", CultureInfo.InvariantCulture),
                ["DefaultCustomerCreditDays"] = model.CustomerSupplier.DefaultCustomerCreditDays.ToString(),
                ["MandatoryPanThreshold"] = model.CustomerSupplier.MandatoryPanThreshold.ToString("0.00", CultureInfo.InvariantCulture),
                ["RequireCustomerPhone"] = model.CustomerSupplier.RequireCustomerPhone.ToString().ToLower(),
                ["AllowDuplicateCustomerMobile"] = model.CustomerSupplier.AllowDuplicateCustomerMobile.ToString().ToLower(),
                ["CustomerCodePrefix"] = (model.CustomerSupplier.CustomerCodePrefix ?? "CUST-").Trim(),
                ["SupplierCodePrefix"] = (model.CustomerSupplier.SupplierCodePrefix ?? "SUPP-").Trim(),
                ["EnableSupplierRating"] = model.CustomerSupplier.EnableSupplierRating.ToString().ToLower()
            },
            ["InvoicePrinting"] = new()
            {
                ["InvoiceTemplate"] = model.InvoicePrinting.InvoiceTemplate ?? "Standard",
                ["PaperSize"] = model.InvoicePrinting.PaperSize ?? "A4",
                ["PrintOrientation"] = model.InvoicePrinting.PrintOrientation ?? "Portrait",
                ["PrintCompanyLogo"] = model.InvoicePrinting.PrintCompanyLogo.ToString().ToLower(),
                ["WatermarkType"] = model.InvoicePrinting.WatermarkType ?? "None",
                ["PrintCopies"] = model.InvoicePrinting.PrintCopies ?? "1 (Original)",
                ["ShowTermsAndConditions"] = model.InvoicePrinting.ShowTermsAndConditions.ToString().ToLower(),
                ["TermsAndConditions"] = NormalizeLineEndings(model.InvoicePrinting.TermsAndConditions),
                ["InvoiceHeaderTitle"] = (model.InvoicePrinting.InvoiceHeaderTitle ?? "TAX INVOICE").Trim(),
                ["ShowHsnColumn"] = model.InvoicePrinting.ShowHsnColumn.ToString().ToLower(),
                ["ShowCustomerBalanceInFooter"] = model.InvoicePrinting.ShowCustomerBalanceInFooter.ToString().ToLower(),
                ["AuthorizedSignatoryLabel"] = (model.InvoicePrinting.AuthorizedSignatoryLabel ?? "Authorized Signatory").Trim(),
                ["BillFooterNote"] = NormalizeLineEndings(model.InvoicePrinting.BillFooterNote)
            },
            ["Notification"] = new()
            {
                ["EmailEnabled"] = model.Notification.EmailEnabled.ToString().ToLower(),
                ["SmtpHost"] = (model.Notification.SmtpHost ?? "smtp.gmail.com").Trim(),
                ["SmtpPort"] = model.Notification.SmtpPort.ToString(),
                ["SmtpUsername"] = (model.Notification.SmtpUsername ?? "").Trim(),
                ["SmtpPassword"] = model.Notification.SmtpPassword ?? "",
                ["SmtpEnableSsl"] = model.Notification.SmtpEnableSsl.ToString().ToLower(),
                ["SenderDisplayName"] = (model.Notification.SenderDisplayName ?? "").Trim(),
                ["SenderEmail"] = (model.Notification.SenderEmail ?? "").Trim(),
                ["SendInvoiceEmailToCustomer"] = model.Notification.SendInvoiceEmailToCustomer.ToString().ToLower(),
                ["SendReceiptEmailToCustomer"] = model.Notification.SendReceiptEmailToCustomer.ToString().ToLower(),
                ["SendDailySummaryEmail"] = model.Notification.SendDailySummaryEmail.ToString().ToLower(),
                ["AdminNotificationEmails"] = (model.Notification.AdminNotificationEmails ?? "").Trim(),
                ["LowStockEmailAlerts"] = model.Notification.LowStockEmailAlerts.ToString().ToLower(),
                ["SmsGatewayEnabled"] = model.Notification.SmsGatewayEnabled.ToString().ToLower(),
                ["SmsApiKey"] = (model.Notification.SmsApiKey ?? "").Trim()
            },
            ["SecurityApproval"] = new()
            {
                ["TwoFactorAuthEnforced"] = model.SecurityApproval.TwoFactorAuthEnforced.ToString().ToLower(),
                ["SessionTimeoutMinutes"] = model.SecurityApproval.SessionTimeoutMinutes.ToString(),
                ["PasswordExpiryDays"] = model.SecurityApproval.PasswordExpiryDays.ToString(),
                ["MinPasswordLength"] = model.SecurityApproval.MinPasswordLength.ToString(),
                ["MaxFailedLoginAttempts"] = model.SecurityApproval.MaxFailedLoginAttempts.ToString(),
                ["AccountLockoutMinutes"] = model.SecurityApproval.AccountLockoutMinutes.ToString(),
                ["RequireDiscountApproval"] = model.SecurityApproval.RequireDiscountApproval.ToString().ToLower(),
                ["DiscountApprovalThreshold"] = model.SecurityApproval.DiscountApprovalThreshold.ToString("0.00", CultureInfo.InvariantCulture),
                ["InvoiceDeletionPermission"] = model.SecurityApproval.InvoiceDeletionPermission ?? "Only Super Admin",
                ["PoApprovalThresholdAmount"] = model.SecurityApproval.PoApprovalThresholdAmount.ToString("0.00", CultureInfo.InvariantCulture),
                ["RequireStockAdjustmentApproval"] = model.SecurityApproval.RequireStockAdjustmentApproval.ToString().ToLower(),
                ["LogScreenNavigationActivity"] = model.SecurityApproval.LogScreenNavigationActivity.ToString().ToLower()
            },
            ["BarcodeProduct"] = new()
            {
                ["EnableBarcodeModule"] = model.BarcodeProduct.EnableBarcodeModule.ToString().ToLower(),
                ["DefaultBarcodeFormat"] = model.BarcodeProduct.DefaultBarcodeFormat ?? "Code 128",
                ["AutoGenerateBarcode"] = model.BarcodeProduct.AutoGenerateBarcode.ToString().ToLower(),
                ["BarcodePrefix"] = (model.BarcodeProduct.BarcodePrefix ?? "PRD").Trim(),
                ["AllowMultipleBarcodes"] = model.BarcodeProduct.AllowMultipleBarcodes.ToString().ToLower(),
                ["EnablePosBarcodeScanning"] = model.BarcodeProduct.EnablePosBarcodeScanning.ToString().ToLower(),
                ["EnableCameraScanning"] = model.BarcodeProduct.EnableCameraScanning.ToString().ToLower(),
                ["AllowUnknownBarcodeRegistration"] = model.BarcodeProduct.AllowUnknownBarcodeRegistration.ToString().ToLower(),
                ["AllowDuplicateBarcodes"] = model.BarcodeProduct.AllowDuplicateBarcodes.ToString().ToLower(),
                ["ProductCodePrefix"] = (model.BarcodeProduct.ProductCodePrefix ?? "P-").Trim(),
                ["ProductCodePadding"] = model.BarcodeProduct.ProductCodePadding.ToString(),
                ["DefaultUnitOfMeasure"] = model.BarcodeProduct.DefaultUnitOfMeasure ?? "PCS",
                ["RequireProductImage"] = model.BarcodeProduct.RequireProductImage.ToString().ToLower(),
                ["WeighingScaleIntegration"] = model.BarcodeProduct.WeighingScaleIntegration.ToString().ToLower(),
                ["BarcodeLabelSize"] = model.BarcodeProduct.BarcodeLabelSize ?? "50x25mm"
            },
            ["LoyaltyRewards"] = new()
            {
                ["LoyaltyProgramEnabled"] = model.LoyaltyRewards.LoyaltyProgramEnabled.ToString().ToLower(),
                ["PointsPerHundredSpent"] = model.LoyaltyRewards.PointsPerHundredSpent.ToString("0.00", CultureInfo.InvariantCulture),
                ["PointRedemptionValue"] = model.LoyaltyRewards.PointRedemptionValue.ToString("0.00", CultureInfo.InvariantCulture),
                ["MinPointsToRedeem"] = model.LoyaltyRewards.MinPointsToRedeem.ToString(),
                ["MaxRedemptionDiscountPercent"] = model.LoyaltyRewards.MaxRedemptionDiscountPercent.ToString("0.00", CultureInfo.InvariantCulture),
                ["PointsValidityMonths"] = model.LoyaltyRewards.PointsValidityMonths.ToString(),
                ["EarnPointsOnDiscountedItems"] = model.LoyaltyRewards.EarnPointsOnDiscountedItems.ToString().ToLower(),
                ["BirthdayBonusPoints"] = model.LoyaltyRewards.BirthdayBonusPoints.ToString()
            },
            ["ShiftCash"] = new()
            {
                ["PosShiftManagementEnabled"] = model.ShiftCash.PosShiftManagementEnabled.ToString().ToLower(),
                ["MandatoryOpeningCashEntry"] = model.ShiftCash.MandatoryOpeningCashEntry.ToString().ToLower(),
                ["CashDrawerLimitAlert"] = model.ShiftCash.CashDrawerLimitAlert.ToString("0.00", CultureInfo.InvariantCulture),
                ["BlindCashReconciliation"] = model.ShiftCash.BlindCashReconciliation.ToString().ToLower(),
                ["PrintShiftHandoverReport"] = model.ShiftCash.PrintShiftHandoverReport.ToString().ToLower(),
                ["MaxAllowedCashVariance"] = model.ShiftCash.MaxAllowedCashVariance.ToString("0.00", CultureInfo.InvariantCulture),
                ["AutoContraOnShiftClose"] = model.ShiftCash.AutoContraOnShiftClose.ToString().ToLower()
            },
            ["SystemPreferences"] = new()
            {
                ["DefaultLanguage"] = model.SystemPreferences.DefaultLanguage ?? "en-US (English)",
                ["DateFormat"] = model.SystemPreferences.DateFormat ?? "DD/MM/YYYY",
                ["TimeFormat"] = model.SystemPreferences.TimeFormat ?? "12-Hour (hh:mm AM/PM)",
                ["CurrencyCode"] = (model.SystemPreferences.CurrencyCode ?? "INR").Trim(),
                ["CurrencySymbol"] = (model.SystemPreferences.CurrencySymbol ?? "₹").Trim(),
                ["CurrencyDecimalPlaces"] = model.SystemPreferences.CurrencyDecimalPlaces.ToString(),
                ["QuantityDecimalPlaces"] = model.SystemPreferences.QuantityDecimalPlaces.ToString(),
                ["DefaultViewMode"] = model.SystemPreferences.DefaultViewMode ?? "Simple Mode",
                ["DefaultTheme"] = model.SystemPreferences.DefaultTheme ?? "Light Mode",
                ["DefaultPageSize"] = model.SystemPreferences.DefaultPageSize.ToString(),
                ["DashboardRefreshIntervalSeconds"] = model.SystemPreferences.DashboardRefreshIntervalSeconds.ToString()
            }
        };
    }

    private static List<SettingDefinition> GetDefaultSettingsDefinitions()
    {
        return new List<SettingDefinition>
        {
            // 1. Company & Branch
            new("CompanyBranch", "MultiBranchEnabled", "true", "Boolean", "Enable multi-branch operational mode", false),
            new("CompanyBranch", "DefaultBranchId", "", "Integer", "Default branch ID for user assignment", false),
            new("CompanyBranch", "BranchCodePrefix", "BR-", "String", "Prefix for automatic branch numbering", false),
            new("CompanyBranch", "AutoApproveBranchTransfers", "false", "Boolean", "Automatically approve inter-branch stock transfers", true),
            new("CompanyBranch", "AutoReceiveBranchTransfers", "false", "Boolean", "Automatically receive transit stock at destination branch", true),
            new("CompanyBranch", "BranchSpecificPricing", "false", "Boolean", "Allow individual branch product pricing overrides", true),
            new("CompanyBranch", "BranchSpecificDocumentPrefixes", "false", "Boolean", "Use branch specific invoice and voucher series prefixes", true),
            new("CompanyBranch", "CentralizedCustomerSharing", "true", "Boolean", "Share customer master records across all branches", true),

            // 2. GST & Tax
            new("GstTax", "GstEnabled", "true", "Boolean", "Enable Goods & Services Tax calculations", false),
            new("GstTax", "DefaultGstRate", "18.00", "Decimal", "Default tax percentage for new items", false),
            new("GstTax", "CompositionScheme", "false", "Boolean", "Registered under GST Composition Scheme", true),
            new("GstTax", "ReverseChargeMechanism", "false", "Boolean", "RCM applicability by default", true),
            new("GstTax", "TaxInclusivePricing", "false", "Boolean", "Selling prices include GST by default", false),
            new("GstTax", "EWayBillThreshold", "50000.00", "Decimal", "Minimum consignment value requiring E-Way bill", true),
            new("GstTax", "EInvoiceThreshold", "5000000.00", "Decimal", "Annual turnover threshold requiring E-Invoicing", true),
            new("GstTax", "DefaultHsnCode", "8471", "String", "Default HSN or SAC code for products", false),
            new("GstTax", "PrintHsnSummary", "true", "Boolean", "Print HSN summary breakdown table on invoice", false),
            new("GstTax", "ValidateCustomerGstin", "true", "Boolean", "Verify customer GSTIN structure before invoice creation", true),
            new("GstTax", "AutoDetectGstType", "true", "Boolean", "Auto calculate IGST vs CGST/SGST based on company and customer states", false),

            // 3. Document Numbering
            new("DocumentNumbering", "SalesInvoicePrefix", "INV-", "String", "Prefix for sales invoice numbers", false),
            new("DocumentNumbering", "SalesInvoiceSuffix", "", "String", "Suffix for sales invoice numbers", true),
            new("DocumentNumbering", "SalesInvoicePadding", "6", "Integer", "Zero padding digits for invoice sequence", false),
            new("DocumentNumbering", "SalesInvoiceNextNumber", "1", "Integer", "Next number for sales invoices", false),
            new("DocumentNumbering", "ResetFrequency", "Never", "String", "Numbering series reset frequency (Never, Yearly, Monthly)", true),
            new("DocumentNumbering", "QuotationPrefix", "QTN-", "String", "Prefix for sales quotation numbers", false),
            new("DocumentNumbering", "QuotationNextNumber", "1", "Integer", "Next number for quotations", false),
            new("DocumentNumbering", "SalesOrderPrefix", "SO-", "String", "Prefix for sales order numbers", false),
            new("DocumentNumbering", "SalesOrderNextNumber", "1", "Integer", "Next number for sales orders", false),
            new("DocumentNumbering", "DeliveryChallanPrefix", "DC-", "String", "Prefix for delivery challans", false),
            new("DocumentNumbering", "DeliveryChallanNextNumber", "1", "Integer", "Next number for delivery challans", false),
            new("DocumentNumbering", "PurchaseOrderPrefix", "PO-", "String", "Prefix for purchase orders", false),
            new("DocumentNumbering", "PurchaseOrderNextNumber", "1", "Integer", "Next number for purchase orders", false),
            new("DocumentNumbering", "PurchaseInvoicePrefix", "PINV-", "String", "Prefix for purchase invoices", false),
            new("DocumentNumbering", "PurchaseInvoiceNextNumber", "1", "Integer", "Next number for purchase invoices", false),
            new("DocumentNumbering", "ReceiptVoucherPrefix", "RV-", "String", "Prefix for receipt vouchers", false),
            new("DocumentNumbering", "ReceiptVoucherNextNumber", "1", "Integer", "Next number for receipt vouchers", false),
            new("DocumentNumbering", "PaymentVoucherPrefix", "PV-", "String", "Prefix for payment vouchers", false),
            new("DocumentNumbering", "PaymentVoucherNextNumber", "1", "Integer", "Next number for payment vouchers", false),
            new("DocumentNumbering", "EnforceConcurrencyLocking", "true", "Boolean", "Enforce concurrency-safe database row locking during number generation", true),
            new("DocumentNumbering", "AllowManualNumberOverride", "false", "Boolean", "Allow authorized users to manually override document numbers", true),

            // 4. Inventory
            new("Inventory", "AllowNegativeStock", "false", "Boolean", "Allow billing and dispatch when inventory stock is zero or negative", false),
            new("Inventory", "ValuationMethod", "FIFO", "String", "Stock valuation algorithm (FIFO, Weighted Average, LIFO)", false),
            new("Inventory", "LowStockThreshold", "5.00", "Decimal", "Stock quantity threshold triggering low stock alerts", false),
            new("Inventory", "EnableLowStockAlerts", "true", "Boolean", "Show live alert badges on low stock products", false),
            new("Inventory", "BatchTrackingEnabled", "true", "Boolean", "Track products by production batch numbers", true),
            new("Inventory", "ExpiryTrackingEnabled", "true", "Boolean", "Track and validate product expiration dates", true),
            new("Inventory", "PreventExpiredProductSale", "true", "Boolean", "Block billing of batches past expiration date", false),
            new("Inventory", "SerialNumberTrackingEnabled", "false", "Boolean", "Track individual product serial numbers", true),
            new("Inventory", "DefaultSalesWarehouseId", "", "Integer", "Default warehouse source for sales dispatches", false),
            new("Inventory", "ReserveStockOnOrder", "true", "Boolean", "Reserve physical stock on confirmed sales order", true),
            new("Inventory", "StockVerificationTolerancePercent", "1.00", "Decimal", "Physical audit variance tolerance percentage", true),

            // 5. Pricing & Discounts
            new("PricingDiscount", "EnforceMrpCap", "true", "Boolean", "Prevent selling price from exceeding Maximum Retail Price (MRP)", false),
            new("PricingDiscount", "AllowItemDiscounts", "true", "Boolean", "Allow discount percentages or amounts on individual invoice line items", false),
            new("PricingDiscount", "AllowBillDiscounts", "true", "Boolean", "Allow discount on entire invoice grand total", false),
            new("PricingDiscount", "MaxDiscountWithoutApproval", "15.00", "Decimal", "Maximum allowed discount percentage before manager authorization is needed", false),
            new("PricingDiscount", "EnablePriceLists", "false", "Boolean", "Enable multiple tiered price lists (Retail, Wholesale, Distributor)", true),
            new("PricingDiscount", "RoundingMethod", "Normal", "String", "Grand total round-off method (None, Normal, AlwaysUp, AlwaysDown)", false),
            new("PricingDiscount", "MinGrossProfitMarginWarn", "5.00", "Decimal", "Warn salesperson when gross margin falls below this percent", true),
            new("PricingDiscount", "AllowSellBelowCost", "false", "Boolean", "Allow sale when price is lower than purchase cost", true),

            // 6. Payment
            new("Payment", "DefaultPaymentMode", "Cash", "String", "Default payment mode selected on new invoices", false),
            new("Payment", "AllowSplitPayments", "true", "Boolean", "Allow customer to pay via multiple modes for single invoice", true),
            new("Payment", "DefaultPaymentTerms", "Immediate", "String", "Default credit duration terms (Immediate, Net 15, Net 30, Net 45, Net 60)", false),
            new("Payment", "EnableUpiQrCode", "true", "Boolean", "Print dynamic Bharat UPI QR code on invoice for instant payment", false),
            new("Payment", "UpiVpaId", "billing@vmrqubrix", "String", "Merchant UPI Virtual Payment Address (VPA)", false),
            new("Payment", "UpiPayeeName", "VMR Qubrix Enterprises", "String", "Merchant registered business name for UPI transactions", true),
            new("Payment", "ShowBankDetailsOnInvoice", "true", "Boolean", "Print bank name, account number and IFSC code on invoice", false),
            new("Payment", "AutoGenerateReceiptVoucher", "true", "Boolean", "Auto create receipt voucher when invoice is marked fully paid", true),

            // 7. Customer & Supplier
            new("CustomerSupplier", "CreditLimitEnforcement", "Warning Only", "String", "Action when customer exceeds credit limit (Strict Block, Warning Only, Disabled)", false),
            new("CustomerSupplier", "DefaultCustomerCreditLimit", "25000.00", "Decimal", "Default credit limit assigned to new customers", false),
            new("CustomerSupplier", "DefaultCustomerCreditDays", "30", "Integer", "Default credit tenure days for new customers", true),
            new("CustomerSupplier", "MandatoryPanThreshold", "50000.00", "Decimal", "Transactions above this amount require customer PAN number", false),
            new("CustomerSupplier", "RequireCustomerPhone", "false", "Boolean", "Require mobile number before saving customer sales invoice", false),
            new("CustomerSupplier", "AllowDuplicateCustomerMobile", "false", "Boolean", "Allow multiple customers with identical mobile numbers", true),
            new("CustomerSupplier", "CustomerCodePrefix", "CUST-", "String", "Prefix for auto-generated customer codes", true),
            new("CustomerSupplier", "SupplierCodePrefix", "SUPP-", "String", "Prefix for auto-generated supplier codes", true),
            new("CustomerSupplier", "EnableSupplierRating", "true", "Boolean", "Enable vendor performance and delivery rating scorecards", true),

            // 8. Invoice & Printing
            new("InvoicePrinting", "InvoiceTemplate", "Standard", "String", "Print template design (Standard, Modern, GST Tax Invoice, Thermal)", false),
            new("InvoicePrinting", "PaperSize", "A4", "String", "Default page size for PDF generation (A4, A5, Thermal 80mm)", false),
            new("InvoicePrinting", "PrintOrientation", "Portrait", "String", "Document print orientation (Portrait, Landscape)", true),
            new("InvoicePrinting", "PrintCompanyLogo", "true", "Boolean", "Include company header logo on invoice print", false),
            new("InvoicePrinting", "WatermarkType", "None", "String", "Watermark overlay (None, Paid, Draft, Original)", true),
            new("InvoicePrinting", "PrintCopies", "1 (Original)", "String", "Number and labels of printed copies", true),
            new("InvoicePrinting", "ShowTermsAndConditions", "true", "Boolean", "Print terms and conditions section on invoice", true),
            new("InvoicePrinting", "TermsAndConditions", "1. Goods once sold will not be taken back.\n2. Interest @ 18% p.a. will be charged if payment not made within due date.\n3. Subject to local jurisdiction.", "String", "Terms & conditions declaration text", false),
            new("InvoicePrinting", "InvoiceHeaderTitle", "TAX INVOICE", "String", "Main document heading text", false),
            new("InvoicePrinting", "ShowHsnColumn", "true", "Boolean", "Show HSN/SAC code column in invoice table", true),
            new("InvoicePrinting", "ShowCustomerBalanceInFooter", "true", "Boolean", "Print current total outstanding customer balance", true),
            new("InvoicePrinting", "AuthorizedSignatoryLabel", "For VMR Qubrix Enterprises", "String", "Signatory authorization label text", true),
            new("InvoicePrinting", "BillFooterNote", "Thank you for your business! Visit us again.", "String", "Closing footer greeting note", false),

            // 9. Notification
            new("Notification", "EmailEnabled", "false", "Boolean", "Enable automated email dispatch", false),
            new("Notification", "SmtpHost", "smtp.gmail.com", "String", "SMTP outbound server address", false),
            new("Notification", "SmtpPort", "587", "Integer", "SMTP outbound port number", false),
            new("Notification", "SmtpUsername", "notifications@vmrqubrix.com", "String", "SMTP authentication username", false),
            new("Notification", "SmtpPassword", "", "String", "SMTP authentication password", false),
            new("Notification", "SmtpEnableSsl", "true", "Boolean", "Use SSL/TLS secure connection", false),
            new("Notification", "SenderDisplayName", "VMR Qubrix ERP", "String", "Display name shown in sender email header", true),
            new("Notification", "SenderEmail", "no-reply@vmrqubrix.com", "String", "Sender email address", true),
            new("Notification", "SendInvoiceEmailToCustomer", "false", "Boolean", "Automatically email PDF invoice to customer upon completion", false),
            new("Notification", "SendReceiptEmailToCustomer", "false", "Boolean", "Send payment receipt email confirmation to customer", true),
            new("Notification", "SendDailySummaryEmail", "false", "Boolean", "Email daily sales and collection digest to company admins", true),
            new("Notification", "AdminNotificationEmails", "admin@vmrqubrix.com", "String", "Recipient email addresses for system alerts", true),
            new("Notification", "LowStockEmailAlerts", "false", "Boolean", "Email alerts when stock falls below reorder threshold", true),
            new("Notification", "SmsGatewayEnabled", "false", "Boolean", "Enable SMS text message dispatch via API", true),
            new("Notification", "SmsApiKey", "", "String", "SMS provider gateway API authorization key", true),

            // 10. Security & Approval
            new("SecurityApproval", "TwoFactorAuthEnforced", "false", "Boolean", "Enforce 2FA verification for administrative logins", true),
            new("SecurityApproval", "SessionTimeoutMinutes", "30", "Integer", "Idle user session timeout in minutes", false),
            new("SecurityApproval", "PasswordExpiryDays", "0", "Integer", "Days before user is prompted to rotate password (0 = never)", true),
            new("SecurityApproval", "MinPasswordLength", "6", "Integer", "Minimum password length required for new users", true),
            new("SecurityApproval", "MaxFailedLoginAttempts", "5", "Integer", "Maximum invalid password attempts before temporary lockout", false),
            new("SecurityApproval", "AccountLockoutMinutes", "15", "Integer", "Duration of account lockout in minutes", true),
            new("SecurityApproval", "RequireDiscountApproval", "true", "Boolean", "Require manager approval for discounts exceeding threshold", false),
            new("SecurityApproval", "DiscountApprovalThreshold", "10.00", "Decimal", "Discount percentage requiring manager authorization", false),
            new("SecurityApproval", "InvoiceDeletionPermission", "Only Super Admin", "String", "Permission required to void/delete invoices (Only Super Admin, Admin and Manager, Not Allowed)", false),
            new("SecurityApproval", "PoApprovalThresholdAmount", "100000.00", "Decimal", "Purchase order value requiring senior management approval", true),
            new("SecurityApproval", "RequireStockAdjustmentApproval", "false", "Boolean", "Require manager approval for manual stock reconciliations", true),
            new("SecurityApproval", "LogScreenNavigationActivity", "true", "Boolean", "Log detailed audit entries on user screen views", false),

            // 11. Barcode & Product
            new("BarcodeProduct", "EnableBarcodeModule", "true", "Boolean", "Enable complete Barcode Management module for company", false),
            new("BarcodeProduct", "DefaultBarcodeFormat", "Code 128", "String", "Default barcode symbology standard (Code 128, EAN-13, UPC-A, Code 39, QR Code)", false),
            new("BarcodeProduct", "AutoGenerateBarcode", "true", "Boolean", "Allow automatic internal Code 128 barcode generation on new items", false),
            new("BarcodeProduct", "BarcodePrefix", "PRD", "String", "Prefix used for generated internal Code 128 barcodes", false),
            new("BarcodeProduct", "AllowMultipleBarcodes", "true", "Boolean", "Allow assigning multiple barcodes (aliases/supplier codes) per product", false),
            new("BarcodeProduct", "EnablePosBarcodeScanning", "true", "Boolean", "Enable always-ready barcode scanning workflow in Sales / POS billing", false),
            new("BarcodeProduct", "EnableCameraScanning", "true", "Boolean", "Enable mobile/webcam barcode scanning via ZXing Browser", false),
            new("BarcodeProduct", "AllowUnknownBarcodeRegistration", "true", "Boolean", "Allow authorized users to register unknown barcodes during Purchase entry", false),
            new("BarcodeProduct", "AllowDuplicateBarcodes", "false", "Boolean", "Allow different products to share identical barcodes (legacy check)", false),
            new("BarcodeProduct", "ProductCodePrefix", "P-", "String", "Prefix for auto-generated product SKU codes", true),
            new("BarcodeProduct", "ProductCodePadding", "5", "Integer", "Zero padding digits for product SKU series", true),
            new("BarcodeProduct", "DefaultUnitOfMeasure", "PCS", "String", "Default unit of measurement for new products", false),
            new("BarcodeProduct", "RequireProductImage", "false", "Boolean", "Require product photo upload before saving product", true),
            new("BarcodeProduct", "WeighingScaleIntegration", "false", "Boolean", "Enable electronic scale barcode reading (embedded weights)", true),
            new("BarcodeProduct", "BarcodeLabelSize", "50x25mm", "String", "Standard label roll dimensions for barcode printers", false),

            // 12. Loyalty & Rewards
            new("LoyaltyRewards", "LoyaltyProgramEnabled", "false", "Boolean", "Enable points based customer loyalty program", false),
            new("LoyaltyRewards", "PointsPerHundredSpent", "1.00", "Decimal", "Number of loyalty points earned per ₹100 spent", false),
            new("LoyaltyRewards", "PointRedemptionValue", "1.00", "Decimal", "Rupee discount value of 1 redeemed reward point", false),
            new("LoyaltyRewards", "MinPointsToRedeem", "100", "Integer", "Minimum points balance required before redemption", false),
            new("LoyaltyRewards", "MaxRedemptionDiscountPercent", "50.00", "Decimal", "Maximum percentage of invoice payable using points", true),
            new("LoyaltyRewards", "PointsValidityMonths", "12", "Integer", "Validity duration of earned points in months", true),
            new("LoyaltyRewards", "EarnPointsOnDiscountedItems", "false", "Boolean", "Allow earning points on promotional or discounted lines", true),
            new("LoyaltyRewards", "BirthdayBonusPoints", "50", "Integer", "Complimentary points granted during birthday month", true),

            // 13. Shift & Cash Management
            new("ShiftCash", "PosShiftManagementEnabled", "false", "Boolean", "Enable cashier shift opening and closing workflows", false),
            new("ShiftCash", "MandatoryOpeningCashEntry", "true", "Boolean", "Cashier must declare opening cash float to begin shift", false),
            new("ShiftCash", "CashDrawerLimitAlert", "25000.00", "Decimal", "Alert manager when drawer cash exceeds safe holding limit", false),
            new("ShiftCash", "BlindCashReconciliation", "true", "Boolean", "Require cashier to enter physical cash count before seeing system total", false),
            new("ShiftCash", "PrintShiftHandoverReport", "true", "Boolean", "Print closing Z-report on register completion", true),
            new("ShiftCash", "MaxAllowedCashVariance", "100.00", "Decimal", "Maximum unexplained cash difference allowed without manager override", true),
            new("ShiftCash", "AutoContraOnShiftClose", "false", "Boolean", "Automatically post cash-to-bank contra voucher on shift end", true),

            // 14. System Preferences
            new("SystemPreferences", "DefaultLanguage", "en-US (English)", "String", "System UI localization language", true),
            new("SystemPreferences", "DateFormat", "DD/MM/YYYY", "String", "Display format for calendar dates", false),
            new("SystemPreferences", "TimeFormat", "12-Hour (hh:mm AM/PM)", "String", "Display format for timestamps", false),
            new("SystemPreferences", "CurrencyCode", "INR", "String", "ISO 4217 currency code", false),
            new("SystemPreferences", "CurrencySymbol", "₹", "String", "Display currency symbol", false),
            new("SystemPreferences", "CurrencyDecimalPlaces", "2", "Integer", "Decimal precision for monetary values (2 or 4)", false),
            new("SystemPreferences", "QuantityDecimalPlaces", "2", "Integer", "Decimal precision for stock quantities", false),
            new("SystemPreferences", "DefaultViewMode", "Simple Mode", "String", "Default settings UI density mode (Simple Mode or Advanced Mode)", false),
            new("SystemPreferences", "DefaultTheme", "Light Mode", "String", "Default theme mode (Light Mode, Dark Mode, System Default)", false),
            new("SystemPreferences", "DefaultPageSize", "25", "Integer", "Default records shown per page in DataTables", true),
            new("SystemPreferences", "DashboardRefreshIntervalSeconds", "60", "Integer", "Auto-refresh frequency for dashboard metrics in seconds", true)
        };
    }

    private sealed record SettingDefinition(string Category, string SettingKey, string DefaultValue, string DataType, string Description, bool IsAdvanced);
}
