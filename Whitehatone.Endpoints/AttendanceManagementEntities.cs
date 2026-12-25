using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Endpoints;

public sealed class AttendanceCorrection
{
    public int Id { get; set; }
    public int PunchId { get; set; }
    public DateTimeOffset OriginalAt { get; set; }
    public DateTimeOffset CorrectedAt { get; set; }
    public bool OriginalCheckIn { get; set; }
    public bool CorrectedCheckIn { get; set; }
    [Required, MaxLength(500)] public string Reason { get; set; } = "";
    [Required, MaxLength(255)] public string RequestedBy { get; set; } = "";
    [MaxLength(255)] public string? ApproverId { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Pending";
    public DateTimeOffset RequestedUtc { get; set; }
    public DateTimeOffset? ApprovedUtc { get; set; }
}

public sealed record AttendanceSecuritySessionRequest(Guid RequestId, bool CheckIn);

public sealed class AttendanceRequest
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    [Required, MaxLength(40)] public string Type { get; set; } = "";
    public DateOnly RequestDate { get; set; }
    public DateTimeOffset? RequestedPunchAt { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    [Required, MaxLength(20)] public string Status { get; set; } = "Pending";
    [Required, MaxLength(255)] public string SubmittedBy { get; set; } = "";
    [MaxLength(255)] public string? ReviewedBy { get; set; }
    public DateTimeOffset SubmittedUtc { get; set; }
    public DateTimeOffset? ReviewedUtc { get; set; }
}

public sealed class AttendanceStatus
{
    public int Id { get; set; }
    [Required, MaxLength(40)] public string Code { get; set; } = "";
    [Required, MaxLength(80)] public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
    [MaxLength(500)] public string? Description { get; set; }
}
