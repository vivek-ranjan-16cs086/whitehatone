using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("leave")]
public sealed class LeaveController(Accounts db, LeaveService leaveService, TimeProvider clock) : Controller
{
    private const string Admin = "SuperAdmin,HR";
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet]
    public IActionResult Index() => View();

    [HttpGet("types"), Authorize(Roles = Admin)]
    public IActionResult Types() => View("Types/List");

    [HttpGet("types/add"), Authorize(Roles = Admin)]
    public IActionResult AddType()
    {
        ViewData["Title"] = "Add leave type";
        ViewBag.SaveUrl = "/leave/types";
        return View("Types/Add");
    }

    [HttpGet("types/{id:int}/edit"), Authorize(Roles = Admin)]
    public async Task<IActionResult> EditType(int id)
    {
        var item = await db.Set<LeaveType>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        ViewData["Title"] = "Edit leave type";
        ViewBag.Record = item;
        ViewBag.SaveUrl = "/leave/types";
        return View("Types/Edit");
    }

    [HttpGet("types/data"), Authorize(Roles = Admin)]
    public async Task<IActionResult> TypesData()
    {
        var rows = await db.Set<LeaveType>().AsNoTracking().OrderBy(x => x.Name).ToArrayAsync();
        return Ok(rows);
    }

    [HttpPost("types"), Authorize(Roles = Admin)]
    public async Task<IActionResult> SaveType([FromForm] LeaveType input)
    {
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
        if (input.EndDate < input.StartDate) return BadRequest("End date cannot precede start date.");
        if (!await db.Set<LeaveType>().AnyAsync(x => x.Id == input.LeaveTypeId && x.Active))
            return BadRequest("Leave type is unavailable.");
        input.EmployeeId = employee.Id;
        input.Status = "Pending";
        input.SubmittedUtc = clock.GetUtcNow();
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("applications/{id:long}/approve"), Authorize(Roles = Admin)]
    public async Task<IActionResult> Approve(long id)
    {
        try { await leaveService.ApproveApplication(id, Actor); return Ok(new { success = true }); }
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
