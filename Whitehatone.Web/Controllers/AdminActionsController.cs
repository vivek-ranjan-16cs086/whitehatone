using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("admin-records")]
public sealed class AdminActionsController(Accounts db, TimeProvider clock) : Controller
{
    [HttpPost("leave-types/{id:int}/{operation}"), Permit("leave", "Edit", "Delete")]
    public Task<IActionResult> LeaveType(int id, string operation, [FromForm] bool? originalActive) =>
        Change<LeaveType>("leave", id, operation, originalActive, async () =>
            await db.Set<LeaveApplication>().AnyAsync(x => x.LeaveTypeId == id) ||
            await db.Set<LeavePolicy>().AnyAsync(x => x.LeaveTypeId == id) ||
            await db.Set<LeaveEntitlement>().AnyAsync(x => x.LeaveTypeId == id) ||
            await db.Set<LeaveLedger>().AnyAsync(x => x.LeaveTypeId == id));

    [HttpPost("components/{id:int}/{operation}"), Permit("payroll", "Edit", "Delete")]
    public Task<IActionResult> Component(int id, string operation, [FromForm] bool? originalActive) =>
        Change<PayrollComponent>("payroll", id, operation, originalActive, async () =>
            await db.Set<PayrollStructureLine>().AnyAsync(x => x.ComponentId == id) ||
            await db.Set<PayrollRun>().AnyAsync());

    [HttpPost("kpis/{id:int}/{operation}"), Permit("performance", "Edit", "Delete")]
    public Task<IActionResult> Kpi(int id, string operation, [FromForm] bool? originalActive) =>
        Change<PerformanceKpi>("performance", id, operation, originalActive,
            () => db.Set<PerformanceAssignment>().AnyAsync(x => x.KpiId == id));

    [HttpPost("organization/{id:int}/{operation}"), Permit("organisation", "Edit", "Delete")]
    public Task<IActionResult> Organization(int id, string operation, [FromForm] bool? originalActive) =>
        Change<OrganizationCatalog>("organisation", id, operation, originalActive, () => Task.FromResult(false));

    [HttpPost("offices/{id:int}/delete"), Permit("attendance-setup", "Delete")]
    public Task<IActionResult> Office(int id) => Remove<Office>(id, async _ =>
        await db.Set<Employee>().AnyAsync(x => x.OfficeId == id) || await db.Set<Punch>().AnyAsync(x => x.OfficeId == id) ||
        await db.Set<AccessRecord>().AnyAsync(x => x.OfficeId == id)
            ? "This office is used by employees, attendance or organisation records and cannot be deleted." : null);

    [HttpPost("shifts/{id:int}/delete"), Permit("attendance-setup", "Delete")]
    public Task<IActionResult> Shift(int id) => Remove<Shift>(id, async _ =>
        await db.Set<Employee>().AnyAsync(x => x.ShiftId == id) || await db.Set<Punch>().AnyAsync(x => x.ShiftId == id)
            ? "This shift is used by employees or attendance history and cannot be deleted." : null);

    [HttpPost("job-roles/{id:int}/delete"), Permit("employees", "Delete")]
    public Task<IActionResult> JobRole(int id) => Remove<JobRole>(id, async _ =>
        await db.Set<Employee>().AnyAsync(x => x.JobRoleId == id)
            ? "This job role is assigned to active or archived employees and cannot be deleted." : null);

    [HttpPost("candidates/{id:long}/delete"), Permit("recruitment", "Delete")]
    public Task<IActionResult> Candidate(long id) => Remove<Candidate>(id, async item =>
        item.Status == "Joined" || await db.Set<CandidateApplication>().AnyAsync(x => x.CandidateId == id)
            ? "This candidate has recruitment history and cannot be deleted." : null);

    [HttpPost("hr-requests/{id:long}/delete"), Permit("hr-requests", "Delete")]
    public Task<IActionResult> HrRequest(long id) => Remove<HrRequest>(id, async item =>
        item.Status != "Open" || await db.Set<HrRequestComment>().AnyAsync(x => x.RequestId == id)
            ? "Only open requests without comments can be deleted." : null);

    [HttpPost("attendance-requests/{id:int}/delete"), Permit("attendance", "Delete")]
    public Task<IActionResult> AttendanceRequest(int id) => Remove<AttendanceRequest>(id, item =>
        Task.FromResult(item.Status != "Pending" ? "Reviewed requests cannot be deleted." : null));

    [HttpPost("tasks/{id:long}/delete"), Permit("tasks", "Delete")]
    public Task<IActionResult> WorkTask(long id) => Remove<WorkTask>(id, async item =>
        item.Status != "Pending" || item.Progress > 0 ||
        await db.Set<WorkTaskComment>().AnyAsync(x => x.TaskId == id) || await db.Set<WorkTaskAttachment>().AnyAsync(x => x.TaskId == id) ||
        await db.Set<WorkApproval>().AnyAsync(x => x.TaskId == id) || await db.Set<WorkTask>().AnyAsync(x => x.ParentTaskId == id)
            ? "Only pending tasks without progress, comments, files, approvals or subtasks can be deleted." : null,
        // Task history rows are independent of the task, so earlier entries are retained.
        item => db.Add(new WorkTaskHistory { TaskId = item.Id, Actor = Actor, Operation = "Deleted",
            AfterJson = "{}", AtUtc = clock.GetUtcNow() }));

    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private async Task<IActionResult> Remove<T>(object id, Func<T, Task<string?>> blocked, Action<T>? removing = null) where T : class
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var item = await db.Set<T>().FindAsync(id);
        if (item == null) return NotFound();
        if (await blocked(item) is { } reason) return Conflict(reason);
        db.Remove(item);
        removing?.Invoke(item);
        Audit<T>(id, "Deleted");
        return await Commit(transaction, id);
    }

    private void Audit<T>(object id, string action) => db.Add(new SecurityAuditRecord
    {
        ActorUserId = Actor, Module = typeof(T).Name, EntityType = typeof(T).Name, EntityId = id.ToString(), Action = action,
        Description = "Admin list action", AtUtc = clock.GetUtcNow(), Result = "Success"
    });

    private async Task<IActionResult> Commit(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, object id)
    {
        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException) { return Conflict("This record changed or is in use. Refresh the list before trying again."); }
        return Ok(new { id });
    }

    private async Task<IActionResult> Change<T>(string module, int id, string operation, bool? originalActive, Func<Task<bool>> inUse) where T : class
    {
        if (operation is not ("status" or "delete")) return NotFound();
        if (!await HttpContext.Can(module, operation == "delete" ? "Delete" : "Edit")) return Forbid("Web");
        if (!originalActive.HasValue) return BadRequest("Refresh the list before trying again.");
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var item = await db.Set<T>().FindAsync(id);
        if (item == null) return NotFound();
        var active = db.Entry(item).Property<bool>("Active");
        if (active.CurrentValue != originalActive.Value) return Conflict("Status changed. Refresh the list and retry.");
        if (operation == "delete")
        {
            if (await inUse()) return Conflict("This record is used by existing transactions. Deactivate it to preserve history.");
            db.Remove(item);
        }
        else active.CurrentValue = !active.CurrentValue;
        Audit<T>(id, operation == "delete" ? "Deleted" : active.CurrentValue ? "Activated" : "Deactivated");
        return await Commit(transaction, id);
    }
}
