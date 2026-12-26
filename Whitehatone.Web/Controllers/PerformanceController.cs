using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("performance")]
public sealed class PerformanceController(Accounts db, TimeProvider clock) : Controller
{
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet("{view=dashboard}"), Permit("performance", "View")]
    public IActionResult Index(string view) => View("Kpis/List");

    [HttpGet("add"), Permit("performance", "Create")]
    public IActionResult AddKpi()
    {
        ViewData["Title"] = "Add KPI";
        ViewBag.SaveUrl = "/performance/kpis";
        return View("Kpis/Add");
    }

    [HttpGet("{id:int}/edit"), Permit("performance", "Edit")]
    public async Task<IActionResult> EditKpi(int id)
    {
        var item = await db.Set<PerformanceKpi>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        ViewData["Title"] = "Edit KPI";
        ViewBag.Record = item;
        ViewBag.SaveUrl = "/performance/kpis";
        return View("Kpis/Edit");
    }

    [HttpGet("kpis"), Permit("performance", "View")]
    public async Task<IActionResult> Kpis() =>
        Ok(await db.Set<PerformanceKpi>().AsNoTracking().OrderBy(x => x.Title).ToArrayAsync());

    [HttpPost("kpis"), Permit("performance", "Create", "Edit")]
    public async Task<IActionResult> SaveKpi([FromForm] PerformanceKpi input)
    {
        if (!await HttpContext.Can("performance", input.Id == 0 ? "Create" : "Edit")) return Forbid("Web");
        if (input.Weightage < 0 || input.Weightage > 100) return BadRequest("Weightage must be from 0 to 100.");
        if (input.Id == 0) db.Add(input);
        else
        {
            var item = await db.Set<PerformanceKpi>().FindAsync(input.Id);
            if (item == null) return NotFound();
            item.Title = input.Title; item.Description = input.Description; item.Unit = input.Unit;
            item.Target = input.Target; item.Weightage = input.Weightage; item.Frequency = input.Frequency;
            item.CalculationMethod = input.CalculationMethod; item.MeasurementType = input.MeasurementType;
            item.Department = input.Department;
        }
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("assignments"), Permit("performance", "Create")]
    public async Task<IActionResult> Assign([FromForm] PerformanceAssignment input)
    {
        var kpi = await db.Set<PerformanceKpi>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.KpiId);
        if (kpi == null) return NotFound();
        input.Target = kpi.Target;
        var employeeAssignments = await db.Set<PerformanceAssignment>().Where(x => x.EmployeeId == input.EmployeeId &&
            x.Status != "Archived").ToArrayAsync();
        employeeAssignments = [.. employeeAssignments, input];
        try { PerformanceScoreCalculator.ValidateWeights(employeeAssignments); }
        catch (AttendanceError error) { return BadRequest(error.Message); }
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("records/{id:long}/submit")]
    public async Task<IActionResult> Submit(long id, [FromForm] decimal actual,
        [FromForm] decimal? employeeRating, [FromForm] string? comment)
    {
        var record = await db.Set<PerformanceRecord>().SingleOrDefaultAsync(x => x.Id == id);
        if (record == null) return NotFound();
        if (record.Status is "Approved" or "Completed") return Conflict("Completed reviews cannot be modified.");
        record.Actual = actual;
        record.EmployeeRating = employeeRating;
        record.EmployeeComment = comment;
        record.Status = "Submitted";
        record.SubmittedUtc = clock.GetUtcNow();
        await db.SaveChangesAsync();
        return Ok(new { record.Id });
    }

    [HttpPost("records/{id:long}/approve"), Permit("performance", "Approve")]
    public async Task<IActionResult> Approve(long id)
    {
        var record = await db.Set<PerformanceRecord>().FindAsync(id);
        if (record == null) return NotFound();
        if (record.Status == "Approved") return Conflict("Review is already approved.");
        if (record.Actual == null) return BadRequest("Actual achievement is required.");
        var assignment = await db.Set<PerformanceAssignment>().FindAsync(record.AssignmentId);
        var kpi = assignment == null ? null : await db.Set<PerformanceKpi>().FindAsync(assignment.KpiId);
        if (assignment == null || kpi == null) return BadRequest("Assignment or KPI is unavailable.");
        record.CalculatedScore = PerformanceScoreCalculator.Calculate(new(
            assignment.Target, record.Actual.Value, assignment.Weightage, kpi.CalculationMethod));
        record.Status = "Approved";
        record.ApprovedUtc = clock.GetUtcNow();
        record.ApprovedBy = Actor;
        await db.SaveChangesAsync();
        return Ok(new { record.Id, record.CalculatedScore });
    }

    [HttpGet("dashboard/{employeeId:int?}")]
    public async Task<IActionResult> Dashboard(int? employeeId)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId);
        if (employee == null && employeeId.HasValue) return NotFound();
        var rows = await (from record in db.Set<PerformanceRecord>()
                          join assignment in db.Set<PerformanceAssignment>() on record.AssignmentId equals assignment.Id
                          join kpi in db.Set<PerformanceKpi>() on assignment.KpiId equals kpi.Id
                          where !employeeId.HasValue || assignment.EmployeeId == employeeId
                          orderby record.PeriodEnd descending
                          select new { kpi.Title, assignment.Target, record.Actual, record.CalculatedScore }).Take(100).ToArrayAsync();
        return Ok(rows);
    }

}
