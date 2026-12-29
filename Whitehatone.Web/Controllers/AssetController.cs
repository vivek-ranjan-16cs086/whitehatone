using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

/// <summary>Asset Inventory: the assets, who has them, and their return. Create covers allocating, Edit covers returning.</summary>
[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("assets")]
[LeaveErrors]
public sealed class AssetController(Accounts db, AssetService assets, TimeProvider clock) : Controller
{
    private const string Module = "asset-inventory";
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private ViewResult Editor(string view, string title, string saveUrl, object? record = null)
    {
        ViewData["Title"] = title;
        ViewBag.SaveUrl = saveUrl;
        ViewBag.Record = record;
        ViewBag.Today = assets.Today.ToString("yyyy-MM-dd");
        return View(view);
    }

    private Action<int> Log(string entity, string action) => id => db.Add(new SecurityAuditRecord
    {
        ActorUserId = Actor, Module = "Assets", EntityType = entity, EntityId = id.ToString(), Action = action,
        Description = "Asset inventory", AtUtc = clock.GetUtcNow(), Result = "Success"
    });

    // ----- Assets -----
    [HttpGet("inventory"), Permit(Module, "View")]
    public IActionResult List() => View();

    [HttpGet("inventory/data"), Permit(Module, "View")]
    public async Task<IActionResult> Data()
    {
        var holders = (await assets.Allocations()).Where(l => l.ReturnedOn == null).ToLookup(l => l.AssetId);
        var offices = await db.Set<Office>().AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Name);
        return Ok((await db.Set<Asset>().AsNoTracking().OrderByDescending(a => a.Id).ToListAsync()).Select(a =>
        {
            var holder = holders[a.Id].FirstOrDefault();
            return new { a.Id, a.Tag, a.Name, a.Category, a.SerialNumber, Company = offices.GetValueOrDefault(a.OfficeId ?? 0), a.Condition, a.Status,
                Employee = holder?.Employee, AllocationId = holder?.Id, a.PurchasedOn };
        }));
    }

    private async Task<ViewResult> AssetForm(int id, Asset? record)
    {
        ViewBag.Offices = await db.Set<Office>().AsNoTracking().Where(o => o.Active || record != null && o.Id == record.OfficeId).OrderBy(o => o.Name).ToArrayAsync();
        ViewBag.Categories = Asset.Categories.Concat(await db.Set<Asset>().Select(a => a.Category).Distinct().ToArrayAsync())
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return Editor("Form", id == 0 ? "Add asset" : "Edit asset", "/assets/inventory/" + id, record);
    }

    [HttpGet("inventory/add"), Permit(Module, "Create")]
    public async Task<IActionResult> Add() => await AssetForm(0, null);

    [HttpGet("inventory/{id:int}/edit"), Permit(Module, "Edit")]
    public async Task<IActionResult> Edit(int id) =>
        await db.Set<Asset>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id) is { } asset ? await AssetForm(id, asset) : NotFound();

    [HttpGet("inventory/{id:int}/view"), Permit(Module, "View")]
    public async Task<IActionResult> Details(int id)
    {
        var asset = await db.Set<Asset>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (asset == null) return NotFound();
        ViewBag.Company = await db.Set<Office>().Where(o => o.Id == asset.OfficeId).Select(o => o.Name).FirstOrDefaultAsync();
        ViewBag.History = await assets.Allocations(assetId: id);
        return View("View", asset);
    }

    [HttpPost("inventory/0"), Permit(Module, "Create")]
    public async Task<IActionResult> Create([FromForm] AssetInput input) => Ok(new { (await assets.Save(0, input, Log("Asset", "Created"))).Id });

    [HttpPost("inventory/{id:int:min(1)}"), Permit(Module, "Edit")]
    public async Task<IActionResult> Update(int id, [FromForm] AssetInput input) => Ok(new { (await assets.Save(id, input, Log("Asset", "Updated"))).Id });

    [HttpPost("inventory/{id:int}/delete"), Permit(Module, "Delete")]
    public async Task<IActionResult> Delete(int id) => await assets.Delete(id, Log("Asset", "Deleted")) ? Ok(new { id }) : NotFound();

    // ----- Allocation and return -----
    [HttpGet("allocations"), Permit(Module, "View")]
    public IActionResult Allocations() => View();

    [HttpGet("allocations/data"), Permit(Module, "View")]
    public async Task<IActionResult> AllocationData() => Ok(await assets.Allocations());

    [HttpGet("allocations/add"), Permit(Module, "Create")]
    public async Task<IActionResult> Allocate(int? asset, int? employee)
    {
        ViewBag.Assets = await db.Set<Asset>().AsNoTracking().Where(a => a.Status == Asset.Available).OrderBy(a => a.Name).ThenBy(a => a.Tag).ToArrayAsync();
        ViewBag.Staff = await assets.Staff().OrderBy(e => e.Name).ToArrayAsync();
        return Editor("AllocationForm", "Allocate asset", "/assets/allocations/0", new { assetId = asset, employeeId = employee, givenOn = assets.Today });
    }

    private async Task<IActionResult> OpenForm(int id, string view, string title, string url, Func<AllocationRow, object> record)
    {
        var item = (await assets.Allocations()).SingleOrDefault(l => l.Id == id);
        if (item == null) return NotFound();
        if (item.ReturnedOn != null) return Conflict("This asset was already returned.");
        ViewBag.Allocation = item;
        return Editor(view, title, url, record(item));
    }

    [HttpGet("allocations/{id:int}/edit"), Permit(Module, "Edit")]
    public Task<IActionResult> EditAllocation(int id) => OpenForm(id, "AllocationForm", "Edit allocation", "/assets/allocations/" + id, l => new { l.GivenOn, l.DueOn, l.Note });

    [HttpGet("allocations/{id:int}/return"), Permit(Module, "Edit")]
    public Task<IActionResult> ReturnForm(int id) => OpenForm(id, "ReturnForm", "Return asset", $"/assets/allocations/{id}/return", l => new { condition = l.ConditionOut });

    [HttpPost("allocations/0"), Permit(Module, "Create")]
    public async Task<IActionResult> SaveAllocation([FromForm] AllocationInput input) => Ok(new { id = await assets.Allocate(0, input, Actor, Log("Allocation", "Allocated")) });

    [HttpPost("allocations/{id:int:min(1)}"), Permit(Module, "Edit")]
    public async Task<IActionResult> UpdateAllocation(int id, [FromForm] AllocationInput input) => Ok(new { id = await assets.Allocate(id, input, Actor, Log("Allocation", "Updated")) });

    [HttpPost("allocations/{id:int}/return"), Permit(Module, "Edit")]
    public async Task<IActionResult> SaveReturn(int id, [FromForm] ReturnInput input)
    {
        await assets.Return(id, input, Actor, Log("Allocation", "Returned"));
        return Ok(new { id });
    }

    [HttpPost("allocations/{id:int}/delete"), Permit(Module, "Delete")]
    public async Task<IActionResult> DeleteAllocation(int id) => await assets.DeleteAllocation(id, Log("Allocation", "Deleted")) ? Ok(new { id }) : NotFound();
}
