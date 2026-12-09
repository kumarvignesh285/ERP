using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ERP.Models;

/// <summary>
/// Represents an assignable barcode identifier linked to a product within a company.
/// Supports multiple barcodes per product with per-company uniqueness.
/// </summary>
public class ProductBarcode : BaseEntity, ICompanyOwned
{
    public int CompanyId { get; set; }
    [JsonIgnore]
    public Company? Company { get; set; }

    public int ProductId { get; set; }
    [JsonIgnore]
    public Product? Product { get; set; }

    [Required, MaxLength(100)]
    public string BarcodeValue { get; set; } = string.Empty;

    [Required, MaxLength(30)]
    public string BarcodeType { get; set; } = "Code 128";

    public bool IsPrimary { get; set; }
}
