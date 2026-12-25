using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class PayrollComponent
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [Required, MaxLength(40)] public string Code { get; set; } = "";
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [Required, MaxLength(20)] public string Kind { get; set; } = "Earning";
    [Required, MaxLength(20)] public string Calculation { get; set; } = "Fixed";
    [Precision(16, 2)] public decimal Value { get; set; }
    [Precision(16, 2)] public decimal TaxablePercent { get; set; } = 100;
    public bool Active { get; set; } = true;
}

public sealed class PayrollStructure
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [Required, MaxLength(20)] public string Frequency { get; set; } = "Monthly";
    public bool Active { get; set; } = true;
}

public sealed class PayrollStructureLine
{
    public long Id { get; set; }
    public int StructureId { get; set; }
    public int ComponentId { get; set; }
    [Precision(16, 2)] public decimal AmountOrPercent { get; set; }
    [Precision(16, 2)] public decimal? MinAmount { get; set; }
    [Precision(16, 2)] public decimal? MaxAmount { get; set; }
    public int SortOrder { get; set; }
}

public sealed class EmployeeSalary
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public int StructureId { get; set; }
    [Precision(16, 2)] public decimal AnnualCtc { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    [MaxLength(500)] public string? RevisionReason { get; set; }
}

public sealed class PayrollPeriod
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [Required, MaxLength(7)] public string Period { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Open";
}

public sealed class PayrollRun
{
    public long Id { get; set; }
    public int PeriodId { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Draft";
    public DateTimeOffset CreatedUtc { get; set; }
    [MaxLength(255)] public string CreatedBy { get; set; } = "";
    [MaxLength(255)] public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedUtc { get; set; }
    [MaxLength(255)] public string? PaidBy { get; set; }
    public DateTimeOffset? PaidUtc { get; set; }
}

public sealed class PayrollRunLine
{
    public long Id { get; set; }
    public long RunId { get; set; }
    public int EmployeeId { get; set; }
    [Precision(16, 2)] public decimal GrossPay { get; set; }
    [Precision(16, 2)] public decimal TotalEarnings { get; set; }
    [Precision(16, 2)] public decimal TotalDeductions { get; set; }
    [Precision(16, 2)] public decimal NetPay { get; set; }
    [Precision(16, 2)] public decimal AttendanceAdjustment { get; set; }
    [Precision(16, 2)] public decimal LeaveAdjustment { get; set; }
    [Precision(16, 2)] public decimal OvertimePay { get; set; }
    [MaxLength(2000)] public string CalculationJson { get; set; } = "{}";
}

public sealed class PayrollAudit
{
    public long Id { get; set; }
    public long? RunId { get; set; }
    [Required, MaxLength(255)] public string Actor { get; set; } = "";
    [Required, MaxLength(40)] public string Action { get; set; } = "";
    [MaxLength(4000)] public string Details { get; set; } = "";
    public DateTimeOffset AtUtc { get; set; }
}

public sealed class StatutoryRule
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [Required, MaxLength(30)] public string ContributionCode { get; set; } = "";
    [Required, MaxLength(40)] public string Name { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    [MaxLength(4000)] public string RuleJson { get; set; } = "{}";
    [Required, MaxLength(255)] public string SourceReference { get; set; } = "";
    [Required, MaxLength(255)] public string ApprovedBy { get; set; } = "";
    public bool Active { get; set; } = true;
}
