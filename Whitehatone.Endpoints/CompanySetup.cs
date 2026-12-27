using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>Departments and policies of a company. The companies are the <see cref="Office"/> records, each with its address and attendance location; departments and policies refer to them by name.</summary>
public static class CompanySetup
{
    public static readonly HashSet<string> Pages = ["departments", "company-policies"];
    public static readonly string[] PolicyTypes = ["General", "Attendance", "Leave", "Code of conduct", "IT and security"];
}

public sealed partial class AccessChanges
{
    private static void Demand(bool valid, string message) { if (!valid) throw new ValidationException(message); }

    private async Task PrepareCompanySetup(AccessRecord r)
    {
        Demand(!string.IsNullOrWhiteSpace(r.Name), "Enter a name.");
        var previous = r.Id == 0 ? null : db.Entry(r).OriginalValues.GetValue<string>("Name");
        var company = r.Id == 0 ? null : db.Entry(r).OriginalValues.GetValue<string>("Company");
        Demand(company == r.Company || await db.Set<Office>().AnyAsync(o => o.Active && o.Name == r.Company), "Choose an active company.");
        if (r.Page == "departments")
        {
            Demand(r.Name.Length <= 100, "Use at most 100 characters for the department name.");
            if (previous != null && previous != r.Name) await RequireUnused(r, previous);
        }
        else
        {
            Demand(!string.IsNullOrWhiteSpace(r.Category), "Choose the type of policy.");
            Demand(!string.IsNullOrWhiteSpace(r.Description), "Enter the policy text.");
        }
        if (previous != r.Name) r.Code = Slug(r.Name) is { Length: > 0 } slug ? slug : Guid.NewGuid().ToString("N");
        Demand(!await db.Set<AccessRecord>().AnyAsync(c => c.Page == r.Page && !c.Archived && c.Company == r.Company && c.Code == r.Code && c.Id != r.Id),
            "This name is already in use in this company.");
    }

    /// <summary>Records from before the companies list was merged with the branches may still name a company that is not in it. Those can be moved.</summary>
    private async Task<bool> MayMove(string page, string company) =>
        CompanySetup.Pages.Contains(page) && !await db.Set<Office>().AnyAsync(o => o.Name == company);

    /// <summary>Everything that belongs to a company follows its new name.</summary>
    public async Task RenameCompany(string actor, string from, string to)
    {
        var rows = await db.Set<AccessRecord>().Where(r => (r.Page == "departments" || r.Page == "company-policies") && r.Company == from).ToListAsync();
        foreach (var row in rows) await Write(actor, row, "save", r => r.Company = to);
        foreach (var row in await db.Set<LeavePolicy>().Where(r => r.Company == from).ToListAsync()) row.Company = to;
        foreach (var row in await db.Set<Holiday>().Where(r => r.Company == from).ToListAsync()) row.Company = to;
        foreach (var row in await db.Set<SalaryRule>().Where(r => r.Company == from).ToListAsync()) row.Company = to;
        foreach (var row in await db.Set<SalaryRun>().Where(r => r.Company == from).ToListAsync()) row.Company = to;
        await db.SaveChangesAsync();
    }

    /// <summary>A department stays as long as somebody belongs to it.</summary>
    private async Task RequireUnused(AccessRecord r, string name)
    {
        if (r.Page == "departments" && await Workforce.Directory(db).AnyAsync(e => e.Department == name && db.Set<Office>().Any(o => o.Id == e.OfficeId && o.Name == r.Company)))
            throw new AccessConflict("Employees still belong to this department. Move them first.");
    }

    /// <summary>Lists the departments that employees already use, so nothing has to be typed again.</summary>
    public async Task RegisterDepartments(string actor)
    {
        if (!await policy.Administrator(actor)) return;
        var known = await db.Set<AccessRecord>().Where(r => r.Page == "departments").ToListAsync();
        var names = await db.Set<Office>().ToDictionaryAsync(o => o.Id, o => o.Name);
        // An entry that is in use but was put away earlier comes back instead of being added twice.
        var restore = new HashSet<AccessRecord>();
        bool Missing(string company, string name)
        {
            var matches = known.Where(k => k.Company.Equals(company, StringComparison.OrdinalIgnoreCase) &&
                (name.Equals(k.Name, StringComparison.OrdinalIgnoreCase) || Slug(name) == k.Code)).OrderBy(k => k.Archived).ToArray();
            if (matches.Length > 0 && matches[0].Archived) restore.Add(matches[0]);
            return matches.Length == 0;
        }
        var staff = await Workforce.Directory(db).AsNoTracking().Where(e => !e.Archived).Select(e => new { e.OfficeId, e.Department }).Distinct().ToListAsync();
        var departments = staff.Where(e => !string.IsNullOrWhiteSpace(e.Department) && names.ContainsKey(e.OfficeId ?? 0)).Select(e => (Company: names[e.OfficeId!.Value], Name: e.Department!.Trim(), Code: Slug(e.Department)))
            .Where(d => d.Code != "" && Missing(d.Company, d.Name)).DistinctBy(d => (d.Company.ToLowerInvariant(), d.Code))
            .Select(d => new AccessRecord { Page = "departments", Name = d.Name, Company = d.Company, Code = d.Code }).ToList();
        // A department stored under a former company name moves to the first company that uses it instead of appearing twice.
        foreach (var old in known.Where(k => !k.Archived && !names.Values.Contains(k.Company, StringComparer.OrdinalIgnoreCase)))
            if (departments.Find(d => d.Code == old.Code) is { } wanted && departments.Remove(wanted))
                await Write(actor, old, "save", r => r.Company = wanted.Company);
        foreach (var row in restore) await Write(actor, row, "restore", r => (r.Archived, r.Active) = (false, true));
        await Register(actor, [..departments]);
    }
}
