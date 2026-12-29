using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

// Modules are stored as "modules" access records: Code is the fixed key used by permission checks, Category the group.
public sealed partial class AccessPolicy
{
    /// <summary>The modules offered on the permission screen: the built-in ones as renamed by the administrator, then the added ones. The default modules have a fixed order.</summary>
    public async Task<PermissionModule[]> Modules()
    {
        var rows = await db.Set<AccessRecord>().AsNoTracking().Where(r => r.Page == "modules")
            .OrderBy(r => r.Priority == 0).ThenBy(r => r.Priority).ThenBy(r => r.Name).ThenBy(r => r.Id).ToListAsync();
        var saved = rows.ToDictionary(r => r.Code!, StringComparer.OrdinalIgnoreCase);
        static bool On(AccessRecord r) => r.Active && !r.Archived;
        var builtIn = PermissionCatalog.Modules.Where(m => !saved.TryGetValue(m.Key, out var r) || On(r))
            .Select(m => saved.TryGetValue(m.Key, out var r) ? m with { Title = r.Name, Group = PermissionCatalog.Group(r.Category ?? m.Group) } : m);
        var added = rows.Where(r => On(r) && !PermissionCatalog.BuiltIn(r.Code!) && !PermissionCatalog.Retired.Contains(r.Code!))
            .Select(r => new PermissionModule(r.Code!, r.Name, PermissionCatalog.Group(r.Category), PermissionCatalog.Lists, true, true));
        return [..PermissionCatalog.OwnPages, ..builtIn, ..added];
    }

    /// <summary>The own pages that are switched off for this employee. A page is off only when every role of the employee has it off.</summary>
    public async Task<HashSet<string>> HiddenOwnPages(string actor)
    {
        try
        {
            if (await Administrator(actor)) return [];
            var roles = await (from employee in db.Set<Employee>()
                               join member in Live on employee.Id equals member.EmployeeId
                               join role in Live on member.RoleId equals (int?)role.Id
                               where employee.UserId == actor && member.Page == "employee-roles" && role.Page == "roles"
                               select role.Id).Distinct().ToListAsync();
            if (roles.Count == 0) return [];
            var off = await (from grant in Live
                             join permission in Live on grant.PermissionId equals (int?)permission.Id
                             where grant.Page == "role-permissions" && permission.Page == "permissions" && permission.Action == PermissionCatalog.Off
                             select new { grant.RoleId, permission.Module }).ToListAsync();
            return PermissionCatalog.OwnPages.Select(p => p.Key).Where(key => roles.All(role => off.Any(o => o.RoleId == role && o.Module == key))).ToHashSet();
        }
        catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { return []; }
    }

    /// <summary>Every name a permission record may refer to, including pages without a row on the permission screen.</summary>
    public async Task<Dictionary<string, string>> ModuleTitles()
    {
        var titles = new Dictionary<string, string>(PermissionCatalog.Titles);
        foreach (var module in (await Modules()).Where(m => !m.Own)) titles[module.Key] = module.Title;
        return titles;
    }
}

public sealed partial class AccessChanges
{
    /// <summary>Only Super Admin is a system role. Roles that were marked as protected on the former role form become ordinary roles.</summary>
    public async Task ReleaseRoles(string actor)
    {
        if (!await policy.Administrator(actor)) return;
        var roles = await db.Set<AccessRecord>().Where(r => r.Page == "roles" && r.IsSystem && r.Code != "SUPERADMIN").ToListAsync();
        foreach (var role in roles) await Write(actor, role, "save", r => r.IsSystem = false);
    }

    /// <summary>Adds list rows for built-in modules that have none yet, so they can be renamed, switched off or deleted.</summary>
    public async Task RegisterModules(string actor)
    {
        if (!await policy.MayAdminister(actor, "modules")) return;
        foreach (var row in await db.Set<AccessRecord>().Where(r => r.Page == "modules" && (r.Category == "People" || r.Category == "Asset Management")).ToListAsync()) row.Category = "Employees";
        // Departments return under their new group, also where an earlier cleanup had put them away.
        foreach (var row in await db.Set<AccessRecord>().Where(r => r.Page == "modules" && r.Category == "Organisation" && r.Code == "departments").ToListAsync())
            (row.Category, row.Archived, row.Active) = ("Company Management", false, true);
        await db.SaveChangesAsync();
        var known = await db.Set<AccessRecord>().Where(r => r.Page == "modules").Select(r => r.Code).ToListAsync();
        var missing = PermissionCatalog.Modules.Where(m => !known.Contains(m.Key)).Select(m => new AccessRecord
        {
            Page = "modules", Code = m.Key, Name = m.Title, Category = m.Group
        }).ToArray();
        await Register(actor, missing);
    }

    private async Task Register(string actor, AccessRecord[] missing)
    {
        var now = DateTime.UtcNow;
        foreach (var row in missing) (row.Revision, row.CreatedBy, row.UpdatedBy, row.CreatedAt, row.UpdatedAt) = (1, actor, actor, now, now);
        if (missing.Length == 0) return;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        db.AddRange(missing);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException e) when (e.InnerException is MySql.Data.MySqlClient.MySqlException { Number: 1062 or 1213 or 1205 })
        {
            // Another administrator opened the list at the same moment and registered them.
            db.ChangeTracker.Clear();
            return;
        }
        db.AddRange(missing.Select(r => new AccessAudit { RecordId = r.Id, Actor = actor, Operation = "save", At = now, AfterJson = JsonSerializer.Serialize(r) }));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private static string Slug(string name, int length = 64)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length > length ? slug[..length].TrimEnd('-') : slug;
    }

    private async Task PrepareModule(AccessRecord module)
    {
        module.Category = PermissionCatalog.Group(module.Category);
        if (module.Category.Equals("Dashboard", StringComparison.OrdinalIgnoreCase)) throw new ValidationException("Dashboard is a single page. Choose another group.");
        if (string.IsNullOrWhiteSpace(module.Name)) throw new ValidationException("Enter a module name.");
        // The key never changes afterwards: saved permissions refer to it.
        if (module.Id == 0)
        {
            var key = Slug(module.Name, 32);
            if (key.Length == 0) throw new ValidationException("Use English letters or numbers in the module name.");
            // Adding a deleted module again restores it under its own key, together with the ticks saved for it.
            var deleted = await db.Set<AccessRecord>().AsNoTracking().Where(r => r.Page == "modules" && r.Archived && !PermissionCatalog.Retired.Contains(r.Code!) &&
                (r.Name == module.Name || r.Code == key)).OrderBy(r => r.Name == module.Name ? 0 : 1).FirstOrDefaultAsync();
            if (deleted != null) key = deleted.Code!;
            // "roles", "permissions" and similar pages protect access itself and must never become a tickable module.
            else if (AccessCatalog.Pages.ContainsKey(key) || PermissionCatalog.BuiltIn(key) || PermissionCatalog.Retired.Contains(key)) throw new ValidationException("This name is reserved. Choose another module name.");
            module.Code = key;
        }
        var twin = await db.Set<AccessRecord>().AsNoTracking().FirstOrDefaultAsync(r => r.Page == "modules" && r.Id != module.Id &&
            !PermissionCatalog.Retired.Contains(r.Code!) &&
            (r.Name == module.Name || r.Code == module.Code) && !(module.Id == 0 && r.Archived && r.Code == module.Code));
        if (twin != null) throw new ValidationException(twin.Archived
            ? $"\"{twin.Name}\" was deleted earlier. Choose another name." : "A module with this name already exists.");
    }
}
