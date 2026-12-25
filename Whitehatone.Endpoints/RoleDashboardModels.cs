namespace Whitehatone.Endpoints;

public sealed record RoleDashboardSummary(
    int TotalEmployees,
    int ActiveEmployees,
    int PresentToday,
    int AbsentToday,
    int EmployeesOnLeave,
    int LateArrivals,
    int CurrentlyClockedIn,
    int PendingAttendanceApprovals,
    int PendingLeaveApprovals,
    int PendingTasks,
    string PayrollStatus,
    int OpenRecruitment);
