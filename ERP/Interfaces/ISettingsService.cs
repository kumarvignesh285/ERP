using ERP.Models;
using ERP.ViewModels;

namespace ERP.Interfaces;

public interface ISettingsService
{
    Task<MasterSettingsViewModel> GetMasterSettingsAsync(int companyId, int? branchId = null, string scopeMode = "Company");
    Task<bool> SaveMasterSettingsAsync(MasterSettingsViewModel model, string userId, string userName, string? ipAddress, string? userAgent);
    Task<SettingsSaveResult> SaveMasterSettingsWithValidationAsync(MasterSettingsViewModel model, string userId, string userName, string? ipAddress, string? userAgent);
    Task<bool> ResetCategoryToDefaultsAsync(int companyId, int? branchId, string category, string userId, string userName, string? ipAddress, string scopeMode = "Company");
    Task<bool> ResetAllToDefaultsAsync(int companyId, int? branchId, string userId, string userName, string? ipAddress, string scopeMode = "Company");
    Task<bool> RevertBranchOverrideAsync(int companyId, int branchId, string settingKey, string userId, string userName, string? ipAddress);
    
    Task<string> GetSettingValueAsync(string key, int? companyId = null, int? branchId = null, string defaultValue = "");
    Task<T> GetSettingValueAsync<T>(string key, int? companyId = null, int? branchId = null, T defaultValue = default!);
    Task<Dictionary<string, string>> GetCategorySettingsAsync(int companyId, int? branchId, string category);
    Task<Dictionary<string, string>> GetEffectiveSettingsDictionaryAsync(int companyId, int? branchId = null);
    Dictionary<string, string> ValidateMasterSettings(MasterSettingsViewModel model);
    
    Task<List<SettingsAuditLog>> GetAuditLogsAsync(int? companyId = null, string? category = null, int limit = 100);
    
    // Branch Management
    Task<List<Branch>> GetBranchesAsync(int companyId);
    Task<Branch?> GetBranchByIdAsync(int branchId, int companyId);
    Task<Branch> SaveBranchAsync(Branch branch, string userId);
    Task<bool> DeleteBranchAsync(int branchId, int companyId);

    // Initial Defaults & Concurrency Document Reservation
    Task EnsureSystemSettingsInitializedAsync();
    Task EnsureDefaultSettingsForCompanyAsync(int companyId);
    Task<string> ReserveNextDocumentNumberAsync(int companyId, int? branchId, string documentType);
    Task<string> PreviewNextDocumentNumberAsync(int companyId, int? branchId, string documentType);
}
