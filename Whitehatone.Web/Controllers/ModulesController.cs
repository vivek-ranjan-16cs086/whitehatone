using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

/// <summary>The page behind a module that an administrator added under Access Management.</summary>
[Authorize(AuthenticationSchemes = "Web")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ModulesController(AccessPolicy policy) : Controller
{
    [HttpGet("/modules/{key}")]
    public async Task<IActionResult> Index(string key)
    {
        var module = (await policy.Modules()).FirstOrDefault(m => m.Added && m.Key == key);
        if (module == null) return NotFound();
        if (!await HttpContext.Can(key, "View")) return Forbid("Web");
        ViewBag.Description = await policy.Live.Where(r => r.Page == "modules" && r.Code == key).Select(r => r.Description).FirstOrDefaultAsync();
        return View(module);
    }
}
