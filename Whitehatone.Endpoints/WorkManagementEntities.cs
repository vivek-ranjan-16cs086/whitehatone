using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Endpoints;

public sealed class WorkProject
{
    public int Id { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [MaxLength(2000)] public string? Description { get; set; }
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [Required, MaxLength(20)] public string Status { get; set; } = "Active";
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
}

public sealed class WorkProjectMember
{
    public long Id { get; set; }
    public int ProjectId { get; set; }
    public int EmployeeId { get; set; }
    [Required, MaxLength(30)] public string Role { get; set; } = "Member";
    [MaxLength(20)] public string Status { get; set; } = "Active";
}

public sealed class WorkTaskCategory
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [Required, MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    public bool Active { get; set; } = true;
}

public sealed class WorkTask
{
    public long Id { get; set; }
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string? Description { get; set; }
    public int? ProjectId { get; set; }
    public int? CategoryId { get; set; }
    [Required] public int AssignedEmployeeId { get; set; }
    [Required, MaxLength(255)] public string AssignedBy { get; set; } = "";
    [MaxLength(100)] public string? Department { get; set; }
    [Required, MaxLength(20)] public string Priority { get; set; } = "Normal";
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
    [Microsoft.EntityFrameworkCore.Precision(8, 2)] public decimal? EstimatedHours { get; set; }
    [Microsoft.EntityFrameworkCore.Precision(8, 2)] public decimal? ActualHours { get; set; }
    [Microsoft.EntityFrameworkCore.Precision(5, 2)] public decimal Progress { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Pending";
    public long? ParentTaskId { get; set; }
    [Required, MaxLength(255)] public string RevisionToken { get; set; } = "";
}

public sealed class WorkTaskHistory
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    [Required, MaxLength(255)] public string Actor { get; set; } = "";
    [Required, MaxLength(40)] public string Operation { get; set; } = "";
    [MaxLength(4000)] public string? BeforeJson { get; set; }
    [Required, MaxLength(4000)] public string AfterJson { get; set; } = "{}";
    public DateTimeOffset AtUtc { get; set; }
}

public sealed class WorkTaskComment
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    [Required, MaxLength(255)] public string Actor { get; set; } = "";
    [Required, MaxLength(2000)] public string Comment { get; set; } = "";
    public DateTimeOffset AtUtc { get; set; }
}

public sealed class WorkTaskAttachment
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    [Required, MaxLength(255)] public string FileName { get; set; } = "";
    [Required, MaxLength(100)] public string ContentType { get; set; } = "";
    [Required] public byte[] Content { get; set; } = [];
    [Required, MaxLength(255)] public string UploadedBy { get; set; } = "";
    public DateTimeOffset UploadedUtc { get; set; }
}

public sealed class WorkApproval
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    [Required, MaxLength(255)] public string ApproverId { get; set; } = "";
    [Required, MaxLength(20)] public string Status { get; set; } = "Pending";
    [MaxLength(1000)] public string? Comment { get; set; }
    public DateTimeOffset? DecisionUtc { get; set; }
}
