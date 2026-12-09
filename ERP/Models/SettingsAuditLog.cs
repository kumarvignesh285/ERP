using System.ComponentModel.DataAnnotations;

namespace ERP.Models;

public class SettingsAuditLog
{
    public int Id { get; set; }

    public int? CompanyId { get; set; }
    public int? BranchId { get; set; }

    [Required, MaxLength(30)]
    public string Scope { get; set; } = "Company"; // "System", "Company", "Branch"

    [Required, MaxLength(80)]
    public string Category { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string SettingKey { get; set; } = string.Empty;

    public string? OldValue { get; set; }
    public string? NewValue { get; set; }

    [MaxLength(450)]
    public string? ChangedByUserId { get; set; }

    [MaxLength(100)]
    public string? ChangedByUserName { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    [MaxLength(50)]
    public string? IPAddress { get; set; }

    [MaxLength(300)]
    public string? UserAgent { get; set; }

    [Required, MaxLength(50)]
    public string Action { get; set; } = "Updated"; // "Created", "Updated", "ResetToDefault"
}
