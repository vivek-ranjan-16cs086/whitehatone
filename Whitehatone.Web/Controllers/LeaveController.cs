using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("leave")]
public sealed class LeaveController(Accounts db, LeaveService leaveService, TimeProvider clock) : Controller
{
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet]
    public IActionResult Index() => View("Applications/List");

    [HttpGet("add")]
    public async Task<IActionResult> AddApplication()
    {
        ViewData["Title"] = "Apply for leave";
        ViewBag.SaveUrl = "/leave/applications";
        ViewBag.LeaveTypes = await ActiveTypes();
        return View("Applications/Add");
    }

    [HttpGet("{id:long}/edit")]
    public async Task<IActionResult> EditApplication(long id)
    {
        var item = await OwnApplication(id);
        if (item == null) return NotFound();
        if (item.Status != "Pending") return Conflict("Only pending leave applications can be edited.");
        ViewData["Title"] = "Edit leave application";
        ViewBag.Record = item;
        ViewBag.SaveUrl = $"/leave/applications/{id}/edit";
        ViewBag.LeaveTypes = await ActiveTypes();
        return View("Applications/Edit");
    }

    private Task<LeaveType[]> ActiveTypes() =>
        db.Set<LeaveType>().AsNoTracking().Where(x => x.Active).OrderBy(x => x.Name).ToArrayAsync();

    private async Task<LeaveApplication?> OwnApplication(long id) =>
        await (from application in db.Set<LeaveApplication>()
               join employee in db.Set<Employee>() on application.EmployeeId equals employee.Id
               where application.Id == id && employee.UserId == Actor
               select application).SingleOrDefaultAsync();

    private async Task<string?> ApplicationError(LeaveApplication input) =>
        input.EndDate < input.StartDate ? "End date cannot precede start date." :
        input.RequestedDays <= 0 ? "Requested days must be greater than zero." :
        input.Reason?.Length > 1000 ? "Reason must be 1000 characters or fewer." :
        !await db.Set<LeaveType>().AnyAsync(x => x.Id == input.LeaveTypeId && x.Active) ? "Leave type is unavailable." : null;

    [HttpGet("applications")]
    public async Task<IActionResult> Applications() =>
        Ok(await (from application in db.Set<LeaveApplication>()
                  join employee in db.Set<Employee>() on application.EmployeeId equals employee.Id
                  join type in db.Set<LeaveType>() on application.LeaveTypeId equals type.Id
                  where employee.UserId == Actor
                  orderby application.StartDate descending, application.Id descending
                  select new { application.Id, LeaveType = type.Name, application.StartDate, application.EndDate,
                      application.RequestedDays, application.Reason, application.Status }).Take(500).ToArrayAsync());

    [HttpPost("applications/{id:long}/edit")]
    public async Task<IActionResult> UpdateApplication(long id, [FromForm] LeaveApplication input)
    {
        if (!ModelState.IsValid) return BadRequest("Check the leave application fields.");
        var item = await OwnApplication(id);
        if (item == null) return NotFound();
        if (item.Status != "Pending") return Conflict("Only pending leave applications can be edited.");
        // Changing an application part-way through approval would alter what was already approved.
        if (await db.Set<LeaveApproval>().AnyAsync(x => x.ApplicationId == id && x.Status != "Pending"))
            return Conflict("Approval has started. Cancel this application and submit a new one.");
        if (await ApplicationError(input) is { } error) return BadRequest(error);
        item.LeaveTypeId = input.LeaveTypeId; item.StartDate = input.StartDate; item.EndDate = input.EndDate;
        item.RequestedDays = input.RequestedDays; item.HalfDay = input.HalfDay; item.Reason = input.Reason?.Trim();
        await db.SaveChangesAsync();
        return Ok(new { item.Id });
    }

    [HttpGet("types"), Permit("leave", "View")]
    public IActionResult Types() => View("Types/List");

    [HttpGet("types/add"), Permit("leave", "Create")]
    public IActionResult AddType()
    {
        ViewData["Title"] = "Add leave type";
        ViewBag.SaveUrl = "/leave/types";
        return View("Types/Add");
    }

    [HttpGet("types/{id:int}/edit"), Permit("leave", "Edit")]
    public async Task<IActionResult> EditType(int id)
    {
        var item = await db.Set<LeaveType>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        ViewData["Title"] = "Edit leave type";
        ViewBag.Record = item;
        ViewBag.SaveUrl = "/leave/types";
        return View("Types/Edit");
    }

    [HttpGet("types/data"), Permit("leave", "View")]
    public async Task<IActionResult> TypesData()
    {
        var rows = await db.Set<LeaveType>().AsNoTracking().OrderBy(x => x.Name).ToArrayAsync();
        return Ok(rows);
    }

    [HttpPost("types"), Permit("leave", "Create", "Edit")]
    public async Task<IActionResult> SaveType([FromForm] LeaveType input)
    {
        if (!await HttpContext.Can("leave", input.Id == 0 ? "Create" : "Edit")) return Forbid("Web");
        input.Company = input.Company?.Trim() ?? "";
        input.Code = input.Code?.Trim() ?? "";
        input.Name = input.Name?.Trim() ?? "";
        if (input.Company.Length == 0 || input.Code.Length == 0 || input.Name.Length == 0)
            return BadRequest("Company, code and name are required.");
        if (input.Id == 0)
        {
            if (await db.Set<LeaveType>().AnyAsync(x => x.Company == input.Company && (x.Code == input.Code || x.Name == input.Name)))
                return Conflict("Leave type code or name already exists.");
            db.Add(input);
        }
        else
        {
            var item = await db.Set<LeaveType>().FindAsync(input.Id);
            if (item == null) return NotFound();
            var inUse = await db.Set<LeaveApplication>().AnyAsync(x => x.LeaveTypeId == item.Id) ||
                        await db.Set<LeavePolicy>().AnyAsync(x => x.LeaveTypeId == item.Id);
            if (inUse && (item.Code != input.Code || item.Company != input.Company))
                return Conflict("Historical leave transactions prevent changing company or code.");
            item.Company = input.Company;
            item.Code = input.Code;
            item.Name = input.Name;
            item.Paid = input.Paid;
            item.Active = input.Active;
        }
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpGet("balances")]
    public async Task<IActionResult> Balances()
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        if (employee == null) return BadRequest("No employee record is linked to this account.");
        var types = await db.Set<LeaveType>().AsNoTracking().Where(x => x.Active).OrderBy(x => x.Name).ToArrayAsync();
        var balances = new List<object>();
        foreach (var type in types) balances.Add(new { type.Id, type.Name, Balance = await leaveService.Balance(employee.Id, type.Id) });
        return Ok(balances);
    }

    [HttpPost("applications")]
    public async Task<IActionResult> Apply([FromForm] LeaveApplication input)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        if (employee == null) return BadRequest("No employee record is linked to this account.");
        if (!ModelState.IsValid) return BadRequest("Check the leave application fields.");
        if (await ApplicationError(input) is { } error) return BadRequest(error);
        input.Id = 0;
        input.EmployeeId = employee.Id;
        input.Status = "Pending";
        input.SubmittedUtc = clock.GetUtcNow();
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("applications/{id:long}/approve"), Permit("leave", "Approve")]
    public async Task<IActionResult> Approve(long id)
    {
        try { await leaveService.ApproveApplication(id, Actor); return Ok(new { success = true }); }
        catch (AttendanceError error) { return BadRequest(error.Message); }
    }

    [HttpPost("applications/{id:long}/reject"), Permit("leave", "Approve")]
    public async Task<IActionResult> Reject(long id)
    {
        try { await leaveService.RejectApplication(id, Actor); return Ok(new { success = true }); }
        catch (AttendanceError error) { return BadRequest(error.Message); }
    }

    [HttpPost("applications/{id:long}/cancel")]
    public async Task<IActionResult> Cancel(long id)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        var application = await db.Set<LeaveApplication>().FindAsync(id);
        if (application == null) return NotFound();
        if (employee == null || application.EmployeeId != employee.Id) return Forbid();
        if (application.Status == "Approved") return Conflict("Approved leave requires cancellation approval.");
        if (application.Status != "Pending") return Conflict("Leave cannot be cancelled.");
        application.Status = "Cancelled";
        await db.SaveChangesAsync();
        return Ok(new { application.Id, application.Status });
    }

    [HttpGet("holidays")]
    public async Task<IActionResult> Holidays(DateOnly? from = null, DateOnly? to = null)
    {
        var start = from ?? new DateOnly(clock.GetUtcNow().Year, 1, 1);
        var end = to ?? new DateOnly(clock.GetUtcNow().Year, 12, 31);
        var rows = await db.Set<Holiday>().AsNoTracking()
            .Where(x => x.Active && x.HolidayDate >= start && x.HolidayDate <= end)
            .OrderBy(x => x.HolidayDate).ToArrayAsync();
        return Ok(rows);
    }
}
