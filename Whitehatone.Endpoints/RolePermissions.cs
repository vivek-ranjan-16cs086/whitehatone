using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>One row of the role permission screen. Standalone modules are not limited by company or team.</summary>
public sealed record PermissionModule(string Key, string Title, string Group, string[] Columns, bool Standalone = false, bool Added = false, bool Own = false);

public static class PermissionCatalog
{
    /// <summary>The sidebar groups a module can be placed in. Groups typed by an administrator are added to the sidebar as well.</summary>
    public static readonly string[] Groups = ["Company Management", "Access Management", "Employees", "Attendance",
        "Leave & Holidays", "Payroll", "Performance Management", "Reports", "My account"];

    /// <summary>The group as the sidebar spells it. "People", "Asset Management" and "Organisation" are former names.</summary>
    public static string Group(string? name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Other" : name.Trim();
        if (name.Equals("People", StringComparison.OrdinalIgnoreCase) || name.Equals("Asset Management", StringComparison.OrdinalIgnoreCase)) return "Employees";
        if (name.Equals("Organisation", StringComparison.OrdinalIgnoreCase)) return "Company Management";
        return Groups.FirstOrDefault(g => g.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
    }

    public static readonly string[] Columns = ["View", "Create", "Edit", "Delete"];
    public static readonly string[] Lists = ["View", "Create", "Edit", "Delete"];
    private static readonly string[] History = ["View", "Create"];
    /// <summary>Rights without a tick box. A role that has them keeps them for as long as it may view the module.</summary>
    public static string[] Unlisted(PermissionModule module) => module.Key == "attendance" ? ["Approve"] : module.Standalone ? [] : ["Export", "Print"];

    // Roles, permissions and approval authority are deliberately absent: they stay with Super Admin.
    public static readonly PermissionModule[] Modules =
    [
        new("departments", "Departments", "Company Management", Lists),
        new("company-policies", "Company policies", "Company Management", Lists),
        new("employees", "Employees & job responsibilities", "Employees", Lists, true),
        new("workforce", "Employee profiles", "Employees", Lists),
        new("hierarchy", "Reporting hierarchy", "Employees", Lists),
        new("documents", "Documents", "Employees", Lists),
        new("contacts", "Emergency contacts", "Employees", Lists),
        new("transfers", "Transfers", "Employees", History),
        new("promotions", "Promotions", "Employees", History),
        new("employee-devices", "Devices", "Employees", Lists),
        new("asset-inventory", "Asset Inventory", "Employees", Lists, true),
        new("attendance", "Attendance", "Attendance", Lists, true),
        new("attendance-setup", "Shifts & companies", "Attendance", Lists, true),
        new("leave-management", "Leave Management", "Leave & Holidays", Lists, true),
        new("leave-policies", "Leave Policies", "Leave & Holidays", Lists, true),
        new("holiday-calendar", "Holiday Calendar", "Leave & Holidays", Lists, true),
        new("salary-structures", "Salary Structures", "Payroll", Lists, true),
        new("payroll-processing", "Payroll Processing", "Payroll", Lists, true),
        new("reimbursements-adjustments", "Reimbursements & Adjustments", "Payroll", Lists, true),
    ];

    /// <summary>The pages where employees see only their own records. Every role has them until one is switched off,
    /// so only the switched-off ones are stored, as a permission with the action "Off". Changing the password is always possible.</summary>
    public static readonly PermissionModule[] OwnPages =
    [
        OwnPage("own-attendance", "Record attendance"), OwnPage("own-history", "Attendance history"), OwnPage("own-shift", "My shift"),
        OwnPage("own-leave", "My leave"), OwnPage("own-payslips", "My payslips"), OwnPage("own-profile", "Profile & photo")
    ];
    public const string Off = "Off";
    private static PermissionModule OwnPage(string key, string title) => new(key, title, "Employee's own pages", ["View"], true, Own: true);

    /// <summary>Keys of modules that were removed. Databases may still hold their list rows and permissions.</summary>
    public static readonly string[] Retired =
    [
        "leave", "leave-records", "payroll", "salary-records", "performance", "performance-records", "tasks", "recruitment", "hr-requests",
        "organisation", "companies", "branches", "locations", "designations", "teams", "employment-types", "grades",
        "asset-records", "asset-allocation-return"
    ];

    public static bool BuiltIn(string key) => Modules.Concat(OwnPages).Any(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Module names for the individual permission editor, including modules without an /access page.</summary>
    public static readonly Dictionary<string, string> Titles = AccessCatalog.Pages
        .Concat(Modules.Where(m => m.Standalone).Select(m => new KeyValuePair<string, string>(m.Key, m.Title)))
        .ToDictionary(p => p.Key, p => p.Value);

    /// <summary>The stored actions behind one tick; the first decides whether the box is ticked.</summary>
    public static string[] Actions(PermissionModule module, string column) => column switch
    {
        "Create" when AccessCatalog.Assignment(module.Key) => ["Assign"],
        "Delete" when !module.Standalone => ["Delete", "Restore"],
        _ => [column]
    };
}

public sealed record RoleAccess(string Version, bool Locked, string[] Cells);
public sealed record RoleAccessInput([Required] string Version, [Required] string[] Cells);
public sealed record EmployeeRoleInput(int? RoleId, int[]? Current);

public sealed partial class AccessChanges
{
    private sealed record Grant(AccessRecord Row, string Module, string Action, int PermissionRevision);

    private Task<List<Grant>> RoleGrants(int roleId) =>
        (from grant in policy.Live
         join permission in policy.Live on grant.PermissionId equals (int?)permission.Id
         where grant.Page == "role-permissions" && grant.RoleId == roleId && permission.Page == "permissions"
         orderby grant.Id
         select new Grant(grant, permission.Module!, permission.Action!, permission.Revision)).ToListAsync();

    private static bool SwitchedOff(IEnumerable<Grant> grants, PermissionModule module) => grants.Any(g => g.Module == module.Key && g.Action == PermissionCatalog.Off);

    private static bool Ticked(IEnumerable<Grant> grants, PermissionModule module, string column) => module.Own ? !SwitchedOff(grants, module) :
        grants.Any(g => g.Module == module.Key && (!module.Standalone || g.Row.Scope == "All Companies") &&
            (g.Action == "Manage" || g.Action == PermissionCatalog.Actions(module, column)[0]));

    private static RoleAccess Describe(AccessRecord role, List<Grant> grants, PermissionModule[] modules)
    {
        var locked = role.IsSystem;
        var all = locked && role.Code == "SUPERADMIN";
        // The prefix makes a page opened before the own pages were listed reload, instead of switching them all off.
        var state = "own;" + string.Join(",", grants.Select(g => $"{g.Row.Id}:{g.Row.Revision}:{g.PermissionRevision}"));
        return new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)))[..16], locked,
            (from module in modules
             from column in module.Columns
             where all || Ticked(grants, module, column)
             select module.Key + "/" + column).ToArray());
    }

    public async Task<RoleAccess?> RoleAccess(string actor, int roleId)
    {
        if (!await policy.Administrator(actor) && !await policy.MayAdminister(actor, "role-permissions")) throw new AccessDenied();
        var role = await policy.Live.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roleId && r.Page == "roles");
        return role == null ? null : Describe(role, await RoleGrants(roleId), await policy.Modules());
    }

    /// <summary>Replaces every tick of one role in a single transaction. Ticks that did not change keep their stored scope.</summary>
    public async Task<RoleAccess> SaveRoleAccess(string actor, int roleId, RoleAccessInput input)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (!await policy.MayAdminister(actor, "role-permissions")) throw new AccessDenied();
        var role = await policy.Live.SingleOrDefaultAsync(r => r.Id == roleId && r.Page == "roles")
            ?? throw new ValidationException("Choose an active role.");
        if (role.IsSystem) throw new ValidationException("This system role is protected.");
        var grants = await RoleGrants(roleId);
        var modules = await policy.Modules();
        if (Describe(role, grants, modules).Version != input.Version)
            throw new AccessConflict("These permissions changed. Select the role again.");
        var wanted = input.Cells.ToHashSet(StringComparer.Ordinal);
        var known = modules.SelectMany(m => m.Columns.Select(c => m.Key + "/" + c)).ToHashSet(StringComparer.Ordinal);
        if (!wanted.IsSubsetOf(known)) throw new ValidationException("Unknown module or permission.");

        foreach (var module in modules)
        {
            var columns = module.Columns.Where(c => wanted.Contains(module.Key + "/" + c)).ToHashSet();
            // Every other action starts from the list, so it needs View.
            if (columns.Count > 0) columns.Add("View");
            var held = grants.Where(g => g.Module == module.Key).ToList();
            if (module.Own)
            {
                if (columns.Count == 0 && !SwitchedOff(held, module)) await AddGrant(actor, role, module, PermissionCatalog.Off, "All Companies");
                else if (columns.Count > 0) foreach (var off in held) await Revoke(actor, off.Row);
                continue;
            }
            if (columns.Count == 0)
            {
                foreach (var grant in held) await Revoke(actor, grant.Row);
                continue;
            }
            var scope = module.Standalone ? "All Companies" : held.FirstOrDefault()?.Row.Scope ?? "Company";
            // "Manage" covers every action, so it has to become individual ticks once one of them is removed.
            if (columns.Count < module.Columns.Length)
                foreach (var manage in held.Where(g => g.Action == "Manage").ToArray())
                {
                    await Revoke(actor, manage.Row);
                    held.Remove(manage);
                    foreach (var action in PermissionCatalog.Unlisted(module)) await AddGrant(actor, role, module, action, scope);
                }
            foreach (var column in module.Columns)
            {
                var ticked = Ticked(held, module, column);
                if (ticked == columns.Contains(column)) continue;
                foreach (var action in PermissionCatalog.Actions(module, column))
                    if (ticked)
                        foreach (var grant in held.Where(g => g.Action == action)) await Revoke(actor, grant.Row);
                    else await AddGrant(actor, role, module, action, scope);
            }
        }
        var result = Describe(role, await RoleGrants(roleId), modules);
        await transaction.CommitAsync();
        return result;
    }

    private async Task AddGrant(string actor, AccessRecord role, PermissionModule module, string action, string scope)
    {
        var permission = await db.Set<AccessRecord>().Where(r => r.Page == "permissions" && r.Company == role.Company &&
            r.Module == module.Key && r.Action == action).OrderBy(r => r.Archived).FirstOrDefaultAsync();
        // A deactivated permission may still be assigned to other roles, so it is never switched on from here.
        if (permission is { Archived: false, Active: false })
            throw new AccessConflict($"{module.Title}: {action} is deactivated. Activate it under Permission Management first.");
        if (permission is not { Archived: false })
            permission = await Store(actor, permission ?? new AccessRecord { Page = "permissions" }, r =>
                { r.Company = role.Company; r.Module = module.Key; r.Action = action; });
        var grant = await db.Set<AccessRecord>().Where(r => r.Page == "role-permissions" && r.RoleId == role.Id &&
            r.PermissionId == permission.Id).OrderBy(r => r.Archived).FirstOrDefaultAsync();
        await Store(actor, grant ?? new AccessRecord { Page = "role-permissions" }, r =>
            { r.RoleId = role.Id; r.PermissionId = permission.Id; r.Scope = scope; });
    }

    /// <summary>Gives one employee exactly one access role, or none.</summary>
    public async Task SaveEmployeeRole(string actor, int employeeId, EmployeeRoleInput input)
    {
        // The employee form saves the person and the role together, in its own transaction.
        await using var transaction = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
        if (!await policy.MayAdminister(actor, "employee-roles")) throw new AccessDenied();
        var held = await policy.Live.Where(r => r.Page == "employee-roles" && r.EmployeeId == employeeId).ToListAsync();
        if (!held.Select(r => r.RoleId ?? 0).Order().SequenceEqual((input.Current ?? []).Order()))
            throw new AccessConflict("This employee's role changed. Reload the page.");
        foreach (var row in held.Where(r => r.RoleId != input.RoleId)) await Revoke(actor, row);
        if (input.RoleId is { } roleId && held.All(r => r.RoleId != roleId))
        {
            var previous = await db.Set<AccessRecord>().Where(r => r.Page == "employee-roles" && r.EmployeeId == employeeId &&
                r.RoleId == roleId).OrderBy(r => r.Archived).FirstOrDefaultAsync();
            await Store(actor, previous ?? new AccessRecord { Page = "employee-roles" }, r =>
                { r.EmployeeId = employeeId; r.RoleId = roleId; });
        }
        if (transaction != null) await transaction.CommitAsync();
    }

    private Task Revoke(string actor, AccessRecord row) => Write(actor, row, "archive", r => r.Archived = true);

    private async Task<AccessRecord> Store(string actor, AccessRecord row, Action<AccessRecord> change)
    {
        await Write(actor, row, row.Id == 0 ? "save" : "restore", r => { change(r); r.Active = true; r.Archived = false; }, true);
        return row;
    }

    private async Task Write(string actor, AccessRecord row, string operation, Action<AccessRecord> change, bool validate = false)
    {
        var before = row.Id == 0 ? null : JsonSerializer.Serialize(row);
        change(row);
        if (validate) await Validate(row);
        row.UpdatedBy = actor;
        row.UpdatedAt = DateTime.UtcNow;
        row.Revision++;
        if (row.Id == 0) { row.CreatedBy = actor; row.CreatedAt = row.UpdatedAt; db.Add(row); }
        await db.SaveChangesAsync();
        db.Add(new AccessAudit { RecordId = row.Id, Actor = actor, Operation = operation, At = row.UpdatedAt,
            BeforeJson = before, AfterJson = JsonSerializer.Serialize(row) });
        await db.SaveChangesAsync();
    }
}
