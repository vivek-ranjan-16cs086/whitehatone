using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

/// <summary>Leave & Holidays: requests and balances, policies, the holiday calendar, and every employee's own leave.</summary>
[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("leave")]
[LeaveErrors]
public sealed class LeaveController(Accounts db, LeaveService leave, TimeProvider clock) : Controller
{
    private const string Requests = "leave-management", Policies = "leave-policies", Calendar = "holiday-calendar";
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private ViewResult Editor(string view, string title, string saveUrl, object? record = null)
    {
        ViewData["Title"] = title;
        ViewBag.SaveUrl = saveUrl;
        ViewBag.Record = record;
        return View(view);
    }

    // Rules are for one company, or shared by all of them.
    private async Task<string[]> Companies() => [LeaveService.Shared, ..await db.Set<Office>().Where(o => o.Active).OrderBy(o => o.Name).Select(o => o.Name).ToArrayAsync()];

    private void Log(string entity, int id, string action) => db.Add(new SecurityAuditRecord
    {
        ActorUserId = Actor, Module = "Leave", EntityType = entity, EntityId = id.ToString(), Action = action,
        Description = "Leave and holidays", AtUtc = clock.GetUtcNow(), Result = "Success"
    });

    // ----- Leave Management -----
    [HttpGet("requests"), Permit(Requests, "View")]
    public IActionResult RequestList() => View("Requests");

    [HttpGet("requests/data"), Permit(Requests, "View")]
    public async Task<IActionResult> RequestData()
    {
        var superAdmin = User.IsInRole("SuperAdmin");
        return Ok(await (from r in db.Set<LeaveRequest>()
                         join e in db.Set<Employee>() on r.EmployeeId equals e.Id
                         join p in db.Set<LeavePolicy>() on r.PolicyId equals p.Id
                         orderby r.Id descending
                         select new { r.Id, Employee = e.Name, Policy = p.Name, r.StartDate, r.EndDate, r.Days, r.Reason, r.Status, CanDecide = superAdmin || e.UserId != Actor })
            .Take(1000).ToArrayAsync());
    }

    private async Task<ViewResult> RequestForm(int id, object? record)
    {
        var staff = await db.Set<Employee>().AsNoTracking().Where(e => !db.UserClaims.Any(c => c.UserId == e.UserId && c.ClaimType == "whitehatone:removed-employee"))
            .OrderBy(e => e.Name).ToArrayAsync();
        var policies = await leave.PoliciesOf();
        ViewBag.Staff = staff.Select(e => (e.Id, e.Name + " · " + e.Department, string.Join(' ', policies[e.Id].Select(p => p.Id)))).ToArray();
        ViewBag.Policies = await db.Set<LeavePolicy>().AsNoTracking().Where(p => p.Active).OrderBy(p => p.Name).ThenBy(p => p.Company).ToArrayAsync();
        return Editor("RequestForm", id == 0 ? "Add leave request" : "Edit leave request", "/leave/requests/" + id, record);
    }

    [HttpGet("requests/add"), Permit(Requests, "Create")]
    public async Task<IActionResult> AddRequest() => await RequestForm(0, null);

    [HttpGet("requests/{id:int}/edit"), Permit(Requests, "Edit")]
    public async Task<IActionResult> EditRequest(int id)
    {
        var item = await db.Set<LeaveRequest>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);
        return item == null ? NotFound() : item.Status != "Pending" ? Conflict("Only pending requests can be edited.") : await RequestForm(id, item);
    }

    [HttpPost("requests/{id:int}"), Permit(Requests, "Create", "Edit")]
    public async Task<IActionResult> SaveRequest(int id, [FromForm] LeaveInput input)
    {
        if (!await HttpContext.Can(Requests, id == 0 ? "Create" : "Edit")) return Forbid("Web");
        if (!ModelState.IsValid) return BadRequest("Check the dates and the leave type.");
        return Ok(new { (await leave.Save(Actor, id, input)).Id });
    }

    /// <summary>The Edit tick covers approving, rejecting and cancelling.</summary>
    [HttpPost("requests/{id:int}/decision"), Permit(Requests, "Edit")]
    public async Task<IActionResult> Decide(int id, [FromForm] string? decision)
    {
        await leave.Decide(Actor, User.IsInRole("SuperAdmin"), id, decision ?? "");
        return Ok(new { id, decision });
    }

    [HttpPost("requests/{id:int}/delete"), Permit(Requests, "Delete")]
    public async Task<IActionResult> DeleteRequest(int id)
    {
        var item = await db.Set<LeaveRequest>().FindAsync(id);
        if (item == null) return NotFound();
        if (item.Status == "Approved") return Conflict("Cancel this approved leave first. Its days then return to the balance.");
        db.Remove(item);
        Log("LeaveRequest", id, "Deleted");
        await db.SaveChangesAsync();
        return Ok(new { id });
    }

    [HttpGet("balances"), Permit(Requests, "View")]
    public IActionResult Balances() { ViewBag.Year = leave.Today.Year; return View(); }

    [HttpGet("balances/data"), Permit(Requests, "View")]
    public async Task<IActionResult> BalanceData(int year) =>
        year < leave.Today.Year - 5 || year > leave.Today.Year + 1 ? BadRequest("Choose another year.") : Ok(await leave.Balances(year));

    [HttpGet("balances/edit"), Permit(Requests, "Edit")]
    public async Task<IActionResult> AdjustBalance(int employeeId, int policyId, int year)
    {
        var balance = (await leave.Balances(year, employeeId)).FirstOrDefault(b => b.PolicyId == policyId);
        if (balance?.Left == null) return NotFound();
        ViewBag.Balance = balance;
        ViewBag.Year = year;
        ViewBag.History = await db.Set<LeaveAdjustment>().AsNoTracking().Where(a => a.EmployeeId == employeeId && a.PolicyId == policyId && a.Year == year).OrderBy(a => a.Id).ToArrayAsync();
        return Editor("BalanceForm", "Edit leave balance", "/leave/balances/adjust");
    }

    [HttpPost("balances/adjust"), Permit(Requests, "Edit")]
    public async Task<IActionResult> SaveBalance([FromForm] int employeeId, [FromForm] int policyId, [FromForm] int year, [FromForm] decimal days, [FromForm] string? reason)
    {
        if (!ModelState.IsValid) return BadRequest("Check the days.");
        await leave.Adjust(Actor, employeeId, policyId, year, days, reason);
        return Ok(new { success = true });
    }

    // ----- Leave Policies -----
    [HttpGet("policies"), Permit(Policies, "View")]
    public IActionResult PolicyList() => View("Policies");

    [HttpGet("policies/data"), Permit(Policies, "View")]
    public async Task<IActionResult> PolicyData()
    {
        var rows = await db.Set<LeavePolicy>().AsNoTracking().OrderBy(p => p.Company).ThenBy(p => p.Name).ToArrayAsync();
        foreach (var row in rows) row.Company = LeaveService.Label(row.Company);
        return Ok(rows);
    }

    [HttpGet("policies/add"), Permit(Policies, "Create")]
    public async Task<IActionResult> AddPolicy() { ViewBag.Companies = await Companies(); return Editor("PolicyForm", "Add leave policy", "/leave/policies/0"); }

    [HttpGet("policies/{id:int}/edit"), Permit(Policies, "Edit")]
    public async Task<IActionResult> EditPolicy(int id)
    {
        var item = await db.Set<LeavePolicy>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id);
        if (item == null) return NotFound();
        ViewBag.Companies = new[] { item.Company };
        return Editor("PolicyForm", "Edit leave policy", "/leave/policies/" + id, item);
    }

    [HttpPost("policies/{id:int}"), Permit(Policies, "Create", "Edit")]
    public async Task<IActionResult> SavePolicy(int id, [FromForm] LeavePolicy input)
    {
        if (!await HttpContext.Can(Policies, id == 0 ? "Create" : "Edit")) return Forbid("Web");
        if (!ModelState.IsValid) return BadRequest("Enter a name and check the numbers.");
        if (id == 0 && !(await Companies()).Contains(input.Company)) return BadRequest("Choose an active company.");
        await leave.SavePolicy(id, input);
        return Ok(new { success = true });
    }

    [HttpPost("policies/{id:int}/delete"), Permit(Policies, "Delete")]
    public async Task<IActionResult> DeletePolicy(int id)
    {
        var item = await db.Set<LeavePolicy>().FindAsync(id);
        if (item == null) return NotFound();
        if (await db.Set<LeaveRequest>().AnyAsync(r => r.PolicyId == id) || await db.Set<LeaveAdjustment>().AnyAsync(a => a.PolicyId == id))
            return Conflict("Employees already have leave of this type. Set it to Inactive instead.");
        db.Remove(item);
        Log("LeavePolicy", id, "Deleted");
        await db.SaveChangesAsync();
        return Ok(new { id });
    }

    // ----- Holiday Calendar -----
    [HttpGet("holidays"), Permit(Calendar, "View")]
    public IActionResult HolidayList() => View("Holidays");

    [HttpGet("holidays/data"), Permit(Calendar, "View")]
    public async Task<IActionResult> HolidayData()
    {
        var rows = await db.Set<Holiday>().AsNoTracking().OrderBy(h => h.Day).ThenBy(h => h.Weekday).ToArrayAsync();
        foreach (var row in rows) row.Company = LeaveService.Label(row.Company);
        return Ok(rows);
    }

    [HttpGet("holidays/add"), Permit(Calendar, "Create")]
    public async Task<IActionResult> AddHoliday() { ViewBag.Companies = await Companies(); return Editor("HolidayForm", "Add holiday", "/leave/holidays/0"); }

    [HttpGet("holidays/{id:int}/edit"), Permit(Calendar, "Edit")]
    public async Task<IActionResult> EditHoliday(int id)
    {
        var item = await db.Set<Holiday>().AsNoTracking().SingleOrDefaultAsync(h => h.Id == id);
        if (item == null) return NotFound();
        ViewBag.Companies = (await Companies()).Union([item.Company]).ToArray();
        return Editor("HolidayForm", "Edit holiday", "/leave/holidays/" + id, item);
    }

    [HttpPost("holidays/{id:int}"), Permit(Calendar, "Create", "Edit")]
    public async Task<IActionResult> SaveHoliday(int id, [FromForm] Holiday input)
    {
        if (!await HttpContext.Can(Calendar, id == 0 ? "Create" : "Edit")) return Forbid("Web");
        ModelState.Remove(nameof(Holiday.Name));
        if (!ModelState.IsValid) return BadRequest("Check the date and the type.");
        if (!(await Companies()).Contains(input.Company)) return BadRequest("Choose an active company.");
        await leave.SaveHoliday(id, input);
        return Ok(new { success = true });
    }

    [HttpPost("holidays/{id:int}/delete"), Permit(Calendar, "Delete")]
    public async Task<IActionResult> DeleteHoliday(int id)
    {
        var item = await db.Set<Holiday>().FindAsync(id);
        if (item == null) return NotFound();
        db.Remove(item);
        Log("Holiday", id, "Deleted");
        await db.SaveChangesAsync();
        return Ok(new { id });
    }

    // ----- My leave: every employee, only their own records -----
    [HttpGet("my"), OwnPage("own-leave")]
    public async Task<IActionResult> My()
    {
        if (await leave.Own(Actor) is not { } me) return View(Array.Empty<LeaveBalance>());
        ViewBag.Employee = me;
        var companies = await leave.CompaniesOf(me.Id);
        ViewBag.Holidays = await db.Set<Holiday>().AsNoTracking().Where(h => companies.Contains(h.Company) && h.Day >= leave.Today).OrderBy(h => h.Day).Take(6).ToArrayAsync();
        return View(await leave.Balances(leave.Today.Year, me.Id));
    }

    [HttpGet("my/data"), OwnPage("own-leave")]
    public async Task<IActionResult> MyData()
    {
        var me = await leave.Own(Actor);
        return Ok(me == null ? [] : await (from r in db.Set<LeaveRequest>()
                                           join p in db.Set<LeavePolicy>() on r.PolicyId equals p.Id
                                           where r.EmployeeId == me.Id
                                           orderby r.Id descending
                                           select new { r.Id, Policy = p.Name, r.StartDate, r.EndDate, r.Days, r.Reason, r.Status }).ToArrayAsync());
    }

    [HttpGet("my/apply"), OwnPage("own-leave")]
    public async Task<IActionResult> Apply()
    {
        if (await leave.Own(Actor) is not { } me) return RedirectToAction(nameof(My));
        ViewBag.Balances = (await leave.Balances(leave.Today.Year, me.Id)).ToDictionary(b => b.PolicyId);
        ViewBag.Policies = (await leave.PoliciesOf(me.Id))[me.Id].Where(p => p.Active).ToArray();
        return Editor("RequestForm", "Apply for leave", "/leave/my");
    }

    [HttpPost("my"), OwnPage("own-leave")]
    public async Task<IActionResult> SendMine([FromForm] LeaveInput input)
    {
        if (await leave.Own(Actor) is not { } me) return BadRequest("No employee record is linked to this account.");
        if (!ModelState.IsValid) return BadRequest("Check the dates and the leave type.");
        return Ok(new { (await leave.Save(Actor, 0, input with { EmployeeId = me.Id })).Id });
    }

    [HttpPost("my/{id:int}/cancel"), OwnPage("own-leave")]
    public async Task<IActionResult> CancelMine(int id)
    {
        await leave.Withdraw(Actor, id);
        return Ok(new { id });
    }
}

/// <summary>Turns rule violations into readable messages, also while the leave tables are missing.</summary>
public sealed class LeaveErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var database = context.Exception as MySqlException ?? context.Exception.InnerException as MySqlException;
        var (status, message) = context.Exception is AttendanceError error ? (400, error.Message) : database?.Number switch
        {
            1146 => (503, "This page needs its database tables. Run WhitehatOne.update.sql once in the WhitehatOne database."),
            1062 => (409, "This entry already exists."),
            1205 or 1213 => (409, "Somebody else changed the same records. Try again."),
            _ => (0, "")
        };
        if (status == 0) return;
        context.Result = new ContentResult { StatusCode = status, Content = message, ContentType = "text/plain; charset=utf-8" };
        context.ExceptionHandled = true;
    }
}
