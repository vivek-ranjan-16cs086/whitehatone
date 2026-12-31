using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public static class AccessCatalog
{
    public static readonly Dictionary<string, string> Pages = new()
    {
        ["modules"] = "Modules", ["roles"] = "Roles", ["permissions"] = "Permission Management",
        ["role-permissions"] = "Permissions", ["responsibilities"] = "Responsibility Management",
        ["role-responsibilities"] = "Role Responsibility Mapping", ["employee-roles"] = "Employee Roles",
        ["employee-responsibilities"] = "Employee Responsibility Assignment", ["hierarchy"] = "Reporting Hierarchy",
        ["authorities"] = "Approval Authority Management",
        ["workforce"] = "Employee Management",
        ["documents"] = "Employee Documents",
        ["contacts"] = "Emergency Contacts",
        ["transfers"] = "Employee Transfers",
        ["promotions"] = "Employee Promotions",
        ["employee-devices"] = "Authorised Devices",
        ["departments"] = "Departments", ["company-policies"] = "Company Policies",
    };
    public static readonly string[] Actions = ["View","Create","Edit","Delete","Restore","Approve","Reject","Assign","Import","Export","Print","Manage"];
    public static readonly string[] Scopes = ["Own Records","Assigned Team","Department","Branch","Company","All Companies"];
    public static readonly string[] Frequencies = ["Daily","Weekly","Monthly","Quarterly","Custom"];
    public static bool Assignment(string page) => page is "role-permissions" or "role-responsibilities" or "employee-roles" or "employee-responsibilities" or "hierarchy" or "authorities";
}

public sealed class AccessRecord
{
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public string? Email { get; set; }
    public int? OfficeId { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public int? ShiftId { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public string? FileContent { get; set; }
    public int Id { get; set; }
    [MaxLength(32)] public string Page { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(64)] public string? Code { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    public int Priority { get; set; }
    public bool IsSystem { get; set; }
    public bool Active { get; set; } = true;
    public bool Archived { get; set; }
    public int? RoleId { get; set; }
    public int? PermissionId { get; set; }
    public int? ResponsibilityId { get; set; }
    public int? EmployeeId { get; set; }
    public int? ManagerId { get; set; }
    [MaxLength(32)] public string? Module { get; set; }
    [MaxLength(16)] public string? Action { get; set; }
    [MaxLength(24)] public string? Scope { get; set; }
    [MaxLength(100)] public string? Department { get; set; }
    [MaxLength(100)] public string? Designation { get; set; }
    [MaxLength(100)] public string? Category { get; set; }
    [MaxLength(16)] public string? Frequency { get; set; }
    [MaxLength(500)] public string? Outcome { get; set; }
    [MaxLength(200)] public string? Kpi { get; set; }
    public DateTime? EffectiveDate { get; set; }
    [ConcurrencyCheck] public int Revision { get; set; }
    [MaxLength(255)] public string CreatedBy { get; set; } = "";
    [MaxLength(255)] public string UpdatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class AccessAudit
{
    public long Id { get; set; }
    public int RecordId { get; set; }
    public required string Actor { get; set; }
    public required string Operation { get; set; }
    public DateTime At { get; set; }
    public string? BeforeJson { get; set; }
    public required string AfterJson { get; set; }
}

// Company attribution is independent of employee profile editing.
public sealed class EmployeeCompany
{
    [Key] public int EmployeeId { get; set; }
    [MaxLength(100)] public required string Company { get; set; }
}

public sealed partial class AccessPolicy(Accounts db)
{
    public IQueryable<AccessRecord> Live => db.Set<AccessRecord>().Where(r => r.Active && !r.Archived);
    public Task<bool> Administrator(string actor) =>
        (from member in db.UserRoles join role in db.Roles on member.RoleId equals role.Id
         where member.UserId == actor && role.NormalizedName == "SUPERADMIN" select member).AnyAsync();

    private sealed class Entitlement
    {
        public required string Module { get; init; }
        public required string Action { get; init; }
        public required string Scope { get; init; }
    }
    private IQueryable<Entitlement> RoleGrants(string actor) =>
                     from employee in db.Set<Employee>()
                     join member in Live on employee.Id equals member.EmployeeId
                     join role in Live on member.RoleId equals (int?)role.Id
                     join grant in Live on role.Id equals grant.RoleId
                     join permission in Live on grant.PermissionId equals (int?)permission.Id
                     let company = db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==employee.Id).Select(c=>c.Company).FirstOrDefault() ?? "WhitehatOne"
                     where employee.UserId == actor && !db.UserClaims.Any(c=>c.UserId==actor && c.ClaimType=="whitehatone:removed-employee") &&
                         member.Page == "employee-roles" &&
                         member.Company == company && role.Company == company && role.Page == "roles" &&
                         grant.Company == company && permission.Company == company &&
                         grant.Page == "role-permissions" && permission.Page == "permissions"
                     select new Entitlement { Module=permission.Module!, Action=permission.Action!, Scope=grant.Scope! };

    private IQueryable<Entitlement> Grants(string actor)
    {
        var approvals = from employee in db.Set<Employee>()
                        join authority in Live on employee.Id equals authority.EmployeeId
                        where employee.UserId == actor && authority.Page == "authorities" &&
                            (authority.Action == "Approve" || authority.Action == "Reject") &&
                            !db.UserClaims.Any(c=>c.UserId==actor && c.ClaimType=="whitehatone:removed-employee") &&
                            authority.Company == (db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==employee.Id)
                                .Select(c=>c.Company).FirstOrDefault() ?? "WhitehatOne")
                        select new Entitlement { Module=authority.Module!, Action=authority.Action!, Scope=authority.Scope! };
        // A module that is switched off or deleted in the module list grants nothing until it is back.
        return RoleGrants(actor).Concat(approvals).Where(g=>!db.Set<AccessRecord>().Any(m=>
            m.Page=="modules" && m.Code==g.Module && (m.Archived || !m.Active)));
    }

    public Task<bool> HasGrant(string actor,string module,string action) =>
        Grants(actor).AnyAsync(g=>g.Module==module && (g.Action==action || g.Action=="Manage"));

    public async Task<bool> MayAdminister(string actor,string page) =>
        Workforce.Modules.Contains(page) || CompanySetup.Pages.Contains(page) || page is "responsibilities" or "role-responsibilities" or "employee-responsibilities" ||
        await Administrator(actor) ||
        await Grants(actor).AnyAsync(g=>g.Module==page && g.Action=="Manage" && g.Scope=="All Companies");

    public async Task<IQueryable<AccessRecord>> Allowed(string actor, string module, string action,IQueryable<AccessRecord>? subjects=null)
    {
        var records = subjects ?? (module == "workforce" ? Workforce.Directory(db) : db.Set<AccessRecord>().Where(r => r.Page == module));
        // Rows saved for modules that no longer exist stay in the database but are not offered anywhere.
        if (module == "modules") records = records.Where(r => r.Code == null || !PermissionCatalog.Retired.Contains(r.Code));
        else if (module is "permissions" or "authorities") records = records.Where(r => r.Module == null || !PermissionCatalog.Retired.Contains(r.Module));
        if (await Administrator(actor)) return records;
        var scopes = await Grants(actor).Where(g=>g.Module==module && (g.Action==action || g.Action=="Manage")).Select(g=>g.Scope).Distinct().ToListAsync();
        if (scopes.Count == 0) return records.Where(r=>false);
        if (scopes.Contains("All Companies")) return records;
        var employee = await db.Set<Employee>().SingleAsync(e=>e.UserId==actor);
        var company = await db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==employee.Id).Select(c=>c.Company).SingleOrDefaultAsync() ?? "WhitehatOne";
        // Departments and policies belong to the company the employee works at.
        var site = CompanySetup.Pages.Contains(module) ? await db.Set<Office>().Where(o => o.Id == employee.OfficeId).Select(o => o.Name).SingleOrDefaultAsync() : null;
        records = records.Where(r => r.Company == company || site != null && r.Company == site);
        if (scopes.Contains("Company")) return records;
        var team = Live.Where(h => h.Page == "hierarchy" && h.Company == company && h.ManagerId == employee.Id).Select(h => h.EmployeeId);
        var peers = db.Set<Employee>().Where(e =>
            (scopes.Contains("Department") && employee.Department != "" && e.Department == employee.Department) ||
            (scopes.Contains("Branch") && e.OfficeId == employee.OfficeId)).Select(e => (int?)e.Id);
        return records.Where(r => (!r.EmployeeId.HasValue && scopes.Contains("Own Records") && r.CreatedBy == actor) ||
            (!r.EmployeeId.HasValue && scopes.Contains("Branch") && r.OfficeId==employee.OfficeId) ||
            (!r.EmployeeId.HasValue && scopes.Contains("Department") && employee.Department != "" && r.Department == employee.Department) ||
            r.EmployeeId.HasValue && ((scopes.Contains("Own Records") && r.EmployeeId == employee.Id) ||
            (scopes.Contains("Assigned Team") && team.Contains(r.EmployeeId)) || peers.Contains(r.EmployeeId)));
    }

    public async Task<string[]> VisiblePages(string actor)
    {
        if (await Administrator(actor)) return AccessCatalog.Pages.Keys.ToArray();
        var modules = await Grants(actor).Where(g=>g.Action=="View" || g.Action=="Manage").Select(g=>g.Module).Distinct().ToArrayAsync();
        return modules.Where(AccessCatalog.Pages.ContainsKey).ToArray();
    }

    /// <summary>The active companies, for departments and policies.</summary>
    public Task<string[]> CompanyNames() => db.Set<Office>().Where(o => o.Active).Select(o => o.Name).Distinct().OrderBy(n => n).ToArrayAsync();

    /// <summary>The types already used on a page, including those an administrator typed.</summary>
    public async Task<string[]> Used(string page) => await Live.Where(r => r.Page == page && r.Category != null).Select(r => r.Category!).Distinct().OrderBy(c => c).ToArrayAsync();

    /// <summary>"module/action" entries for the modules that show every company's records, so only that scope counts.</summary>
    public async Task<HashSet<string>> ModuleGrants(string actor)
    {
        var grants = await Grants(actor).Where(g=>g.Scope=="All Companies")
            .Select(g=>new {g.Module,g.Action}).Distinct().ToListAsync();
        var result = grants.Where(g=>!AccessCatalog.Pages.ContainsKey(g.Module)).SelectMany(g=>g.Action=="Manage" ? AccessCatalog.Actions.Select(a=>g.Module+"/"+a) : [g.Module+"/"+g.Action]).ToHashSet();
        // Attendance has no Approve tick box, so its Edit tick covers approving, as it does for leave.
        if (result.Contains("attendance/Edit")) result.Add("attendance/Approve");
        return result;
    }
}
