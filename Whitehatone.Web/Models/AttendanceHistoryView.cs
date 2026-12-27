using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record AttendanceDayDisplay(string Category, string Label)
{
    public static AttendanceDayDisplay From(DayReport day, DateOnly today, DateOnly? attendanceStart = null) => day.Status switch
    {
        _ when day.Day > today => new("untracked", "Upcoming"),
        "Full day" => new("present", "Full day"),
        "Half day" => new("half", "Half day"),
        "Short day" => new("incomplete", "Short day"),
        "Missing checkout" => new("incomplete", "Missing checkout"),
        "Checked in" => new("pending", "Checked in"),
        "No punches" when attendanceStart is { } start && day.Day < start => new("untracked", "Not tracked"),
        "No punches" when day.Day < today => new("absent", "Absent"),
        "No punches" => new("pending", "Not checked in"),
        "Holiday" or "Weekly off" when attendanceStart is { } start && day.Day < start => new("untracked", "Not tracked"),
        "On leave" or "Half-day leave" or "Holiday" or "Weekly off" => new("leave", day.Status),
        _ => new("pending", day.Status)
    };
}

public sealed record AttendanceHistoryView(DayReport[] Days, DateOnly Today, DateOnly Month, DateOnly AttendanceStart);
