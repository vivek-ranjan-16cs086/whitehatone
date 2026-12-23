using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record AttendanceDayDisplay(string Category, string Label)
{
    public static AttendanceDayDisplay From(DayReport day, DateOnly today, DateOnly? joined = null) => day.Status switch
    {
        "Full day" => new("present", "Full day"),
        "Half day" => new("half", "Half day"),
        "Short day" => new("incomplete", "Short day"),
        "Missing checkout" => new("incomplete", "Missing checkout"),
        "Checked in" => new("pending", "Checked in"),
        "No punches" when joined is { } start && day.Day < start => new("pending", "Before joining"),
        "No punches" when day.Day < today => new("absent", "Absent"),
        "No punches" => new("pending", "Not checked in"),
        _ => new("pending", day.Status)
    };
}

public sealed record AttendanceHistoryView(DayReport[] Days, DateOnly Today, DateOnly? Joined);
