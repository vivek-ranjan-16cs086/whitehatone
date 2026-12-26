using System.Security.Claims;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

/// <summary>Module is set when the page's buttons depend on the ticks of a <see cref="PermissionCatalog"/> module.</summary>
public sealed record NavigationLink(string Title, string Url, string Icon, string? Module = null);

/// <summary>A sidebar entry. A single page is a direct link; several pages open as a list below it.</summary>
public sealed record NavigationGroup(string Title, string Icon, NavigationLink[] Links)
{
    public bool Direct => Links.Length == 1;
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
        async Task<NavigationLink[]> Module(string module, string action, params (string Title, string Url, string Icon)[] pages) =>
            await context.Can(module, action) ? pages.Select(p => new NavigationLink(p.Title, p.Url, p.Icon, module)).ToArray() : [];
        NavigationLink[] Records(params (string Page, string Title, string Icon)[] pages) =>
            pages.Where(p => visible.Contains(p.Page)).Select(p => new NavigationLink(p.Title, "/access/" + p.Page, p.Icon)).ToArray();
        void Add(string title, string icon, params NavigationLink[] links)
        {
            if (links.Length > 0) groups.Add(new(title, icon, links));
        }

        if ((await context.Dashboard()).Any) Add("Dashboard", "dashboard", new NavigationLink("Dashboard", "/dashboard", ""));
        NavigationLink[] access = [new("Modules", "/access/modules", "columns"), new("Roles", "/access/roles", "team"),
            new("Permissions", "/access/role-permissions", "check")];
        access = access.Where(link => visible.Contains(link.Url["/access/".Length..])).ToArray();
        if (access.Length > 0) groups.Add(new("Access Management", "shield", access));
        Add("Employees", "team",
        [
            ..await Module("employees", "View", ("Employees", "/attendance/employees", "team"), ("Job roles", "/attendance/roles", "briefcase")),
            ..Records(("workforce", "Profiles", "person"), ("hierarchy", "Hierarchy", "hierarchy"), ("documents", "Documents", "file"), ("contacts", "Contacts", "question"),
                ("transfers", "Transfers", "arrow"), ("promotions", "Promotions", "chart"), ("employee-devices", "Devices", "shield"), ("asset-records", "Assets", "briefcase"), ("employee-roles", "Access roles", "shield"))
        ]);
        Add("Attendance", "clock",
        [
            ..await Module("attendance", "View", ("Daily reports", "/attendance/reports", "file"), ("Calendar", "/attendance/calendar", "calendar"),
                ("Requests", "/attendance/admin/management", "question")),
            ..await Module("attendance", "Create", ("Manual entry", "/attendance/manual", "edit")),
            ..await Module("attendance-setup", "View", ("Shifts", "/attendance/shifts", "clock"), ("Offices", "/attendance/manage", "location"))
        ]);
        Add("Leave", "calendar",
            [..await Module("leave", "View", ("Leave types", "/leave/types", "calendar")), ..Records(("leave-records", "Leave records", "file"))]);
        Add("Payroll", "wallet",
            [..await Module("payroll", "View", ("Salary components", "/payroll", "wallet")), ..Records(("salary-records", "Salary records", "file"))]);
        Add("Performance", "chart",
            [..await Module("performance", "View", ("KPIs", "/performance", "chart")), ..Records(("performance-records", "Performance records", "file"))]);
        Add("Tasks", "briefcase", await Module("tasks", "View", ("Tasks", "/work", "briefcase")));
        Add("Recruitment", "person", await Module("recruitment", "View", ("Recruitment", "/enterprise/recruitment", "person")));
        Add("HR requests", "file", await Module("hr-requests", "View", ("HR requests", "/enterprise/hr", "file")));
        Add("Organisation lists", "building", await Module("organisation", "View", ("Organisation lists", "/organization/companies", "building")));
        Add("Company setup", "location", Records(("companies", "Companies", "building"), ("branches", "Branches", "hierarchy"), ("locations", "Locations", "location"),
            ("departments", "Departments", "team"), ("designations", "Designations", "person"), ("teams", "Teams", "team"),
            ("employment-types", "Employment types", "file"), ("grades", "Grades", "chart")));
        if (user.IsInRole("SuperAdmin")) Add("Activity log", "history", new NavigationLink("Activity log", "/dashboard/activity", ""));

        NavigationLink[] own =
        [
            new("Record attendance", "/attendance/punch", "camera"), new("Attendance history", "/attendance/history", "history"),
            new("My leave", "/leave", "calendar"), new("My shift", "/attendance/my-shift", "clock")
        ];
        if (manager) groups.Add(new("My workspace", "person", own));
        else foreach (var link in own) Add(link.Title, link.Icon, link);
        Add("My account", "settings", new NavigationLink("Profile", "/account/profile", "person"),
            new NavigationLink("Photo", "/account/photo", "camera"), new NavigationLink("Password", "/account/password", "shield"));
        return [..groups];
    }
}
