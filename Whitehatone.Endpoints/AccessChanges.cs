using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class AccessDenied : Exception;
public sealed class AccessConflict(string message) : Exception(message);

public sealed partial class AccessChanges(Accounts db, AccessPolicy policy, Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser>? users=null)
{
    public static readonly Dictionary<string,string[]> Fields = new()
    {
        ["modules"] = ["Name","Category","Description","Active"],
        ["roles"] = ["Name","Code","Description","Active"],
        ["permissions"] = ["Module","Action","Company","Description"],
        ["role-permissions"] = ["RoleId","PermissionId","Scope"],
        ["responsibilities"] = ["Name","Code","Company","Description","Department","Designation","RoleId","Category","Priority","Frequency","Outcome","Kpi","ManagerId","EffectiveDate"],
        ["role-responsibilities"] = ["RoleId","ResponsibilityId"],
        ["employee-roles"] = ["EmployeeId","RoleId"],
        ["employee-responsibilities"] = ["EmployeeId","ResponsibilityId"],
        ["hierarchy"] = ["EmployeeId","ManagerId"],
        ["authorities"] = ["EmployeeId","Module","Action","Scope","Priority"],
        ["workforce"] = ["Name","Email","Company","Department","Designation","OfficeId","ShiftId","EffectiveDate","Category"],
        ["documents"] = ["Name","EmployeeId","Category","FileContent"],
        ["contacts"] = ["Name","EmployeeId","Category","Description"],
        ["transfers"] = ["EmployeeId","OfficeId","Department","EffectiveDate","Description"],
        ["promotions"] = ["EmployeeId","Designation","EffectiveDate","Description"],
        ["employee-devices"] = ["Name","EmployeeId","Category","Description","EffectiveDate"],
        ["departments"] = ["Name","Company","Description","Active"],
        ["company-policies"] = ["Name","Company","Category","EffectiveDate","Description","Active"],
        ["asset-records"] = ["Name","EmployeeId","Category","Description","EffectiveDate"],
    };

    public async Task<AccessRecord> Apply(string actor, string page, string operation, int id, AccessRecord input,bool importing=false)
    {
        if (!Fields.ContainsKey(page)) throw new ValidationException("Unknown module.");
        var action = operation switch {
            "save" when id == 0 => AccessCatalog.Assignment(page) ? "Assign" : "Create",
            "save" or "status" => "Edit", "archive" => "Delete", "restore" => "Restore",
            _ => throw new ValidationException("Unknown operation.")
        };
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var admin = await policy.Administrator(actor);
        // Delegated responsibility editors cannot redefine grants, reporting scope or approval authority.
        if (!await policy.MayAdminister(actor,page) || input.IsSystem && !admin) throw new AccessDenied();
        if (!admin && !await policy.HasGrant(actor,page,action)) throw new AccessDenied();
        var allowed = await policy.Allowed(actor,page,action);
        if (page == "workforce")
        {
            var result = await Workforce.Change(db,policy,actor,operation,id,input,users);
            if (!await allowed.AnyAsync(r=>r.Id==result.Id)) throw new AccessDenied();
            if (importing && !await (await policy.Allowed(actor,page,"Import")).AnyAsync(r=>r.Id==result.Id)) throw new AccessDenied();
            await transaction.CommitAsync();
            return result;
        }
        var record = id == 0 && operation == "save" ? new AccessRecord { Page = page, CreatedAt = DateTime.UtcNow, CreatedBy = actor } :
            await allowed.SingleOrDefaultAsync(r => r.Id == id) ?? throw new AccessDenied();
        if (id != 0 && record.Revision != input.Revision) throw new AccessConflict("This record changed. Open it again.");
        if (record.IsSystem) throw new ValidationException("This system role is protected.");
        if (id != 0 && page is "transfers" or "promotions") throw new AccessConflict("Post a new employment change to correct this history.");
        if (record.Archived && operation != "restore") throw new ValidationException("Restore this record first.");
        var before = id == 0 ? null : JsonSerializer.Serialize(record);
        if (operation == "save")
        {
            foreach (var field in Fields[page])
            {
                var property = typeof(AccessRecord).GetProperty(field)!;
                var value = property.GetValue(input);
                property.SetValue(record, value is string s ? s.Trim() : value);
            }
            if (page == "modules") await PrepareModule(record);
            if (CompanySetup.Pages.Contains(page)) await PrepareCompanySetup(record);
            if (page == "roles" && string.IsNullOrEmpty(record.Code)) record.Code = Slug(record.Name);
            if (Workforce.Modules.Contains(page)) await Workforce.Prepare(db,policy,record,input,actor);
            else await Validate(record);
            record.FileContent=null;
            // Codes are unique, deleted records included, so adding one again brings the deleted record back.
            if (id == 0 && await allowed.SingleOrDefaultAsync(r => r.Page == page && r.Company == record.Company && r.Code == record.Code && r.Archived && !r.IsSystem) is { } deleted)
            {
                before = JsonSerializer.Serialize(deleted);
                foreach (var field in Fields[page].Append("Name"))
                {
                    var property = typeof(AccessRecord).GetProperty(field)!;
                    property.SetValue(deleted, property.GetValue(record));
                }
                deleted.Active = record.Active;
                deleted.Archived = false;
                record = deleted;
                id = deleted.Id;
            }
            if (id != 0 && db.Entry(record).OriginalValues.GetValue<string>("Company") is var former && former != record.Company && !await MayMove(page, former))
                throw new ValidationException("Company cannot be changed on an existing record.");
        }
        else if (operation == "archive")
        {
            if (await db.Set<AccessRecord>().AnyAsync(r => !r.Archived && (r.RoleId == id || r.PermissionId == id || r.ResponsibilityId == id)))
                throw new AccessConflict("Remove the assignments of this record first.");
            await RequireUnused(record, record.Name);
            record.Archived = true;
        }
        else
        {
            if (operation == "restore") record.Archived = false;
            else record.Active = input.Active;
            if (record.Active && !Workforce.Modules.Contains(page)) await Validate(record);
        }
        record.UpdatedBy = actor;
        record.UpdatedAt = DateTime.UtcNow;
        record.Revision++;
        if (id == 0) db.Add(record);
        await db.SaveChangesAsync();
        if (page == "documents" && operation=="save" && input.FileContent!=null)
            await Workforce.SaveDocument(db,record.Id,input.FileContent);
        if (!await allowed.AnyAsync(r => r.Id == record.Id)) throw new AccessDenied();
        db.Add(new AccessAudit { RecordId = record.Id, Actor = actor, Operation = operation, At = record.UpdatedAt,
            BeforeJson = before, AfterJson = JsonSerializer.Serialize(record) });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return record;
    }

    private async Task Validate(AccessRecord r)
    {
        static void Require(bool valid, string message) { if (!valid) throw new ValidationException(message); }
        var fields = Fields[r.Page];
        if (fields.Contains("Name"))
            Require(!string.IsNullOrWhiteSpace(r.Name) && !string.IsNullOrWhiteSpace(r.Code), r.Page == "roles" ? "Enter a name and a slug." : "Enter a name and code.");
        Require(r.Priority >= 0, "Priority must be zero or greater.");
        var companies = new List<string>();
        var names = new List<string>();
        foreach (var (field, id, page) in new[] { ("RoleId",r.RoleId,"roles"),("PermissionId",r.PermissionId,"permissions"),("ResponsibilityId",r.ResponsibilityId,"responsibilities") })
        {
            if (!fields.Contains(field) || (r.Page == "responsibilities" && id == null)) continue;
            var target = await policy.Live.SingleOrDefaultAsync(t => t.Id == id && t.Page == page);
            Require(target != null && !(target.IsSystem && target.Code == "SUPERADMIN"), "Choose an active, assignable " + page + " record.");
            companies.Add(target!.Company);
            names.Add(target.Name);
        }
        foreach (var (field,id) in new[] { ("EmployeeId",r.EmployeeId),("ManagerId",r.ManagerId) })
        {
            if (!fields.Contains(field) || (r.Page == "responsibilities" && id == null)) continue;
            var employee = await db.Set<Employee>().SingleOrDefaultAsync(e => e.Id == id &&
                !db.UserClaims.Any(c => c.UserId == e.UserId && c.ClaimType == "whitehatone:removed-employee"));
            Require(employee != null,"Choose an active employee.");
            companies.Add(await db.Set<EmployeeCompany>().Where(c => c.EmployeeId == id).Select(c => c.Company).SingleOrDefaultAsync() ?? "WhitehatOne");
            names.Add(employee!.Name);
        }
        if (fields.Contains("Company") || r.Page is "modules" or "roles") companies.Add(r.Company);
        Require(companies.Count > 0 && companies.All(c => !string.IsNullOrWhiteSpace(c) && c == companies[0]),"All selections must belong to one company.");
        r.Company = companies[0];
        var own = r.Page == "permissions" && r.Action == PermissionCatalog.Off && PermissionCatalog.OwnPages.Any(p => p.Key == r.Module);
        if (fields.Contains("Module")) Require(r.Module != null && (own || (await policy.ModuleTitles()).ContainsKey(r.Module)),"Choose a module.");
        if (fields.Contains("Action")) Require(own || AccessCatalog.Actions.Contains(r.Action),"Choose an action.");
        if (fields.Contains("Scope")) Require(AccessCatalog.Scopes.Contains(r.Scope),"Choose a scope.");
        if (r.Page == "responsibilities") Require(AccessCatalog.Frequencies.Contains(r.Frequency),"Choose a frequency.");
        if (r.Page == "authorities") Require(r.Action is "Approve" or "Reject","Choose Approve or Reject.");
        if (r.Page == "hierarchy")
        {
            var seen = new HashSet<int?> { r.EmployeeId };
            var manager = r.ManagerId;
            while (manager.HasValue)
            {
                Require(seen.Add(manager),"The reporting hierarchy would contain a cycle.");
                manager = await policy.Live.Where(h => h.Page == "hierarchy" && h.EmployeeId == manager && h.Id != r.Id).Select(h => h.ManagerId).SingleOrDefaultAsync();
            }
        }
        if (!fields.Contains("Name"))
        {
            r.Name = string.Join(" / ",names.Concat(new[]{r.Module,r.Action,r.Scope}.OfType<string>()));
            if (r.Name.Length > 120) r.Name = r.Name[..120];
            r.Code = r.Page switch {
                "hierarchy" => $"{r.EmployeeId}", "permissions" => $"{r.Module}/{r.Action}",
                "authorities" => $"{r.EmployeeId}/{r.Module}/{r.Action}",
                _ => $"{r.EmployeeId}/{r.RoleId}/{r.PermissionId}/{r.ResponsibilityId}"
            };
        }
        Validator.ValidateObject(r,new ValidationContext(r),true);
    }
}
