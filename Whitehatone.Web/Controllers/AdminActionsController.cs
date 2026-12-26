using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web", Roles = "SuperAdmin,HR")]
[AutoValidateAntiforgeryToken]
[Route("admin-records")]
public sealed class AdminActionsController(Accounts db, TimeProvider clock) : Controller
{
    [HttpPost("leave-types/{id:int}/{operation}")]
    public Task<IActionResult> LeaveType(int id, string operation, [FromForm] bool? originalActive) =>
        Change<LeaveType>(id, operation, originalActive, async () =>
            await db.Set<LeaveApplication>().AnyAsync(x => x.LeaveTypeId == id) ||
            await db.Set<LeavePolicy>().AnyAsync(x => x.LeaveTypeId == id) ||
            await db.Set<LeaveEntitlement>().AnyAsync(x => x.LeaveTypeId == id) ||
            await db.Set<LeaveLedger>().AnyAsync(x => x.LeaveTypeId == id));

    [HttpPost("components/{id:int}/{operation}")]
    public Task<IActionResult> Component(int id, string operation, [FromForm] bool? originalActive) =>
        Change<PayrollComponent>(id, operation, originalActive, async () =>
            await db.Set<PayrollStructureLine>().AnyAsync(x => x.ComponentId == id) ||
            await db.Set<PayrollRun>().AnyAsync());

    [HttpPost("kpis/{id:int}/{operation}")]
    public Task<IActionResult> Kpi(int id, string operation, [FromForm] bool? originalActive) =>
        Change<PerformanceKpi>(id, operation, originalActive,
            () => db.Set<PerformanceAssignment>().AnyAsync(x => x.KpiId == id));

    [HttpPost("organization/{id:int}/{operation}")]
    public Task<IActionResult> Organization(int id, string operation, [FromForm] bool? originalActive) =>
        Change<OrganizationCatalog>(id, operation, originalActive, () => Task.FromResult(false));

    private async Task<IActionResult> Change<T>(int id, string operation, bool? originalActive, Func<Task<bool>> inUse) where T : class
    {
        if (operation is not ("status" or "delete")) return NotFound();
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
        db.Add(new SecurityAuditRecord
        {
            ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier), Module = typeof(T).Name,
            EntityType = typeof(T).Name, EntityId = id.ToString(), Action = operation == "delete" ? "Deleted" : active.CurrentValue ? "Activated" : "Deactivated",
            Description = "Admin list action", AtUtc = clock.GetUtcNow(), Result = "Success"
        });
        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException) { return Conflict("This record changed or is in use. Refresh the list before trying again."); }
        return Ok(new { id });
    }
}
