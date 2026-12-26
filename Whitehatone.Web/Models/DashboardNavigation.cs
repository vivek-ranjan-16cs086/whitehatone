using System.Security.Claims;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

/// <summary>Module is set when the page's buttons depend on the ticks of a <see cref="PermissionCatalog"/> module.</summary>
public sealed record NavigationLink(string Title, string Url, string Icon, string? Module = null);

/// <summary>A sidebar entry. One link, or a tabbed section, is a direct link; only the rest open as a list.</summary>
public sealed record NavigationGroup(string Title, string Icon, NavigationLink[] Links, bool Tabs = true)
{
    public bool Direct => Tabs || Links.Length == 1;
}

public static class DashboardNavigation
{
    private static readonly object Key = new();

    public static async Task<NavigationGroup[]> For(HttpContext context)
    {
        if (context.Items[Key] is NavigationGroup[] known) return known;
        string[] visible = [];
        if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } actor)
            try { visible = await context.RequestServices.GetRequiredService<AccessPolicy>().VisiblePages(actor); }
            catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
        var groups = await Build(context, visible.ToHashSet(StringComparer.Ordinal));
        context.Items[Key] = groups;
        return groups;
    }

    /// <summary>The most specific match, so /dashboard/activity does not also select /dashboard.</summary>
    public static NavigationLink? Selected(NavigationGroup[] groups, PathString path)
    {
        var current = path.Value?.TrimEnd('/') ?? "";
        if (current.Equals("/attendance", StringComparison.OrdinalIgnoreCase)) current = "/attendance/punch";
        bool Under(string root) => current.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            current.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        return groups.SelectMany(group => group.Links).Where(link => Under(link.Url) ||
            link.Url == "/attendance/manage" && Under("/attendance/offices") ||
            link.Url == "/attendance/calendar" && Under("/attendance/timecard") ||
            link.Url == "/organization/companies" && Under("/organization")).MaxBy(link => link.Url.Length);
    }

    private static async Task<NavigationGroup[]> Build(HttpContext context, HashSet<string> visible)
    {
        var user = context.User;
        var manager = user.IsInRole("SuperAdmin") || user.IsInRole("HR");
        var groups = new List<NavigationGroup>();
        async Task<NavigationLink[]> Module(string module, string action, params (string Title, string Url)[] pages) =>
            await context.Can(module, action) ? pages.Select(p => new NavigationLink(p.Title, p.Url, "", module)).ToArray() : [];
        NavigationLink[] Records(params (string Page, string Title)[] pages) =>
            pages.Where(p => visible.Contains(p.Page)).Select(p => new NavigationLink(p.Title, "/access/" + p.Page, "")).ToArray();
        void Add(string title, string icon, params NavigationLink[] links)
        {
            if (links.Length > 0) groups.Add(new(title, icon, links));
        }

        if ((await context.Dashboard()).Any) Add("Dashboard", "dashboard", new NavigationLink("Dashboard", "/dashboard", ""));
        NavigationLink[] access = [new("Modules", "/access/modules", "columns"), new("Roles", "/access/roles", "team"),
            new("Permissions", "/access/role-permissions", "check")];
        access = access.Where(link => visible.Contains(link.Url["/access/".Length..])).ToArray();
        if (access.Length > 0) groups.Add(new("Access Management", "shield", access, Tabs: false));
        Add("Employees", "team",
        [
            ..await Module("employees", "View", ("Employees", "/attendance/employees"), ("Job roles", "/attendance/roles")),
            ..Records(("workforce", "Profiles"), ("hierarchy", "Hierarchy"), ("documents", "Documents"), ("contacts", "Contacts"),
                ("transfers", "Transfers"), ("promotions", "Promotions"), ("employee-devices", "Devices"), ("asset-records", "Assets"), ("employee-roles", "Access roles"))
        ]);
        Add("Attendance", "clock",
        [
            ..await Module("attendance", "View", ("Daily reports", "/attendance/reports"), ("Calendar", "/attendance/calendar"),
                ("Requests", "/attendance/admin/management")),
            ..await Module("attendance", "Create", ("Manual entry", "/attendance/manual")),
            ..await Module("attendance-setup", "View", ("Shifts", "/attendance/shifts"), ("Offices", "/attendance/manage"))
        ]);
        Add("Leave", "calendar",
            [..await Module("leave", "View", ("Leave types", "/leave/types")), ..Records(("leave-records", "Leave records"))]);
        Add("Payroll", "wallet",
            [..await Module("payroll", "View", ("Salary components", "/payroll")), ..Records(("salary-records", "Salary records"))]);
        Add("Performance", "chart",
            [..await Module("performance", "View", ("KPIs", "/performance")), ..Records(("performance-records", "Performance records"))]);
        Add("Tasks", "briefcase", await Module("tasks", "View", ("Tasks", "/work")));
        Add("Recruitment", "person", await Module("recruitment", "View", ("Recruitment", "/enterprise/recruitment")));
        Add("HR requests", "file", await Module("hr-requests", "View", ("HR requests", "/enterprise/hr")));
        Add("Organisation lists", "building", await Module("organisation", "View", ("Organisation lists", "/organization/companies")));
        Add("Company setup", "location", Records(("companies", "Companies"), ("branches", "Branches"), ("locations", "Locations"),
            ("departments", "Departments"), ("designations", "Designations"), ("teams", "Teams"),
            ("employment-types", "Employment types"), ("grades", "Grades")));
        if (user.IsInRole("SuperAdmin")) Add("Activity log", "history", new NavigationLink("Activity log", "/dashboard/activity", ""));

        NavigationLink[] own =
        [
            new("Record attendance", "/attendance/punch", "camera"), new("Attendance history", "/attendance/history", "history"),
            new("My leave", "/leave", "calendar"), new("My shift", "/attendance/my-shift", "clock")
        ];
        if (manager) groups.Add(new("My workspace", "person", own, Tabs: false));
        else foreach (var link in own) Add(link.Title, link.Icon, link);
        Add("My account", "settings", new NavigationLink("Profile", "/account/profile", ""),
            new NavigationLink("Photo", "/account/photo", ""), new NavigationLink("Password", "/account/password", ""));
        return [..groups];
    }
}
