using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("organization")]
public sealed class OrganizationController(Accounts db, TimeProvider clock) : Controller
{
    private static readonly Dictionary<string, string> Modules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["companies"] = "Companies",
        ["branches"] = "Branches",
        ["office-locations"] = "Office Locations",
        ["departments"] = "Departments",
        ["designations"] = "Designations",
        ["teams"] = "Teams",
        ["employment-types"] = "Employment Types",
        ["employee-grades"] = "Employee Grades"
    };

    [HttpGet("{kind}"), Permit("organisation", "View")]
    public IActionResult Index(string kind)
    {
        if (!Modules.TryGetValue(kind, out var title)) return NotFound();
        ViewData["Title"] = title;
        ViewBag.Kind = kind;
        ViewBag.ModuleTitle = title;
        ViewBag.Modules = Modules;
        return View($"~/Views/Organization/{kind}/List.cshtml");
    }

    [HttpGet("{kind}/add"), Permit("organisation", "Create")]
    public IActionResult Add(string kind)
    {
        if (!Modules.TryGetValue(kind, out var title)) return NotFound();
        ViewData["Title"] = "Add · " + title;
        ViewBag.Kind = kind;
        ViewBag.ModuleTitle = title;
        ViewBag.SaveUrl = "/organization/" + kind;
        return View($"~/Views/Organization/{kind}/Add.cshtml");
    }

    [HttpGet("{kind}/{id:int}/edit"), Permit("organisation", "Edit")]
    public async Task<IActionResult> Edit(string kind, int id)
    {
        if (!Modules.TryGetValue(kind, out var title)) return NotFound();
        var item = await db.Set<OrganizationCatalog>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Kind == kind);
        if (item == null) return NotFound();
        ViewData["Title"] = "Edit · " + title;
        ViewBag.Kind = kind;
        ViewBag.ModuleTitle = title;
        ViewBag.Record = item;
        ViewBag.SaveUrl = $"/organization/{kind}/{id}";
        return View($"~/Views/Organization/{kind}/Edit.cshtml");
    }

    [HttpGet("{kind}/data"), Permit("organisation", "View")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Data(string kind, int draw=0, int start = 0, int length = 25, string? search = null,
        string? sort=null, bool descending=false, DateOnly? date=null)
    {
        if (!Modules.ContainsKey(kind)) return NotFound();
        var query = db.Set<OrganizationCatalog>().AsNoTracking().Where(x => x.Kind == kind);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Name.Contains(term) || (x.Code != null && x.Code.Contains(term)));
        }
        if (date is { } day)
        {
            var range = ListDate.Utc(day);
            DateTimeOffset from = range.From, to = range.To;
            query = query.Where(x => x.CreatedUtc >= from && x.CreatedUtc < to);
        }
        var recordsTotal = await db.Set<OrganizationCatalog>().CountAsync(x => x.Kind == kind);
        var recordsFiltered = await query.CountAsync();
        var ordered=sort switch {
            "code"=>descending?query.OrderByDescending(x=>x.Code):query.OrderBy(x=>x.Code),
            "description"=>descending?query.OrderByDescending(x=>x.Description):query.OrderBy(x=>x.Description),
            "createdUtc"=>descending?query.OrderByDescending(x=>x.CreatedUtc):query.OrderBy(x=>x.CreatedUtc),
            "active"=>descending?query.OrderByDescending(x=>x.Active):query.OrderBy(x=>x.Active),
            _=>descending?query.OrderByDescending(x=>x.Name):query.OrderBy(x=>x.Name)
        };
        var rows = await ordered.ThenBy(x=>x.Id).Skip(Math.Max(0,start)).Take(Math.Clamp(length, 1, 100))
            .Select(x => new { x.Id, x.Name, x.Code, x.Description, x.Active, x.CreatedUtc }).ToArrayAsync();
        return Json(new { draw, recordsTotal, recordsFiltered, data = rows });
    }

    [HttpPost("{kind}"), Permit("organisation", "Create")]
    public async Task<IActionResult> Create(string kind, [FromForm] OrganizationCatalog input)
    {
        if (!Modules.ContainsKey(kind)) return NotFound();
        input.Kind = kind;
        input.Name = input.Name?.Trim() ?? "";
        input.Code = string.IsNullOrWhiteSpace(input.Code) ? null : input.Code.Trim();
        if (string.IsNullOrWhiteSpace(input.Name)) return BadRequest("Name is required.");
        if (input.Code != null && await db.Set<OrganizationCatalog>().AnyAsync(x => x.Kind == kind && x.Code == input.Code))
            return Conflict("Code already exists.");
        if (await db.Set<OrganizationCatalog>().AnyAsync(x => x.Kind == kind && x.Name == input.Name))
            return Conflict("Name already exists.");
        var now = clock.GetUtcNow();
        input.CreatedUtc = now;
        input.UpdatedUtc = now;
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("{kind}/{id:int}"), Permit("organisation", "Edit")]
    public async Task<IActionResult> Update(string kind, int id, [FromForm] OrganizationCatalog input)
    {
        if (!Modules.ContainsKey(kind)) return NotFound();
        var item = await db.Set<OrganizationCatalog>().SingleOrDefaultAsync(x => x.Id == id && x.Kind == kind);
        if (item == null) return NotFound();
        if(string.IsNullOrWhiteSpace(input.Name))return BadRequest("Name is required.");
        if(await db.Set<OrganizationCatalog>().AnyAsync(x=>x.Id!=id && x.Kind==kind &&
            (x.Name==input.Name.Trim() || input.Code!=null && input.Code!="" && x.Code==input.Code.Trim())))
            return Conflict("Name or code already exists.");
        item.Name = input.Name?.Trim() ?? "";
        item.Code = string.IsNullOrWhiteSpace(input.Code) ? null : input.Code.Trim();
        item.Description = input.Description?.Trim();
        item.Active = input.Active;
        item.UpdatedUtc = clock.GetUtcNow();
        await db.SaveChangesAsync();
        return Ok(new { item.Id });
    }
}
