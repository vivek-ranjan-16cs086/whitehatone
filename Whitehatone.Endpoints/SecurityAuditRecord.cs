using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Endpoints;

/// <summary>One row for every delete made from the admin lists.</summary>
public sealed class SecurityAuditRecord
{
    public long Id { get; set; }
    [MaxLength(255)] public string? EmployeeName { get; set; }
    [MaxLength(40)] public string? EmployeeCode { get; set; }
    [MaxLength(64)] public string? ActorUserId { get; set; }
    [Required, MaxLength(100)] public string Module { get; set; } = "";
    [Required, MaxLength(40)] public string Action { get; set; } = "";
    [MaxLength(2000)] public string? Description { get; set; }
    [MaxLength(100)] public string? EntityType { get; set; }
    [MaxLength(100)] public string? EntityId { get; set; }
    [MaxLength(100)] public string? Browser { get; set; }
    [MaxLength(100)] public string? Platform { get; set; }
    [MaxLength(45)] public string? IpAddress { get; set; }
    [MaxLength(20)] public string? Result { get; set; }
    [MaxLength(4000)] public string? BeforeJsonRedacted { get; set; }
    [MaxLength(4000)] public string? AfterJsonRedacted { get; set; }
    public DateTimeOffset AtUtc { get; set; }
    public DateTimeOffset? ArchivedUtc { get; set; }
}
