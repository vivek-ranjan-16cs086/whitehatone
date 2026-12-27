using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

/// <summary>Super Admin and HR keep their built-in access; everyone else needs the ticks saved under Access Management.</summary>
public static class ModuleAccess
{
    private static readonly object Key = new(), OwnKey = new();

    public static async Task<bool> Can(this HttpContext context, string module, string action)
    {
        var user = context.User;
        if (user.IsInRole("SuperAdmin")) return true;
        // Removing an employee has always been a Super Admin action, so HR needs an explicit tick for it.
        if (user.IsInRole("HR") && (module, action) is not ("employees", "Delete")) return true;
        return (await Grants(context)).Contains(module + "/" + action);
    }

    /// <summary>Whether one of the employee's own pages is switched on for this user. See <see cref="PermissionCatalog.OwnPages"/>.</summary>
    public static async Task<bool> Owns(this HttpContext context, string page)
    {
        if (context.User.IsInRole("SuperAdmin")) return true;
        if (context.Items[OwnKey] is not HashSet<string> hidden)
            context.Items[OwnKey] = hidden = context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } actor
                ? await context.RequestServices.GetRequiredService<AccessPolicy>().HiddenOwnPages(actor) : [];
        return !hidden.Contains(page);
    }

    public static async Task<DashboardAccess> Dashboard(this HttpContext context) => new(
        await context.Can("employees", "View"), await context.Can("attendance", "View"), await context.Can("attendance", "Approve"),
        await context.Can("leave-management", "View"), await context.Can("leave-management", "Edit"), context.User.IsInRole("SuperAdmin"),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier));

    private static async Task<HashSet<string>> Grants(HttpContext context)
    {
        if (context.Items[Key] is HashSet<string> known) return known;
        HashSet<string> grants = [];
        if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } actor)
            try { grants = await context.RequestServices.GetRequiredService<AccessPolicy>().ModuleGrants(actor); }
            catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
        context.Items[Key] = grants;
        return grants;
    }
}

/// <summary>Requires any one of the listed actions on a module.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PermitAttribute(string module, params string[] actions) : Attribute, IAsyncAuthorizationFilter
{
    public string Module => module;
    public string[] Actions => actions;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        foreach (var action in actions)
            if (await context.HttpContext.Can(module, action)) return;
        context.Result = new ForbidResult("Web");
    }
}

/// <summary>Requires one of the employee's own pages. Someone who opens a page that is switched off goes to their first page instead.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OwnPageAttribute(string page) : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (await context.HttpContext.Owns(page)) return;
        var request = context.HttpContext.Request;
        context.Result = !HttpMethods.IsGet(request.Method) || request.Headers.Accept.ToString().Contains("application/json") || request.Headers.XRequestedWith == "XMLHttpRequest"
            ? new ObjectResult(new { message = "This page is switched off for your role. Ask HR." }) { StatusCode = StatusCodes.Status403Forbidden }
            : new LocalRedirectResult("/attendance");
    }
}
