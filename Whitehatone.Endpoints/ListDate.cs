using System.Globalization;

namespace Whitehatone.Endpoints;

/// <summary>List dates are shown and filtered in Indian time, while records are stored in UTC.</summary>
public static class ListDate
{
    private static readonly TimeSpan Offset = TimeSpan.FromMinutes(330);
    public static (DateTime From, DateTime To) Utc(DateOnly day)
    {
        var from = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue) - Offset, DateTimeKind.Utc);
        return (from, from.AddDays(1));
    }
    public static string Text(DateTime utc) => (utc + Offset).ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
