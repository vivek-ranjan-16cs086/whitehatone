using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class FaceRetryCooldownError(int retryAfterSeconds)
    : AttendanceError("Face verification retry limit reached. Wait for the countdown before trying again.")
{
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}

public sealed class FaceRetryTracker(Accounts db, TimeProvider clock)
{
    private const string StateAction = "Face retry state";
    private const string ResetAction = "Face retry reset";
    private static readonly int[] CooldownMinutes = [2, 5, 10, 60];
    private sealed record State(int Level, DateTimeOffset? StartedAt, DateTimeOffset LastAttemptAt, DateTimeOffset? BlockedUntil);

    private async Task<State?> ReadState(int employeeId)
    {
        var latest = await db.Set<FaceAudit>().AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && (a.Action == StateAction || a.Action == ResetAction ||
                a.Action == "Clock-in verified" || a.Action == "Clock-out verified" || a.Action == "Enrollment" || a.Action == "Reset approved"))
            .OrderByDescending(a => a.AtUtc).ThenByDescending(a => a.Id).FirstOrDefaultAsync();
        return latest?.Action == StateAction && latest.Reason != null
            ? JsonSerializer.Deserialize<State>(latest.Reason) : null;
    }

    private static int Remaining(State? state, DateTimeOffset now) => state?.BlockedUntil is { } until && until > now
        ? (int)Math.Ceiling((until - now).TotalSeconds) : 0;

    public async Task<int> RemainingSeconds(int employeeId) => Remaining(await ReadState(employeeId), clock.GetUtcNow());

    private async Task LockEmployee(int employeeId)
    {
        if (db.Database.IsRelational())
            await db.Set<Employee>().FromSqlInterpolated($"SELECT * FROM hr_employees WHERE Id = {employeeId} FOR UPDATE")
                .AsNoTracking().ToListAsync();
    }

    private void AddState(int employeeId, string account, State? state, DateTimeOffset now) => db.Add(new FaceAudit
    {
        EmployeeId = employeeId, Actor = account, Action = state == null ? ResetAction : StateAction,
        Reason = state == null ? null : JsonSerializer.Serialize(state), AtUtc = now.UtcDateTime
    });

    public async Task CheckAttempt(int employeeId, string account)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null;
        await LockEmployee(employeeId);
        var now = clock.GetUtcNow();
        var state = await ReadState(employeeId);
        var remaining = Remaining(state, now);
        if (remaining > 0) throw new FaceRetryCooldownError(remaining);

        // Retain the escalation across refreshes and short breaks. After a full day of inactivity,
        // the next attempt starts a new sequence. A long gap within a window is not continuous trying.
        var level = state != null && now - state.LastAttemptAt < TimeSpan.FromDays(1) ? state.Level : 0;
        State? next = null;
        if (state?.StartedAt == null || now - state.LastAttemptAt > TimeSpan.FromSeconds(60))
            next = new(level, now, now, null);
        else if (now - state.StartedAt.Value >= TimeSpan.FromMinutes(2))
        {
            var minutes = CooldownMinutes[Math.Clamp(level, 0, CooldownMinutes.Length - 1)];
            next = new(Math.Min(level + 1, CooldownMinutes.Length - 1), null, now, now.AddMinutes(minutes));
        }
        else if (now - state.LastAttemptAt >= TimeSpan.FromSeconds(10))
            next = state with { LastAttemptAt = now };

        if (next != null)
        {
            AddState(employeeId, account, next, now);
            await db.SaveChangesAsync();
        }
        if (transaction != null) await transaction.CommitAsync();
        remaining = Remaining(next, now);
        if (remaining > 0) throw new FaceRetryCooldownError(remaining);
    }

    public async Task Complete(int employeeId, string account)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null;
        await LockEmployee(employeeId);
        var now = clock.GetUtcNow();
        var state = await ReadState(employeeId);
        var remaining = Remaining(state, now);
        if (remaining > 0) throw new FaceRetryCooldownError(remaining);
        if (state != null)
        {
            AddState(employeeId, account, null, now);
            await db.SaveChangesAsync();
        }
        if (transaction != null) await transaction.CommitAsync();
    }
}
