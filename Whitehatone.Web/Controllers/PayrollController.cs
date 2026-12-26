using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("payroll")]
public sealed class PayrollController(Accounts db, TimeProvider clock) : Controller
{
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet("{page=components}"), Permit("payroll", "View")]
    public IActionResult Index(string page) => View("Components/List");

    [HttpGet("add"), Permit("payroll", "Create")]
    public IActionResult AddComponent()
    {
        ViewData["Title"] = "Add salary component";
        ViewBag.SaveUrl = "/payroll/components";
        return View("Components/Add");
    }

    [HttpGet("{id:int}/edit"), Permit("payroll", "Edit")]
    public async Task<IActionResult> EditComponent(int id)
    {
        var item = await db.Set<PayrollComponent>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        ViewData["Title"] = "Edit salary component";
        ViewBag.Record = item;
        ViewBag.SaveUrl = "/payroll/components";
        return View("Components/Edit");
    }

    [HttpGet("components"), Permit("payroll", "View")]
    public async Task<IActionResult> Components() =>
        Ok(await db.Set<PayrollComponent>().AsNoTracking().OrderBy(x => x.Name).ToArrayAsync());

    [HttpPost("components"), Permit("payroll", "Create", "Edit")]
    public async Task<IActionResult> SaveComponent([FromForm] PayrollComponent input)
    {
        if (!await HttpContext.Can("payroll", input.Id == 0 ? "Create" : "Edit")) return Forbid("Web");
        input.Code = input.Code?.Trim().ToUpperInvariant() ?? "";
        input.Name = input.Name?.Trim() ?? "";
        if (input.Code.Length == 0 || input.Name.Length == 0) return BadRequest("Code and name are required.");
        if (input.Id == 0)
        {
            if (await db.Set<PayrollComponent>().AnyAsync(x => x.Company == input.Company && x.Code == input.Code))
                return Conflict("Component code already exists.");
            db.Add(input);
        }
        else
        {
            var item = await db.Set<PayrollComponent>().FindAsync(input.Id);
            if (item == null) return NotFound();
            item.Name = input.Name; item.Kind = input.Kind; item.Calculation = input.Calculation;
            item.Value = input.Value; item.TaxablePercent = input.TaxablePercent; item.Active = input.Active;
        }
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("runs/{id:long}/transition"), Permit("payroll", "Approve")]
    public async Task<IActionResult> TransitionRun(long id, [FromForm] string status)
    {
        var run = await db.Set<PayrollRun>().FindAsync(id);
        if (run == null) return NotFound();
        if (run.Status is "Approved" or "Paid" or "Reversed" && status is not ("Reversed"))
            return Conflict("Locked payroll run cannot change to this status.");
        if (run.Status == "Draft" && status != "Calculated") return Conflict("Draft runs must be calculated first.");
        if (run.Status == "Calculated" && status != "PendingApproval") return Conflict("Calculated runs require pending approval.");
        if (run.Status == "PendingApproval" && status != "Approved") return Conflict("Pending runs can only be approved.");
        if (run.Status == "Approved" && status != "Paid") return Conflict("Approved runs can only be paid.");
        if (status == "Approved") { run.ApprovedBy = Actor; run.ApprovedUtc = clock.GetUtcNow(); }
        if (status == "Paid") { run.PaidBy = Actor; run.PaidUtc = clock.GetUtcNow(); }
        run.Status = status;
        db.Add(new PayrollAudit { RunId = run.Id, Actor = Actor, Action = status, Details = "Status transition", AtUtc = clock.GetUtcNow() });
        await db.SaveChangesAsync();
        return Ok(new { run.Id, run.Status });
    }

    [HttpGet("payslip/{employeeId:int}/{period}")]
    public async Task<IActionResult> Payslip(int employeeId, string period)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId);
        if (employee == null) return NotFound();
        if (employee.UserId != Actor && !await HttpContext.Can("payroll", "View"))
            return Forbid();
        var line = await (from r in db.Set<PayrollRun>()
                          join p in db.Set<PayrollPeriod>() on r.PeriodId equals p.Id
                          join l in db.Set<PayrollRunLine>() on r.Id equals l.RunId
                          where p.Period == period && l.EmployeeId == employeeId
                          orderby r.Id descending
                          select l).FirstOrDefaultAsync();
        return line == null ? NotFound() : Ok(line);
    }
}
