using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ERP.Models;

public class CompanySetting : BaseEntity, ICompanyOwned
{
    public int CompanyId { get; set; }
    public Company? Company { get; set; }

    [Required, MaxLength(80)]
    public string Category { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string SettingKey { get; set; } = string.Empty;

    public string? SettingValue { get; set; }

    [MaxLength(30)]
    public string DataType { get; set; } = "String"; // String, Boolean, Integer, Decimal, Json, Select

    public string? DefaultValue { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public bool IsAdvanced { get; set; } = false;
}
