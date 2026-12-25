using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class LeaveType
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "";
    [Required, MaxLength(40)] public string Code { get; set; } = "";
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    public bool Paid { get; set; } = true;
    public bool Active { get; set; } = true;
}

public sealed class LeavePolicy
{
    public long Id { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    [Required, MaxLength(20)] public string AccrualMethod { get; set; } = "Annual";
    [Precision(8, 3)] public decimal AccrualAmount { get; set; }
    [Precision(8, 3)] public decimal AnnualEntitlement { get; set; }
    [Precision(8, 3)] public decimal CarryForwardLimit { get; set; }
    public bool ProbationAllowed { get; set; }
    public bool AllowHalfDay { get; set; }
    [Precision(8, 3)] public decimal? MaxConsecutiveDays { get; set; }
    [Required, MaxLength(20)] public string SandwichRule { get; set; } = "None";
    public bool Active { get; set; } = true;
    public long? RevisedFrom { get; set; }
}

public sealed class LeaveEntitlement
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public int LeaveTypeId { get; set; }
    public long PolicyId { get; set; }
    public int PeriodYear { get; set; }
    [Precision(8, 3)] public decimal Entitled { get; set; }
}

public sealed class LeaveLedger
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public int LeaveTypeId { get; set; }
    public DateOnly EntryDate { get; set; }
    [Required, MaxLength(20)] public string EntryType { get; set; } = "";
    [Precision(8, 3)] public decimal Days { get; set; }
    [Precision(8, 3)] public decimal BalanceAfter { get; set; }
    [Required, MaxLength(30)] public string ReferenceType { get; set; } = "";
    public long? ReferenceId { get; set; }
    [Required, MaxLength(255)] public string Actor { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
}

public sealed class LeaveApplication
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public int LeaveTypeId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    [Precision(8, 3)] public decimal RequestedDays { get; set; }
    public bool HalfDay { get; set; }
    [MaxLength(1000)] public string? Reason { get; set; }
    public int? DocumentRecordId { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Pending";
    public DateTimeOffset SubmittedUtc { get; set; }
}

public sealed class LeaveApproval
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public int Level { get; set; }
    [Required, MaxLength(255)] public string ApproverId { get; set; } = "";
    [Required, MaxLength(20)] public string Status { get; set; } = "Pending";
    public DateTimeOffset? DecisionUtc { get; set; }
    [MaxLength(1000)] public string? Comment { get; set; }
}

public sealed class Holiday
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "";
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    public DateOnly HolidayDate { get; set; }
    public bool Restricted { get; set; }
    public bool Active { get; set; } = true;
}
