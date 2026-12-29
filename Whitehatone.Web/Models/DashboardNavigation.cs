using System.Security.Claims;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

/// <summary>Module is set when the page's buttons depend on the ticks of a <see cref="PermissionCatalog"/> module.</summary>
public sealed record NavigationLink(string Title, string Url, string Icon, string? Module = null, NavigationLink[]? Tabs = null)
{
    public string Label => DashboardNavigation.Short(Title);
}

/// <summary>A sidebar entry. A single page is a direct link; several pages open as a list below it.</summary>
public sealed record NavigationGroup(string Title, string Icon, NavigationLink[] Links)
{
    public bool Direct => Links.Length == 1;
    public string Label => DashboardNavigation.GroupLabel(Title);
}

public static class DashboardNavigation
{
    private static readonly object Key = new();
    // Shorter words shown in the sidebar so that a name fits on one line. The full name stays everywhere else.
    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Reimbursements & Adjustments"] = "Pay Adjustments",
        ["Attendance & Leave Reports"] = "Attendance & Leave"
    };
    // The groups are stored under these names, so only the text in the sidebar says "Management".
    public static string GroupLabel(string title) => title switch
    {
        "Employees" => "Employee Management", "Attendance" => "Attendance Management", "Payroll" => "Payroll Management", _ => Short(title)
    };
    public static string Short(string title) => ShortNames.GetValueOrDefault(title, title);

    // Opened from the page of an employee, so they are not separate sidebar entries.
    private static readonly string[] EmployeePages = [..EmployeeSection.Pages, "workforce", "employee-roles"];

    public static async Task<NavigationGroup[]> For(HttpContext context)
    {
        if (context.Items[Key] is NavigationGroup[] known) return known;
        string[] visible = [];
        PermissionModule[] modules = [];
        if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } actor)
            try
            {
                var policy = context.RequestServices.GetRequiredService<AccessPolicy>();
                visible = await policy.VisiblePages(actor);
                modules = await policy.Modules();
            }
            catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
        var groups = await Build(context, visible.ToHashSet(StringComparer.Ordinal), modules);
        context.Items[Key] = groups;
        return groups;
    }

    /// <summary>The most specific match, so a page below another one selects only itself.</summary>
    public static NavigationLink? Selected(NavigationGroup[] groups, PathString path)
    {
        var current = path.Value?.TrimEnd('/') ?? "";
        if (current.Equals("/attendance", StringComparison.OrdinalIgnoreCase)) current = "/attendance/punch";
        bool Under(string root) => current.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            current.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        return groups.SelectMany(group => group.Links).Where(link => Under(link.Url) || link.Tabs?.Any(tab => Under(tab.Url)) == true ||
            link.Url == "/attendance/manage" && Under("/attendance/offices") ||
            link.Url == "/attendance/employees" && EmployeePages.Any(page => Under("/access/" + page)) ||
            link.Url == "/attendance/calendar" && Under("/attendance/timecard")).MaxBy(link => link.Url.Length);
    }

    public static NavigationLink SelectedTab(NavigationLink link, PathString path) => link.Tabs!.FirstOrDefault(tab => path.StartsWithSegments(tab.Url)) ??
        (path.StartsWithSegments("/attendance/timecard") ? link.Tabs!.FirstOrDefault(tab => tab.Url == "/attendance/calendar") : null) ?? link.Tabs![0];

    // Modules appear in the group stored for them under Access Management > Modules.
    private static async Task<NavigationGroup[]> Build(HttpContext context, HashSet<string> visible, PermissionModule[] modules)
    {
        var user = context.User;
        var manager = user.IsInRole("SuperAdmin") || user.IsInRole("HR");
        var links = new List<(string Group, NavigationLink Link)>();
        string GroupOf(string key) => (modules.FirstOrDefault(m => m.Key == key) ?? PermissionCatalog.Modules.First(m => m.Key == key)).Group;
        async Task Module(string module, string action, params (string Title, string Url, string Icon)[] pages)
        {
            if (await context.Can(module, action)) links.AddRange(pages.Select(p => (GroupOf(module), new NavigationLink(p.Title, p.Url, p.Icon, module))));
        }
        // People who may not open the Employees list still need a way to the records they may see.
        var directory = await context.Can("employees", "View");
        bool OnEmployee(string page) => directory && EmployeePages.Contains(page) && (page == "employee-roles" || GroupOf(page) == "Employees");
        void Records(params (string Page, string Title, string Icon)[] pages)
        {
            foreach (var (page, title, icon) in pages.Where(p => visible.Contains(p.Page) && !OnEmployee(p.Page)))
            {
                var name = modules.FirstOrDefault(m => m.Key == page)?.Title;
                var renamed = name != null && name != PermissionCatalog.Modules.First(m => m.Key == page).Title;
                links.Add((GroupOf(page), new(renamed ? name! : title, "/access/" + page, icon)));
            }
        }

        // Several pages of one subject share a sidebar entry and appear as tabs on it.
        void Tabbed(string group, string title, string icon, string? module, params NavigationLink[] tabs)
        {
            if (tabs.Length > 0) links.Add((group, new(title, tabs[0].Url, icon, module, tabs)));
        }
        NavigationLink[] Pages(params (string Page, string Title)[] pages) =>
            [..pages.Where(p => visible.Contains(p.Page)).Select(p => new NavigationLink(p.Title, "/access/" + p.Page, ""))];

        if (await context.Can("attendance-setup", "View")) links.Add(("Company Management", new("Companies", "/attendance/manage", "building", "attendance-setup")));
        Tabbed("Company Management", "Departments", "hierarchy", null, Pages(("departments", "Departments")));
        Tabbed("Company Management", "Company Policies", "file", null, Pages(("company-policies", "Company Policies")));
        foreach (var (page, title, icon) in new[] { ("modules", "Modules", "columns"), ("roles", "Roles", "team"), ("role-permissions", "Permissions", "key") })
            if (visible.Contains(page)) links.Add(("Access Management", new(title, "/access/" + page, icon)));
        await Module("employees", "View", ("Employee Directory", "/attendance/employees", "team"), ("Job Responsibilities", "/attendance/roles", "briefcase"));
        Records(("workforce", "Profiles", "person"), ("hierarchy", "Hierarchy", "hierarchy"), ("documents", "Documents", "file"), ("contacts", "Contacts", "question"),
            ("transfers", "Transfers", "arrow"), ("promotions", "Promotions", "chart"), ("employee-devices", "Devices", "shield"));
        if (visible.Contains("employee-roles") && !OnEmployee("employee-roles")) links.Add(("Employees", new("Employee roles", "/access/employee-roles", "shield")));
        if (await context.Can("asset-inventory", "View")) Tabbed(GroupOf("asset-inventory"), "Asset Inventory", "briefcase", "asset-inventory",
            new("Assets", "/assets/inventory", ""), new("Allocation & Return", "/assets/allocations", ""));
        var attendance = await context.Can("attendance", "View");
        NavigationLink[] records = attendance ? [new("Daily attendance", "/attendance/reports", ""), new("Calendar", "/attendance/calendar", "")] : [];
        if (await context.Can("attendance", "Create")) records = [..records, new("Manual entry", "/attendance/manual", "")];
        Tabbed(GroupOf("attendance"), "Attendance Records", "file", "attendance", records);
        await Module("attendance-setup", "View", ("Shifts & Rosters", "/attendance/shifts", "clock"));
        await Module("attendance", "View", ("Attendance Requests", "/attendance/admin/management", "question"));
        if (await context.Can("leave-management", "View")) Tabbed(GroupOf("leave-management"), "Leave Management", "calendar", "leave-management",
            new("Requests", "/leave/requests", ""), new("Balances", "/leave/balances", ""));
        await Module("leave-policies", "View", ("Leave Policies", "/leave/policies", "file"));
        await Module("holiday-calendar", "View", ("Holiday Calendar", "/leave/holidays", "calendar"));
        if (await context.Can("salary-structures", "View")) Tabbed(GroupOf("salary-structures"), "Salary Structures", "wallet", "salary-structures",
            new("Employee salaries", "/salary/employees", ""), new("Salary rules", "/salary/rules", ""));
        await Module("payroll-processing", "View", ("Payroll Processing", "/salary/runs", "calendar"));
        await Module("reimbursements-adjustments", "View", ("Salary Advances", "/salary/advances", "history"), ("Reimbursements & Adjustments", "/salary/adjustments", "file"));
        var own = new List<NavigationLink>();
        foreach (var (page, link) in new (string, NavigationLink)[]
        {
            ("own-attendance", new("Record attendance", "/attendance/punch", "camera")), ("own-history", new("Attendance history", "/attendance/history", "history")),
            ("own-shift", new("My shift", "/attendance/my-shift", "clock")), ("own-leave", new("My leave", "/leave/my", "calendar")), ("own-payslips", new("My payslips", "/salary/my", "wallet"))
        })
            if (await context.Owns(page)) own.Add(link);
        if (manager) Tabbed("My account", "My attendance", "camera", null, [..own]);
        if (await context.Owns("own-profile")) links.AddRange([("My account", new("Profile", "/account/profile", "person")), ("My account", new("Photo", "/account/photo", "camera"))]);
        links.Add(("My account", new("Password", "/account/password", "shield")));
        foreach (var module in modules.Where(m => m.Added)) await Module(module.Key, "View", (module.Title, "/modules/" + module.Key, "file"));

        var groups = new List<NavigationGroup>();
        if ((await context.Dashboard()).Any) groups.Add(new("Dashboard", "dashboard", [new("Dashboard", "/dashboard", "")]));
        void Add(string title, string icon)
        {
            NavigationLink[] items = [..links.Where(item => item.Group.Equals(title, StringComparison.OrdinalIgnoreCase)).Select(item => item.Link)];
            // A single page is a direct link, so an added module shows its own name there instead of the group's.
            if (items is [{ Url: var url } only] && url.StartsWith("/modules/")) groups.Add(new(only.Title, icon, items));
            else if (items.Length > 0) groups.Add(new(title, icon, items));
        }
        Add("Company Management", "building");
        Add("Access Management", "shield");
        Add("Employees", "team");
        Add("Attendance", "clock");
        Add("Leave & Holidays", "calendar");
        Add("Payroll", "wallet");
        Add("Performance Management", "chart");
        Add("Reports", "print");
        foreach (var group in links.Select(item => item.Group).Except(PermissionCatalog.Groups).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            Add(group, "columns");
        if (!manager) groups.AddRange(own.Select(link => new NavigationGroup(link.Title, link.Icon, [link])));
        Add("My account", "settings");
        return [..groups];
    }
}
