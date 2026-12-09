using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace ERP.Models;

public class Designation : BaseEntity, ICompanyOwned
{
    public int CompanyId { get; set; }
    public Company? Company { get; set; }

    [Required, MaxLength(100)]
    public string DesignationName { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? DesignationCode { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public ICollection<Employee> Employees { get; set; } = new List<Employee>();
}
