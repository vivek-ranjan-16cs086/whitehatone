using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes="Web")]
[AutoValidateAntiforgeryToken]
[Route("access")]
public sealed class AccessController(Accounts db, AccessPolicy policy, AccessChanges changes) : AccessDataController(db,policy,changes)
{
    [HttpGet("navigation")]
    public async Task<IActionResult> Navigation()
    {
        var pages = await Policy.VisiblePages(Actor);
        return Json(new { pages, groups = await Whitehatone.Web.Models.DashboardNavigation.For(HttpContext) });
    }

    [HttpGet("{page}")]
    public async Task<IActionResult> Index(string page)
    {
        // The former separate companies page.
        if (page == "companies") return LocalRedirect("/attendance/manage");
        if (!AccessCatalog.Pages.TryGetValue(page,out var title)) return NotFound();
        var admin = await Policy.Administrator(Actor);
        if (!admin && !await Policy.HasGrant(Actor,page,"View")) return StatusCode(403);
        ViewData["Title"] = title;
        ViewBag.Export = admin || await Policy.HasGrant(Actor,page,"Export");
        ViewBag.Print = admin || await Policy.HasGrant(Actor,page,"Print");
        ViewBag.Import = page=="workforce" && (admin || await Policy.HasGrant(Actor,page,"Import") && await Policy.HasGrant(Actor,page,"Create"));
        ViewBag.CanAdd = admin || (await Policy.MayAdminister(Actor,page) &&
            await Policy.HasGrant(Actor,page, AccessCatalog.Assignment(page) ? "Assign" : "Create"));
        if (page == "modules") await changes.RegisterModules(Actor);
        if (page == "role-permissions") await changes.RegisterModules(Actor);
        if (CompanySetup.Pages.Contains(page)) await changes.RegisterDepartments(Actor);
        if (page is "roles" or "role-permissions") await changes.ReleaseRoles(Actor);
        if (page == "role-permissions" && await Policy.MayAdminister(Actor, page))
            ViewBag.Roles = await Policy.Live.AsNoTracking().Where(r => r.Page == "roles" && !(r.IsSystem && r.Code == "SUPERADMIN")).OrderBy(r => r.Name).ToArrayAsync();
        return View($"~/Views/Access/{page}/List.cshtml", page);
    }

    [HttpGet("{page}/add")]
    public async Task<IActionResult> Add(string page)
    {
        if (!AccessCatalog.Pages.TryGetValue(page, out var title)) return NotFound();
        if (!await Policy.Administrator(Actor) &&
            (!await Policy.HasGrant(Actor, page, "View") || !await Policy.MayAdminister(Actor, page) ||
             !await Policy.HasGrant(Actor, page, AccessCatalog.Assignment(page) ? "Assign" : "Create")))
            return StatusCode(403);
        ViewData["Title"] = "Add · " + title + await EmployeeName();
        return View($"~/Views/Access/{page}/Add.cshtml", page);
    }

    [HttpGet("{page}/{id:int}/edit")]
    public async Task<IActionResult> Edit(string page, int id) => await Editor(page, id, false);

    [HttpGet("{page}/{id:int}/view")]
    public async Task<IActionResult> Record(string page, int id) => await Editor(page, id, true);

    // Forms opened from the page of an employee name that employee.
    private async Task<string> EmployeeName() => int.TryParse(Request.Query["employee"], out var id) && await HttpContext.Can("employees", "View") &&
        await db.Set<Employee>().Where(e => e.Id == id).Select(e => e.Name).SingleOrDefaultAsync() is { } name ? " · " + name : "";

    private async Task<IActionResult> Editor(string page, int id, bool readOnly)
    {
        if (!AccessCatalog.Pages.TryGetValue(page, out var title)) return NotFound();
        var visible = await Policy.Allowed(Actor, page, "View");
        if (!await visible.AnyAsync(r => r.Id == id)) return NotFound();
        if (!readOnly && (page is "transfers" or "promotions" || !await Policy.MayAdminister(Actor, page) ||
            !await (await Policy.Allowed(Actor, page, "Edit")).AnyAsync(r => r.Id == id && !r.Archived && !r.IsSystem)))
            return StatusCode(403);
        ViewData["Title"] = (readOnly ? "View · " : "Edit · ") + title + await EmployeeName();
        ViewBag.RecordId = id;
        ViewBag.ReadOnly = readOnly;
        return View(readOnly ? "~/Views/Access/_Record.cshtml" : $"~/Views/Access/{page}/Edit.cshtml", page);
    }
}
