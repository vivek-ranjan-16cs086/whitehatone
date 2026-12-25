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

    public async Task ApproveApplication(long applicationId, string approverId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var application = await db.Set<LeaveApplication>().SingleAsync(x => x.Id == applicationId);
        if (application.Status != "Pending") throw new AttendanceError("Leave application is not pending.");
        var pending = await db.Set<LeaveApproval>().Where(x => x.ApplicationId == applicationId &&
            x.Status == "Pending").OrderBy(x => x.Level).FirstOrDefaultAsync();
        if (pending == null || pending.ApproverId != approverId)
            throw new AttendanceError("This approver is not eligible for the current approval level.");
        pending.Status = "Approved";
        pending.DecisionUtc = clock.GetUtcNow();
        var remaining = await db.Set<LeaveApproval>().AnyAsync(x => x.ApplicationId == applicationId &&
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
