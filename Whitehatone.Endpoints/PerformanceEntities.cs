using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class KraCategory
{
    public int Id { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [MaxLength(500)] public string? Description { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class PerformanceKpi
{
    public int Id { get; set; }
    [Required, MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(1000)] public string? Description { get; set; }
    [Required, MaxLength(40)] public string Unit { get; set; } = "";
    [Precision(18, 4)] public decimal Target { get; set; }
    [Precision(18, 4)] public decimal Weightage { get; set; }
    [Required, MaxLength(20)] public string Frequency { get; set; } = "Monthly";
    [Required, MaxLength(30)] public string CalculationMethod { get; set; } = "AchievementPercent";
    [Required, MaxLength(20)] public string MeasurementType { get; set; } = "Quantitative";
    public int? KraCategoryId { get; set; }
    public int? ResponsibilityId { get; set; }
    [MaxLength(100)] public string? Department { get; set; }
    [MaxLength(100)] public string? Role { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class PerformanceAssignment
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public int KpiId { get; set; }
    [Precision(18, 4)] public decimal Target { get; set; }
    [Precision(18, 4)] public decimal Weightage { get; set; }
    [Required, MaxLength(255)] public string ReviewerId { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Assigned";
    [MaxLength(500)] public string? ChangeReason { get; set; }
}

public sealed class PerformanceRecord
{
    public long Id { get; set; }
    public long AssignmentId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    [Precision(18, 4)] public decimal? Actual { get; set; }
    [Precision(18, 4)] public decimal? EmployeeRating { get; set; }
    [Precision(18, 4)] public decimal? ManagerRating { get; set; }
    [Precision(18, 4)] public decimal? CalculatedScore { get; set; }
    [MaxLength(1000)] public string? EmployeeComment { get; set; }
    [MaxLength(1000)] public string? ManagerComment { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Draft";
    public DateTimeOffset? SubmittedUtc { get; set; }
    public DateTimeOffset? ApprovedUtc { get; set; }
    [MaxLength(255)] public string? ApprovedBy { get; set; }
}

public sealed class PerformanceCycle
{
    public int Id { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Draft";
}

public sealed class PerformanceImprovementPlan
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    [Required, MaxLength(255)] public string ReviewerId { get; set; } = "";
    [Required, MaxLength(1000)] public string ExpectedImprovement { get; set; } = "";
    [MaxLength(1000)] public string? Actions { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Active";
}
