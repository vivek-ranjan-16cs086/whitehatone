using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

/// <summary>Everything about one employee on a single page, opened with the eye button in the Employees list.</summary>
[Authorize(AuthenticationSchemes = "Web")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EmployeeController(Accounts db, AccessPolicy policy, AssetService assets) : Controller
{
    [HttpGet("/attendance/employees/{id:int}/view"), Permit("employees", "View")]
    public async Task<IActionResult> Index(int id)
    {
        var actor = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var person = await Workforce.Directory(db).AsNoTracking().SingleOrDefaultAsync(e => e.Id == id && !e.Archived);
        if (person == null) return NotFound();
        var employee = await db.Set<Employee>().AsNoTracking().SingleAsync(e => e.Id == id);
        var details = await db.Set<EmployeeDetails>().AsNoTracking().SingleOrDefaultAsync(d => d.EmployeeId == id) ?? new();
        var admin = await policy.Administrator(actor);
        var edit = await HttpContext.Can("employees", "Edit");
        var titles = await policy.ModuleTitles();

        // The same rules as the record pages: each section needs its own permission and shows only permitted records.
        var sections = new List<EmployeeSection>();
        foreach (var page in EmployeeSection.Pages)
        {
            if (!admin && !await policy.HasGrant(actor, page, "View")) continue;
            var rows = await (await policy.Allowed(actor, page, "View")).AsNoTracking().Where(r => r.EmployeeId == id && !r.Archived)
                .OrderByDescending(r => r.Id).Take(100).ToArrayAsync();
            var ids = rows.Select(r => r.Id).ToArray();
            var manage = person.Active && await policy.MayAdminister(actor, page);
            async Task<HashSet<int>> May(string action) => !manage || page is "transfers" or "promotions" ? [] :
                (await (await policy.Allowed(actor, page, action)).Where(r => ids.Contains(r.Id) && !r.IsSystem).Select(r => r.Id).ToArrayAsync()).ToHashSet();
            var add = manage && (admin || await policy.HasGrant(actor, page, AccessCatalog.Assignment(page) ? "Assign" : "Create"));
            // An employee has one manager, so the existing line is edited instead.
            if (page == "hierarchy" && rows.Length > 0) add = false;
            sections.Add(new(page, titles.GetValueOrDefault(page, AccessCatalog.Pages[page]), rows, add, await May("Edit"), await May("Delete")));
        }

        var managers = sections.SelectMany(s => s.Rows).Where(r => r.ManagerId != null).Select(r => r.ManagerId!.Value).ToArray();
        var offices = await db.Set<Office>().ToDictionaryAsync(o => o.Id, o => o.Name);
        var attendance = await HttpContext.Can("attendance", "View") ? await db.Set<Punch>().AsNoTracking().Where(p => p.EmployeeId == id)
            .OrderByDescending(p => p.At).Take(10).ToArrayAsync() : null;
        if (attendance is { Length: > 0 })
        {
            var reviews = await PunchReviews.Load(db, attendance.Min(p => p.Day), attendance.Max(p => p.Day), id);
            foreach (var punch in attendance) punch.Approval = reviews.GetValueOrDefault(punch.Id)?.Status;
        }
        AllocationRow[]? allocated = null;
        // The page keeps working before the asset tables are added.
        if (await HttpContext.Can("asset-inventory", "View"))
            try { allocated = await assets.Allocations(employeeId: id); }
            catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
        return View("~/Views/Staff/Employees/View.cshtml", new EmployeeView(person, details,
            await db.Set<JobRole>().Where(r => r.Id == employee.JobRoleId).Select(r => r.Name).FirstOrDefaultAsync(),
            offices, await db.Set<Shift>().Where(s => s.Id == employee.ShiftId).Select(s => s.Name).FirstOrDefaultAsync(),
            await db.Set<Employee>().Where(e => managers.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name),
            admin || edit ? await (from m in policy.Live join r in policy.Live on m.RoleId equals (int?)r.Id
                where m.Page == "employee-roles" && m.EmployeeId == id select r.Name).ToArrayAsync() : [],
            sections, allocated,
            attendance,
            // Contact details are on the edit form, so whoever may open that form may read them here.
            ShowPersonal: admin || edit || employee.UserId == actor,
            CanEdit: edit && person.Active,
            CanSwitch: employee.UserId != actor && await (await policy.Allowed(actor, "workforce", "Edit")).AnyAsync(e => e.Id == id)));
    }
}
