using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record AdminAttendanceCalendar(Employee[] Employees, Employee? Selected, DateOnly Month,
    DateOnly Today, DateOnly AttendanceStart, DayReport[] Days, bool ListMode);

public sealed record AdminTimecard(Employee Employee, string? EmployeeCode, string? Photo, Shift Shift, Office Office,
    DayReport Day, AttendanceDayDisplay Display, DateOnly Today, ManualEntry[] ManualEntries,
    IReadOnlyDictionary<string, string> Approvers);
