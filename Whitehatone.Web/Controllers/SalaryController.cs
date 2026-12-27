using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

/// <summary>Payroll: salaries and rules, the monthly payroll, advances, one-time amounts, and every employee's own payslips.</summary>
[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("salary")]
[LeaveErrors]
public sealed class SalaryController(Accounts db, SalaryService salary, TimeProvider clock) : Controller
{
    private const string Structures = "salary-structures", Payroll = "payroll-processing", Extras = "reimbursements-adjustments";
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private bool SuperAdmin => User.IsInRole("SuperAdmin");
    private static string Text(DateOnly month) => month.ToString("yyyy-MM");

    private ViewResult Editor(string view, string title, string saveUrl, object? record = null)
    {
        ViewData["Title"] = title;
        ViewBag.SaveUrl = saveUrl;
        ViewBag.Record = record;
        return View(view);
    }

    private async Task<OkObjectResult> Done(string entity, int id, string action)
    {
        db.Add(new SecurityAuditRecord { ActorUserId = Actor, Module = "Payroll", EntityType = entity, EntityId = id.ToString(), Action = action,
            Description = "Salary and payroll", AtUtc = clock.GetUtcNow(), Result = "Success" });
        await db.SaveChangesAsync();
        return Ok(new { id });
    }

    private Task<string[]> Companies() => db.Set<Office>().Where(o => o.Active).OrderBy(o => o.Name).Select(o => o.Name).ToArrayAsync();
    private IQueryable<Employee> Staff() => db.Set<Employee>().AsNoTracking().Where(e => !db.UserClaims.Any(c => c.UserId == e.UserId && c.ClaimType == "whitehatone:removed-employee"));

    // ----- Employee salaries -----
    [HttpGet("employees"), Permit(Structures, "View")]
    public IActionResult Employees() => View();

    [HttpGet("employees/data"), Permit(Structures, "View")]
    public async Task<IActionResult> EmployeeData()
    {
        var month = new DateOnly(salary.Today.Year, salary.Today.Month, 1);
        var rates = (await db.Set<EmployeeSalary>().AsNoTracking().ToListAsync()).ToLookup(s => s.EmployeeId);
        var staff = await (from e in Staff() join o in db.Set<Office>() on e.OfficeId equals o.Id orderby e.Name select new { e.Id, e.Name, e.Department, Company = o.Name }).ToListAsync();
        return Ok(staff.Select(e =>
        {
            // The salary that applies now, or the first one when it starts later.
            var rate = rates[e.Id].Where(s => s.FromMonth <= month).MaxBy(s => s.FromMonth) ?? rates[e.Id].MinBy(s => s.FromMonth);
            return new { e.Id, e.Name, e.Company, e.Department, rate?.Monthly, rate?.IncomeTax, From = rate == null ? null : rate.FromMonth.ToString("MMM yyyy") };
        }));
    }

    [HttpGet("employees/{id:int}/edit"), Permit(Structures, "Create", "Edit")]
    public async Task<IActionResult> EditSalary(int id)
    {
        var employee = await Staff().SingleOrDefaultAsync(e => e.Id == id);
        if (employee == null) return NotFound();
        var history = await db.Set<EmployeeSalary>().AsNoTracking().Where(s => s.EmployeeId == id).OrderByDescending(s => s.FromMonth).ToArrayAsync();
        ViewBag.Employee = employee;
        ViewBag.History = history;
        return Editor("EmployeeForm", "Edit salary", "/salary/employees/" + id,
            new { month = Text(salary.Today), monthly = history.FirstOrDefault()?.Monthly, incomeTax = history.FirstOrDefault()?.IncomeTax ?? 0 });
    }

    [HttpPost("employees/{id:int}"), Permit(Structures, "Create", "Edit")]
    public async Task<IActionResult> SaveSalary(int id, [FromForm] string? month, [FromForm] decimal monthly, [FromForm] decimal incomeTax, [FromForm] string? note)
    {
        if (!ModelState.IsValid) return BadRequest("Check the amounts.");
        await salary.SaveSalary(Actor, SuperAdmin, id, SalaryService.Month(month), monthly, incomeTax, note);
        return await Done("EmployeeSalary", id, "Saved");
    }

    [HttpPost("employees/{id:int}/delete"), Permit(Structures, "Delete")]
    public async Task<IActionResult> DeleteSalary(int id)
    {
        await salary.DeleteSalary(Actor, SuperAdmin, id);
        return await Done("EmployeeSalary", id, "Deleted");
    }

    // ----- Salary rules, one set per company -----
    [HttpGet("rules"), Permit(Structures, "View")]
    public IActionResult Rules() => View();

    [HttpGet("rules/data"), Permit(Structures, "View")]
    public async Task<IActionResult> RuleData() => Ok(await db.Set<SalaryRule>().AsNoTracking().OrderBy(r => r.Company).ToArrayAsync());

    [HttpGet("rules/add"), Permit(Structures, "Create")]
    public async Task<IActionResult> AddRule()
    {
        var used = await db.Set<SalaryRule>().Select(r => r.Company).ToListAsync();
        ViewBag.Companies = (await Companies()).Except(used, StringComparer.OrdinalIgnoreCase).ToArray();
        return Editor("RuleForm", "Add salary rules", "/salary/rules/0");
    }

    [HttpGet("rules/{id:int}/edit"), Permit(Structures, "Edit")]
    public async Task<IActionResult> EditRule(int id)
    {
        var item = await db.Set<SalaryRule>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);
        if (item == null) return NotFound();
        ViewBag.Companies = new[] { item.Company };
        return Editor("RuleForm", "Edit salary rules", "/salary/rules/" + id, item);
    }

    [HttpPost("rules/{id:int}"), Permit(Structures, "Create", "Edit")]
    public async Task<IActionResult> SaveRule(int id, [FromForm] SalaryRule input)
    {
        if (!await HttpContext.Can(Structures, id == 0 ? "Create" : "Edit")) return Forbid("Web");
        if (!ModelState.IsValid) return BadRequest("Choose a company and check the numbers.");
        await salary.SaveRule(id, input);
        return await Done("SalaryRule", id, "Saved");
    }

    [HttpPost("rules/{id:int}/delete"), Permit(Structures, "Delete")]
    public async Task<IActionResult> DeleteRule(int id)
    {
        var item = await db.Set<SalaryRule>().FindAsync(id);
        if (item == null) return NotFound();
        if (await db.Set<SalaryRun>().AnyAsync(r => r.Company == item.Company && r.Status == SalaryRun.Draft)) return Conflict("A draft payroll uses these rules. Finalise or delete it first.");
        db.Remove(item);
        return await Done("SalaryRule", id, "Deleted");
    }

    // ----- Payroll Processing -----
    [HttpGet("runs"), Permit(Payroll, "View")]
    public async Task<IActionResult> Runs()
    {
        ViewBag.Problems = await salary.GenerateDue();
        ViewBag.PayDay = salary.Today > SalaryService.PayDay(salary.Today) ? SalaryService.PayDay(salary.Today.AddMonths(1)) : SalaryService.PayDay(salary.Today);
        return View();
    }

    [HttpGet("runs/data"), Permit(Payroll, "View")]
    public async Task<IActionResult> RunData()
    {
        var runs = await db.Set<SalaryRun>().AsNoTracking().OrderByDescending(r => r.Month).ThenBy(r => r.Company).ToListAsync();
        var slips = (await db.Set<Payslip>().AsNoTracking().ToListAsync()).ToLookup(s => s.RunId);
        return Ok(runs.Select(r => new { r.Id, r.Company, Month = r.Month.ToString("MMM yyyy"), PayDay = SalaryService.PayDay(r.Month), r.Status, Employees = slips[r.Id].Count(),
            Earned = slips[r.Id].Sum(s => s.Earned + s.Additions), Deductions = slips[r.Id].Sum(s => s.Deductions), Net = slips[r.Id].Sum(s => s.Net) }));
    }

    [HttpGet("runs/add"), Permit(Payroll, "Create")]
    public async Task<IActionResult> AddRun() { ViewBag.Companies = await Companies(); return Editor("RunForm", "Add payroll", "/salary/runs"); }

    [HttpPost("runs"), Permit(Payroll, "Create")]
    public async Task<IActionResult> StartRun([FromForm] string? company, [FromForm] string? month) =>
        await Done("SalaryRun", (await salary.Start(Actor, company, SalaryService.Month(month))).Id, "Created");

    [HttpGet("runs/{id:int}"), Permit(Payroll, "View")]
    public async Task<IActionResult> Run(int id)
    {
        var run = await db.Set<SalaryRun>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);
        if (run == null) return NotFound();
        ViewBag.Missing = await salary.WithoutSalary(run);
        ViewBag.Slips = await db.Set<Payslip>().AsNoTracking().Where(s => s.RunId == id).ToArrayAsync();
        return View(run);
    }

    [HttpGet("runs/{id:int}/data"), Permit(Payroll, "View")]
    public async Task<IActionResult> SlipData(int id) => Ok(await db.Set<Payslip>().AsNoTracking().Where(s => s.RunId == id).OrderBy(s => s.Name).ToArrayAsync());

    [HttpPost("runs/{id:int}/{step}"), Permit(Payroll, "Edit", "Delete")]
    public async Task<IActionResult> Step(int id, string step)
    {
        if (!await HttpContext.Can(Payroll, step == "delete" ? "Delete" : "Edit")) return Forbid("Web");
        switch (step)
        {
            case "recalculate": await salary.Recalculate(id); break;
            case "finalise": await salary.Finish(Actor, id); break;
            case "reopen": await salary.Reopen(SuperAdmin, id); break;
            case "delete": await salary.Delete(id); break;
            default: return NotFound();
        }
        return await Done("SalaryRun", id, step);
    }

    [HttpGet("slips/{id:int}/edit"), Permit(Payroll, "Edit")]
    public async Task<IActionResult> EditSlip(int id)
    {
        var slip = await db.Set<Payslip>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
        if (slip == null) return NotFound();
        ViewBag.Slip = slip;
        return Editor("SlipForm", "Edit unpaid days", "/salary/slips/" + id, new { days = slip.UnpaidManual });
    }

    [HttpPost("slips/{id:int}"), Permit(Payroll, "Edit")]
    public async Task<IActionResult> SaveSlip(int id, [FromForm] decimal? days)
    {
        if (!ModelState.IsValid) return BadRequest("Check the days.");
        await salary.SetUnpaid(Actor, SuperAdmin, id, days);
        return await Done("Payslip", id, "Unpaid days changed");
    }

    // ----- Advances -----
    [HttpGet("advances"), Permit(Extras, "View")]
    public IActionResult Advances() => View();

    [HttpGet("advances/data"), Permit(Extras, "View")]
    public async Task<IActionResult> AdvanceData() => Ok((await salary.Advances()).Select(a => new { a.Id, a.Employee, a.Company, a.GivenOn, a.Amount, a.Instalment, From = a.FromMonth.ToString("MMM yyyy"), a.Recovered, a.Left, a.Reason }));

    private async Task<ViewResult> StaffForm(string view, string title, string url, object? record = null)
    {
        ViewBag.Staff = await (from e in Staff() join o in db.Set<Office>() on e.OfficeId equals o.Id orderby e.Name select new ValueTuple<int, string>(e.Id, e.Name + " · " + o.Name)).ToArrayAsync();
        ViewBag.Month = Text(salary.Today);
        ViewBag.Today = salary.Today.ToString("yyyy-MM-dd");
        return Editor(view, title, url, record);
    }

    [HttpGet("advances/add"), Permit(Extras, "Create")]
    public async Task<IActionResult> AddAdvance() => await StaffForm("AdvanceForm", "Add advance", "/salary/advances/0");

    [HttpGet("advances/{id:int}/edit"), Permit(Extras, "Edit")]
    public async Task<IActionResult> EditAdvance(int id)
    {
        var item = await db.Set<SalaryAdvance>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        return item == null ? NotFound() : await StaffForm("AdvanceForm", "Edit advance", "/salary/advances/" + id,
            new { item.EmployeeId, item.GivenOn, item.Amount, item.Instalment, Month = Text(item.FromMonth), item.Reason });
    }

    [HttpPost("advances/{id:int}"), Permit(Extras, "Create", "Edit")]
    public async Task<IActionResult> SaveAdvance(int id, [FromForm] int employeeId, [FromForm] DateOnly givenOn, [FromForm] decimal amount, [FromForm] decimal instalment, [FromForm] string? month, [FromForm] string? reason)
    {
        if (!await HttpContext.Can(Extras, id == 0 ? "Create" : "Edit")) return Forbid("Web");
        if (!ModelState.IsValid) return BadRequest("Check the date and the amounts.");
        await salary.SaveAdvance(Actor, SuperAdmin, id, new() { EmployeeId = employeeId, GivenOn = givenOn, Amount = amount, Instalment = instalment, FromMonth = SalaryService.Month(month), Reason = reason ?? "" });
        return await Done("SalaryAdvance", id, "Saved");
    }

    [HttpPost("advances/{id:int}/delete"), Permit(Extras, "Delete")]
    public async Task<IActionResult> DeleteAdvance(int id)
    {
        await salary.DeleteAdvance(Actor, SuperAdmin, id);
        return await Done("SalaryAdvance", id, "Deleted");
    }

    // ----- Reimbursements & Adjustments -----
    [HttpGet("adjustments"), Permit(Extras, "View")]
    public IActionResult Adjustments() => View();

    [HttpGet("adjustments/data"), Permit(Extras, "View")]
    public async Task<IActionResult> AdjustmentData() => Ok((await (from a in db.Set<SalaryAdjustment>().AsNoTracking() join e in db.Set<Employee>() on a.EmployeeId equals e.Id
        join o in db.Set<Office>() on e.OfficeId equals o.Id orderby a.Month descending, a.Id descending select new { a, Employee = e.Name, Company = o.Name }).ToListAsync())
        .Select(r => new { r.a.Id, r.Employee, r.Company, Month = r.a.Month.ToString("MMM yyyy"), r.a.Kind, r.a.Amount, r.a.Reason }));

    [HttpGet("adjustments/add"), Permit(Extras, "Create")]
    public async Task<IActionResult> AddAdjustment() => await StaffForm("AdjustmentForm", "Add entry", "/salary/adjustments/0");

    [HttpGet("adjustments/{id:int}/edit"), Permit(Extras, "Edit")]
    public async Task<IActionResult> EditAdjustment(int id)
    {
        var item = await db.Set<SalaryAdjustment>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        return item == null ? NotFound() : await StaffForm("AdjustmentForm", "Edit entry", "/salary/adjustments/" + id,
            new { item.EmployeeId, Month = Text(item.Month), item.Kind, item.Amount, item.Reason });
    }

    [HttpPost("adjustments/{id:int}"), Permit(Extras, "Create", "Edit")]
    public async Task<IActionResult> SaveAdjustment(int id, [FromForm] int employeeId, [FromForm] string? month, [FromForm] string? kind, [FromForm] decimal amount, [FromForm] string? reason)
    {
        if (!await HttpContext.Can(Extras, id == 0 ? "Create" : "Edit")) return Forbid("Web");
        if (!ModelState.IsValid) return BadRequest("Check the amount.");
        await salary.SaveAdjustment(Actor, SuperAdmin, id, employeeId, SalaryService.Month(month), kind, amount, reason);
        return await Done("SalaryAdjustment", id, "Saved");
    }

    [HttpPost("adjustments/{id:int}/delete"), Permit(Extras, "Delete")]
    public async Task<IActionResult> DeleteAdjustment(int id)
    {
        await salary.DeleteAdjustment(Actor, SuperAdmin, id);
        return await Done("SalaryAdjustment", id, "Deleted");
    }

    // ----- Payslips: every employee, only their own and only final ones -----
    private Task<int?> Own() => db.Set<Employee>().Where(e => e.UserId == Actor).Select(e => (int?)e.Id).SingleOrDefaultAsync();

    [HttpGet("my"), OwnPage("own-payslips")]
    public async Task<IActionResult> My()
    {
        ViewBag.Linked = await Own() != null;
        return View(await Own() is { } id ? (await salary.Advances(id)).Where(a => a.Left > 0).ToArray() : []);
    }

    [HttpGet("my/data"), OwnPage("own-payslips")]
    public async Task<IActionResult> MyData()
    {
        var me = await Own();
        return Ok((await (from s in db.Set<Payslip>().AsNoTracking() join r in db.Set<SalaryRun>() on s.RunId equals r.Id
            where s.EmployeeId == me && r.Status == SalaryRun.Final orderby s.Month descending select s).ToListAsync())
            .Select(s => new { s.Id, Month = s.Month.ToString("MMM yyyy"), Earned = s.Earned + s.Additions, s.Deductions, s.Net }));
    }

    [HttpGet("slips/{id:int}")]
    public async Task<IActionResult> Slip(int id)
    {
        var slip = await db.Set<Payslip>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
        if (slip == null) return NotFound();
        var run = await db.Set<SalaryRun>().AsNoTracking().SingleAsync(r => r.Id == slip.RunId);
        var manager = await HttpContext.Can(Payroll, "View");
        if (!manager && (run.Status != SalaryRun.Final || slip.EmployeeId != await Own() || !await HttpContext.Owns("own-payslips"))) return NotFound();
        ViewBag.Run = run;
        ViewBag.Manager = manager;
        ViewBag.Office = await db.Set<Office>().AsNoTracking().FirstOrDefaultAsync(o => o.Name == run.Company);
        ViewBag.Code = await db.Set<EmployeeDetails>().Where(d => d.EmployeeId == slip.EmployeeId).Select(d => d.Code).SingleOrDefaultAsync();
        return View(slip);
    }
}
