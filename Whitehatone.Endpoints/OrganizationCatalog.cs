using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Endpoints;

public sealed class OrganizationCatalog
{
    public int Id { get; set; }
    [Required, MaxLength(40)]
    public string Kind { get; set; } = "";
    [Required, MaxLength(150)]
    public string Name { get; set; } = "";
    [MaxLength(50)]
    public string? Code { get; set; }
    [MaxLength(1000)]
    public string? Description { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
