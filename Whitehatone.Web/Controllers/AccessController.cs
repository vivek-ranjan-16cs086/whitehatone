using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes="Web")]
[AutoValidateAntiforgeryToken]
[Route("access")]
public sealed class AccessController(Accounts db, AccessPolicy policy, AccessChanges changes) : AccessDataController(db,policy,changes)
{
    [HttpGet("navigation")]
    public async Task<IActionResult> Navigation() =>
        Json((await Policy.VisiblePages(Actor)).Where(AccessCatalog.Pages.ContainsKey)
            .Select(key => new { key, title = AccessCatalog.Pages[key],group=Workforce.NavigationGroup(key) }));

    [HttpGet("{page}")]
    public async Task<IActionResult> Index(string page)
    {
        if (!AccessCatalog.Pages.TryGetValue(page,out var title)) return NotFound();
        var admin = await Policy.Administrator(Actor);
        if (!admin && !await Policy.HasGrant(Actor,page,"View")) return StatusCode(403);
        ViewData["Title"] = title;
        ViewBag.Export = admin || await Policy.HasGrant(Actor,page,"Export");
        ViewBag.Print = admin || await Policy.HasGrant(Actor,page,"Print");
        ViewBag.Import = page=="workforce" && (admin || await Policy.HasGrant(Actor,page,"Import") && await Policy.HasGrant(Actor,page,"Create"));
        ViewBag.CanAdd = admin || (await Policy.MayAdminister(Actor,page) &&
            await Policy.HasGrant(Actor,page, AccessCatalog.Assignment(page) ? "Assign" : "Create"));
        return View(model:page);
    }
}
