using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record ManualAttendanceView(Employee[] Employees, Employee? Selected, DayReport? Today, DateOnly Date,
    bool NextIn, bool CanRecord);
