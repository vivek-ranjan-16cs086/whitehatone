using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>Companies, departments and company policies. Employees and roles refer to a company and a department by name.</summary>
public static class CompanySetup
{
    public static readonly HashSet<string> Pages = ["companies", "departments", "company-policies"];
    public static readonly string[] PolicyTypes = ["General", "Attendance", "Leave", "Code of conduct", "IT and security"];
}

public sealed partial class AccessChanges
{
    private static void Demand(bool valid, string message) { if (!valid) throw new ValidationException(message); }

    private async Task PrepareCompanySetup(AccessRecord r)
    {
        Demand(!string.IsNullOrWhiteSpace(r.Name), "Enter a name.");
        var previous = r.Id == 0 ? null : db.Entry(r).OriginalValues.GetValue<string>("Name");
        if (r.Page == "companies")
        {
            Demand(r.Name.Length <= 100, "Use at most 100 characters for the company name.");
            Demand(previous == null || previous == r.Name, "The company name cannot be changed, because employees and roles refer to it.");
            Demand(Regex.IsMatch(r.Code ?? "", "^[A-Za-z0-9-]{1,20}$"), "The employee code prefix needs 1 to 20 letters, digits or hyphens.");
            if (r.Id == 0)
            {
                r.Company = r.Name;
                Demand(!await db.Set<AccessRecord>().AnyAsync(c => c.Page == "companies" && !c.Archived && c.Company == r.Name), "This company already exists.");
            }
            return;
        }
        Demand(r.Id != 0 || await policy.Live.AnyAsync(c => c.Page == "companies" && c.Company == r.Company), "Choose an active company.");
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

    /// <summary>A company or department stays as long as somebody belongs to it.</summary>
    private async Task RequireUnused(AccessRecord r, string name)
    {
        if (r.Page == "companies" && (await db.Set<EmployeeCompany>().AnyAsync(c => c.Company == r.Company) ||
            await db.Set<AccessRecord>().AnyAsync(c => c.Company == r.Company && c.Id != r.Id && !c.Archived)))
            throw new AccessConflict("This company still has employees, departments, policies or roles. Set it to Inactive instead.");
        if (r.Page == "departments" && await Workforce.Directory(db).AnyAsync(e => e.Company == r.Company && e.Department == name))
            throw new AccessConflict("Employees still belong to this department. Move them first.");
    }

    /// <summary>Lists the companies and departments that employees and roles already use, so nothing has to be typed again.</summary>
    public async Task RegisterCompanies(string actor)
    {
        if (!await policy.Administrator(actor)) return;
        var known = await db.Set<AccessRecord>().Where(r => r.Page == "companies" || r.Page == "departments").ToListAsync();
        // An entry that is in use but was put away earlier comes back instead of being added twice.
        var restore = new HashSet<AccessRecord>();
        bool Missing(string page, string company, string? name)
        {
            var matches = known.Where(k => k.Page == page && k.Company.Equals(company, StringComparison.OrdinalIgnoreCase) &&
                (name == null || name.Equals(k.Name, StringComparison.OrdinalIgnoreCase) || Slug(name) == k.Code)).OrderBy(k => k.Archived).ToArray();
            if (matches.Length > 0 && matches[0].Archived) restore.Add(matches[0]);
            return matches.Length == 0;
        }
        var staff = await Workforce.Directory(db).AsNoTracking().Where(e => !e.Archived).Select(e => new { e.Company, e.Department }).Distinct().ToListAsync();
        var roles = await policy.Live.Where(r => r.Page == "roles").Select(r => r.Company).Distinct().ToListAsync();
        var companies = staff.Select(e => e.Company).Concat(roles).Append("WhitehatOne").Distinct(StringComparer.OrdinalIgnoreCase).Where(c => Missing("companies", c, null))
            .Select(c => new AccessRecord { Page = "companies", Name = c, Company = c, Code = c == "WhitehatOne" ? "WHO" : "EMP" });
        var departments = staff.Where(e => !string.IsNullOrWhiteSpace(e.Department)).Select(e => (e.Company, Name: e.Department!.Trim(), Code: Slug(e.Department)))
            .Where(d => d.Code != "" && Missing("departments", d.Company, d.Name)).DistinctBy(d => (d.Company.ToLowerInvariant(), d.Code))
            .Select(d => new AccessRecord { Page = "departments", Name = d.Name, Company = d.Company, Code = d.Code });
        AccessRecord[] missing = [..companies, ..departments];
        foreach (var row in restore) await Write(actor, row, "restore", r => (r.Archived, r.Active) = (false, true));
        await Register(actor, missing);
    }
}
