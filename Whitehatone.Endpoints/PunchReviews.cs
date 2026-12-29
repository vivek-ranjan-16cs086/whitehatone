using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>A punch whose time or location did not match. HR approves or rejects it.</summary>
public sealed class PunchReview
{
    [Key] public int Id { get; set; }
    public Punch Punch { get; set; } = null!;
    public int PunchId { get; set; }
    [MaxLength(300)] public required string Reason { get; set; }
    [MaxLength(20), ConcurrencyCheck] public string Status { get; set; } = "Pending";
    [MaxLength(255)] public string? ReviewedBy { get; set; }
    public DateTime? ReviewedUtc { get; set; }
}

/// <summary>A waiting punch as the approver sees it. CanDecide is false for one's own.</summary>
public sealed record WaitingPunch(int Id, string Employee, string Department, bool CheckIn, DateTimeOffset At, string Reason, bool CanDecide);
public sealed record PunchDecision([property: Required] string Decision);

public static class PunchReviews
{
    /// <summary>The reviews by punch. Attendance keeps working while the database has no review table yet.</summary>
    public static async Task<Dictionary<int, PunchReview>> Load(Accounts db, DateOnly from, DateOnly to, int? employeeId = null)
    {
        try
        {
            return await db.Set<PunchReview>().AsNoTracking().Where(r => r.Punch.Day >= from && r.Punch.Day <= to &&
                (employeeId == null || r.Punch.EmployeeId == employeeId)).ToDictionaryAsync(r => r.PunchId);
        }
        catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { return []; }
    }

    /// <summary>The punches of one day that count, in order. Rejected ones never do; with approvedOnly, waiting ones do not either.
    /// A punch left without its other half is dropped too, so the rest still alternates from a clock-in.</summary>
    public static Punch[] Counted(IEnumerable<Punch> punches, IReadOnlyDictionary<int, PunchReview> reviews, bool approvedOnly = false)
    {
        var counted = new List<Punch>();
        var dropped = false;
        foreach (var punch in punches)
        {
            if (reviews.TryGetValue(punch.Id, out var review))
            {
                if (review.Status == "Rejected" || (approvedOnly && review.Status != "Approved")) { dropped = true; continue; }
                punch.Approval = review.Status;
                punch.ApprovalReason = review.Reason;
            }
            if (dropped)
            {
                var open = counted.LastOrDefault()?.CheckIn == true;
                if (!punch.CheckIn && !open) continue;
                if (punch.CheckIn && open) counted.RemoveAt(counted.Count - 1);
            }
            counted.Add(punch);
        }
        return counted.ToArray();
    }

    public static ILookup<(int EmployeeId, DateOnly Day), Punch> ByDay(IEnumerable<Punch> punches,
        IReadOnlyDictionary<int, PunchReview> reviews, bool approvedOnly = false) =>
        punches.GroupBy(p => (p.EmployeeId, p.Day)).SelectMany(day => Counted(day, reviews, approvedOnly)).ToLookup(p => (p.EmployeeId, p.Day));
}
