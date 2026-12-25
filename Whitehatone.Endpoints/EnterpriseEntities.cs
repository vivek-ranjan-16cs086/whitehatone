using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Endpoints;

public sealed class Candidate
{
    public long Id { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [Required, EmailAddress, MaxLength(254)] public string Email { get; set; } = "";
    [MaxLength(32)] public string? Phone { get; set; }
    [MaxLength(255)] public string? ResumeFileName { get; set; }
    public byte[]? ResumeContent { get; set; }
    [Required, MaxLength(30)] public string Status { get; set; } = "ApplicationReceived";
    public DateTimeOffset CreatedUtc { get; set; }
    [MaxLength(255)] public string CreatedBy { get; set; } = "";
}

public sealed class RecruitmentOpening
{
    public int Id { get; set; }
    [Required, MaxLength(150)] public string Title { get; set; } = "";
    [Required, MaxLength(100)] public string Department { get; set; } = "";
    [Required, MaxLength(20)] public string Status { get; set; } = "Open";
    public int Openings { get; set; }
    public DateOnly? TargetDate { get; set; }
}

public sealed class CandidateApplication
{
    public long Id { get; set; }
    public long CandidateId { get; set; }
    public int OpeningId { get; set; }
    [Required, MaxLength(30)] public string Stage { get; set; } = "ApplicationReceived";
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTimeOffset AppliedUtc { get; set; }
}

public sealed class OnboardingChecklist
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Area { get; set; } = "";
    [Required, MaxLength(200)] public string Item { get; set; } = "";
    public bool Required { get; set; } = true;
    public bool Active { get; set; } = true;
}

public sealed class HrRequest
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    [Required, MaxLength(50)] public string Category { get; set; } = "";
    [Required, MaxLength(20)] public string Priority { get; set; } = "Normal";
    [Required, MaxLength(200)] public string Subject { get; set; } = "";
    [MaxLength(4000)] public string? Description { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Open";
    [MaxLength(255)] public string? AssignedTo { get; set; }
    [MaxLength(100)] public string? Confidentiality { get; set; }
    public DateTimeOffset SubmittedUtc { get; set; }
    public DateTimeOffset? ClosedUtc { get; set; }
}

public sealed class HrRequestComment
{
    public long Id { get; set; }
    public long RequestId { get; set; }
    [Required, MaxLength(255)] public string Actor { get; set; } = "";
    [Required, MaxLength(4000)] public string Comment { get; set; } = "";
    public DateTimeOffset AtUtc { get; set; }
}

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

public sealed class NotificationItem
{
    public long Id { get; set; }
    [Required, MaxLength(255)] public string RecipientUserId { get; set; } = "";
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(2000)] public string? Message { get; set; }
    [MaxLength(500)] public string? Link { get; set; }
    public bool Read { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}
