using System.Security.Claims;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record NavigationLink(string Title, string Url, string Icon);
public sealed record NavigationGroup(string Title, string Icon, NavigationLink[] Links);

public static class DashboardNavigation
{
    private static readonly string[] GroupOrder =
    [
        "General", "People", "Organisation", "Attendance", "Leave", "Payroll", "Performance",
        "Work", "Recruitment", "Requests", "Access", "My workspace", "Account"
    ];

    public static string Group(string page) => page switch
    {
        "salary-records" => "Payroll", "leave-records" => "Leave",
        "performance-records" => "Performance", "asset-records" or "employee-devices" => "People",
        _ => Workforce.NavigationGroup(page)
    };

    public static string Icon(string page) => page switch
    {
        "companies" or "branches" or "Organisation" => "building",
        "locations" => "location",
        "workforce" or "employee-roles" or "teams" or "departments" or "People" => "team",
        "hierarchy" => "hierarchy",
        "documents" or "responsibilities" or "role-responsibilities" or "employee-responsibilities" => "file",
        "salary-records" or "Payroll" => "wallet",
        "leave-records" or "Leave management" or "My workspace" => "calendar",
        "performance-records" or "Performance" or "grades" => "chart",
        "transfers" or "promotions" => "arrow",
        "contacts" or "Account" => "person",
        "employee-devices" or "Requests" => "settings",
        "designations" or "employment-types" or "Recruitment" or "Work" or "asset-records" => "briefcase",
        "General" => "dashboard", "Attendance" => "clock",
        _ => "shield"
    };

    private static readonly string[] PageOrder =
    [
        "workforce","hierarchy","contacts","documents","transfers","promotions","employee-devices","asset-records",
        "companies","branches","locations","departments","designations","teams","employment-types","grades",
        "leave-records","salary-records","performance-records",
        // Keep authorization simple in navigation. The underlying catalog remains
        // available for existing links, while everyday administrators see only
        // the role list, permission assignment, and employee role assignment.
        "roles","role-permissions","employee-roles"
    ];

    public static NavigationGroup[] Build(ClaimsPrincipal user, IEnumerable<string> visible)
    {
        var links = GroupOrder.ToDictionary(name => name, _ => new List<NavigationLink>());
        void Add(string group, string title, string url, string icon) =>
            links[group].Add(new(title,url,icon));
        if(user.IsInRole("SuperAdmin") || user.IsInRole("HR")) Add("General","Dashboard","/dashboard","dashboard");
        if(user.IsInRole("SuperAdmin")) Add("General","Activity log","/dashboard/activity","history");
        if(user.IsInRole("SuperAdmin") || user.IsInRole("HR"))
        {
            Add("People","Employee directory","/attendance/employees","team");
            Add("Organisation","Organisation catalog","/organization/companies","building");
            Add("Attendance","Attendance center","/attendance/reports","chart");
            Add("Leave","Leave management","/leave","calendar");
            Add("Payroll","Payroll management","/payroll","wallet");
            Add("Performance","Performance management","/performance","chart");
            Add("Work","Tasks & projects","/work","briefcase");
            Add("Recruitment","Recruitment pipeline","/enterprise/recruitment","team");
            Add("Requests","HR service requests","/enterprise/hr","file");
        }
        var permitted = visible.ToHashSet(StringComparer.Ordinal);
        foreach(var page in PageOrder.Where(permitted.Contains))
        {
            var title = page == "workforce" ? "Employee profiles" : AccessCatalog.Pages[page];
            Add("Access",title,"/access/"+page,Icon(page));
        }
        Add("My workspace","Record attendance","/attendance/punch","camera");
        Add("My workspace","Attendance history","/attendance/history","history");
        Add("My workspace","My leave","/leave","calendar");
        Add("My workspace","My shift","/attendance/my-shift","clock");
        Add("Account","My profile","/account/profile","person");
        Add("Account","Profile photo","/account/photo","camera");
        Add("Account","Change password","/account/password","shield");
        return GroupOrder.Where(group=>links[group].Count>0)
            .Select(group=>new NavigationGroup(group,Icon(group),links[group].ToArray())).ToArray();
    }
}
