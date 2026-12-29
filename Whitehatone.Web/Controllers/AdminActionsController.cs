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
    [HttpPost("offices/{id:int}/delete"), Permit("attendance-setup", "Delete")]
    public Task<IActionResult> Office(int id) => Remove<Office>(id, async _ =>
    {
        if (await db.Set<Employee>().AnyAsync(x => x.OfficeId == id) || await db.Set<Punch>().AnyAsync(x => x.OfficeId == id) ||
            await db.Set<AccessRecord>().AnyAsync(x => x.OfficeId == id && x.Page != "locations"))
            return "This company is used by employees, attendance or transfers and cannot be deleted. Set it to Inactive instead.";
        var name = await db.Set<Office>().Where(x => x.Id == id).Select(x => x.Name).SingleAsync();
        if (await db.Set<AccessRecord>().AnyAsync(x => x.Company == name && !x.Archived && (x.Page == "departments" || x.Page == "company-policies")))
            return "This company still has departments or policies. Delete them first or set the company to Inactive.";
        if (await db.Set<LeavePolicy>().AnyAsync(x => x.Company == name) || await db.Set<Holiday>().AnyAsync(x => x.Company == name) ||
            await db.Set<SalaryRule>().AnyAsync(x => x.Company == name) || await db.Set<SalaryRun>().AnyAsync(x => x.Company == name))
            return "This company still has leave rules, holidays or salary records. Delete them first or set the company to Inactive.";
        if (await db.Set<Asset>().AnyAsync(x => x.OfficeId == id)) return "This company still has assets. Move them to another company first or set the company to Inactive.";
        // The former office location list left one linked row per office, which can no longer be opened.
        foreach (var row in await db.Set<AccessRecord>().Where(x => x.OfficeId == id).ToListAsync()) row.OfficeId = null;
        await db.SaveChangesAsync();
        return null;
    });

    [HttpPost("shifts/{id:int}/delete"), Permit("attendance-setup", "Delete")]
    public Task<IActionResult> Shift(int id) => Remove<Shift>(id, async _ =>
        await db.Set<Employee>().AnyAsync(x => x.ShiftId == id) || await db.Set<Punch>().AnyAsync(x => x.ShiftId == id)
            ? "This shift is used by employees or attendance history and cannot be deleted." : null);

    [HttpPost("job-roles/{id:int}/delete"), Permit("employees", "Delete")]
    public Task<IActionResult> JobRole(int id) => Remove<JobRole>(id, async _ =>
        await db.Set<Employee>().AnyAsync(x => x.JobRoleId == id)
            ? "This job responsibility is assigned to active or archived employees and cannot be deleted." : null);

    [HttpPost("attendance-requests/{id:int}/delete"), Permit("attendance", "Delete")]
    public Task<IActionResult> AttendanceRequest(int id) => Remove<AttendanceRequest>(id, item =>
        Task.FromResult(item.Status != "Pending" ? "Reviewed requests cannot be deleted." : null));

    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private async Task<IActionResult> Remove<T>(object id, Func<T, Task<string?>> blocked) where T : class
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var item = await db.Set<T>().FindAsync(id);
        if (item == null) return NotFound();
        if (await blocked(item) is { } reason) return Conflict(reason);
        db.Remove(item);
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
}
