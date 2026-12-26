namespace Whitehatone.Endpoints;

/// <summary>What the signed-in user may see; a section the user may not open is never queried or returned.</summary>
public sealed record DashboardAccess(string Actor, bool Employees, bool Attendance, bool Leave, bool ApproveAttendance, bool ApproveLeave)
{
    public bool Any => Employees || Attendance || Leave;
}

public sealed record RoleDashboardSummary(
    DateTimeOffset ServerTime,
    DashboardFilters Filters,
    DashboardHeadcount? Headcount,
    DashboardToday? Today,
    DashboardTrendDay[]? Trend,
    DashboardGroup[]? Departments,
    DashboardGroup[]? Branches,
    DashboardApproval[] Approvals,
    int ApprovalTotal,
    DashboardEvent[] Upcoming,
    DashboardActivity[] Activity);

public sealed record DashboardFilters(string[] Companies, string[] Departments);
public sealed record DashboardHeadcount(int Total, int Active, int Inactive);
public sealed record DashboardToday(int Present, int Late, int OnLeave, int Absent, int NotDue, int Holiday,
    int ClockedIn, DashboardPerson[] People);
public sealed record DashboardPerson(int Id, string Name, string Department, string State, bool Late,
    DateTimeOffset? FirstIn, DateTimeOffset? LastOut, int WorkedMinutes);
/// <summary>Recorded is false for a day on which nobody in the company clocked in, such as a weekly off.</summary>
public sealed record DashboardTrendDay(DateOnly Day, int OnTime, int Late, int OnLeave, int Absent, bool Recorded, string? Holiday);
public sealed record DashboardGroup(string Name, int Total, int? Present);
public sealed record DashboardApproval(string Kind, long Id, string Employee, string Title, string? Detail,
    DateTimeOffset At, bool CanDecide, string? Blocked);
public sealed record DashboardEvent(string Kind, DateOnly Day, string Title, string? Detail);
public sealed record DashboardActivity(string Kind, string Employee, string Text, DateTimeOffset At);
