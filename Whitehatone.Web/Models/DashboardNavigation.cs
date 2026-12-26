using System.Security.Claims;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record NavigationLink(string Title, string Url, string Icon);
public sealed record NavigationGroup(string Title, string Icon, NavigationLink[] Links);

public static class DashboardNavigation
{
    private static readonly string[] GroupOrder =
    [
        "General", "Employee management", "Organisation", "Attendance management", "Leave management",
        "Payroll", "Performance", "Work management", "Recruitment", "HR operations",
        "Access management", "My workspace", "Account"
    ];

    public static string Group(string page) => page switch
    {
        "salary-records" => "Payroll", "leave-records" => "Leave management",
        "performance-records" => "Performance", "asset-records" or "employee-devices" => "Employee management",
        _ => Workforce.NavigationGroup(page)
    };

    public static string Icon(string page) => page switch
    {
        "companies" or "branches" or "Organisation" => "building",
        "locations" => "location",
        "workforce" or "employee-roles" or "teams" or "departments" or "Employee management" => "team",
        "hierarchy" => "hierarchy",
        "documents" or "responsibilities" or "role-responsibilities" or "employee-responsibilities" => "file",
        "salary-records" or "Payroll" => "wallet",
        "leave-records" or "Leave management" or "My workspace" => "calendar",
        "performance-records" or "Performance" or "grades" => "chart",
        "transfers" or "promotions" => "arrow",
        "contacts" or "Account" => "person",
        "employee-devices" or "HR operations" => "settings",
        "designations" or "employment-types" or "Recruitment" or "Work management" or "asset-records" => "briefcase",
        "General" => "dashboard", "Attendance management" => "clock",
        _ => "shield"
    };

    private static readonly string[] PageOrder =
    [
        "workforce","hierarchy","contacts","documents","transfers","promotions","employee-devices","asset-records",
        "companies","branches","locations","departments","designations","teams","employment-types","grades",
        "leave-records","salary-records","performance-records",
        "roles","permissions","role-permissions","responsibilities","role-responsibilities","employee-roles","employee-responsibilities","authorities"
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
            Add("Employee management","Employee directory","/attendance/employees","team");
            Add("Employee management","Job roles","/attendance/roles","briefcase");
            Add("Organisation","Organisation catalog","/organization/companies","building");
            Add("Organisation","Office geofences","/attendance/manage","location");
            Add("Attendance management","Daily reports","/attendance/reports","chart");
            Add("Attendance management","Employee calendar","/attendance/calendar","calendar");
            Add("Attendance management","Manual attendance","/attendance/manual","clock");
            Add("Attendance management","Requests & corrections","/attendance/admin/management","file");
            Add("Attendance management","Shifts & policies","/attendance/shifts","clock");
            Add("Leave management","Leave types","/leave/types","calendar");
            Add("Payroll","Payroll management","/payroll","wallet");
            Add("Performance","Performance management","/performance","chart");
            Add("Work management","Tasks & projects","/work","briefcase");
            Add("Recruitment","Recruitment pipeline","/enterprise/recruitment","team");
            Add("HR operations","Service requests","/enterprise/hr","file");
        }
        var permitted = visible.ToHashSet(StringComparer.Ordinal);
        foreach(var page in PageOrder.Where(permitted.Contains))
        {
            var title = page == "workforce" ? "Employee profiles" : AccessCatalog.Pages[page];
            Add(Group(page),title,"/access/"+page,Icon(page));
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
