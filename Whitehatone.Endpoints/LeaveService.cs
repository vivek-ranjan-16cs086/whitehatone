using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class LeaveService(Accounts db, TimeProvider clock)
{
    public async Task<decimal> Balance(int employeeId, int leaveTypeId)
    {
        var last = await db.Set<LeaveLedger>().AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.LeaveTypeId == leaveTypeId)
            .OrderByDescending(x => x.EntryDate).ThenByDescending(x => x.Id).FirstOrDefaultAsync();
        return last?.BalanceAfter ?? 0m;
    }

    /// <summary>
    /// Checks who may decide now. With configured approval levels only the current approver may; without any,
    /// everyone holding the leave Approve permission may, except on their own application.
    /// </summary>
    private async Task<(LeaveApplication, LeaveApproval?)> Decide(long applicationId, string approverId, string decision)
    {
        var application = await db.Set<LeaveApplication>().SingleOrDefaultAsync(x => x.Id == applicationId)
            ?? throw new AttendanceError("Leave application not found.");
        if (application.Status != "Pending") throw new AttendanceError("Leave application is not pending.");
        var levels = await db.Set<LeaveApproval>().Where(x => x.ApplicationId == applicationId).OrderBy(x => x.Level).ToListAsync();
        var pending = levels.FirstOrDefault(x => x.Status == "Pending");
        if (levels.Count == 0)
        {
            if (await db.Set<Employee>().AnyAsync(e => e.Id == application.EmployeeId && e.UserId == approverId))
                throw new AttendanceError("Another approver must decide your own leave.");
        }
        else if (pending == null || pending.ApproverId != approverId)
            throw new AttendanceError("This approver is not eligible for the current approval level.");
        if (pending != null)
        {
            pending.Status = decision;
            pending.DecisionUtc = clock.GetUtcNow();
        }
        return (application, pending);
    }

    public async Task RejectApplication(long applicationId, string approverId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var (application, _) = await Decide(applicationId, approverId, "Rejected");
        application.Status = "Rejected";
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task ApproveApplication(long applicationId, string approverId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var (application, pending) = await Decide(applicationId, approverId, "Approved");
        var remaining = pending != null && await db.Set<LeaveApproval>().AnyAsync(x => x.ApplicationId == applicationId &&
            x.Status == "Pending" && x.Level > pending.Level);
        if (remaining)
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return;
        }
        application.Status = "Approved";
        var balance = await Balance(application.EmployeeId, application.LeaveTypeId);
        if (balance < application.RequestedDays) throw new AttendanceError("Insufficient leave balance.");
        var balanceAfter = balance - application.RequestedDays;
        db.Add(new LeaveLedger
        {
            EmployeeId = application.EmployeeId,
            LeaveTypeId = application.LeaveTypeId,
            EntryDate = application.StartDate,
            EntryType = "Debit",
            Days = application.RequestedDays,
            BalanceAfter = balanceAfter,
            ReferenceType = "LeaveApplication",
            ReferenceId = application.Id,
            Actor = approverId,
            CreatedUtc = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
