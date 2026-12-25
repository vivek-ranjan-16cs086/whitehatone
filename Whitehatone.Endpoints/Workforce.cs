using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public sealed class EmploymentEvent
{
    public long Id {get;set;}
    public int EmployeeId {get;set;}
    public required string Actor {get;set;}
    public DateTime At {get;set;}
    public required string Operation {get;set;}
    public string? BeforeJson {get;set;}
    public required string AfterJson {get;set;}
}

public sealed class StaffDocument
{
    [Key] public int RecordId {get;set;}
    public required byte[] Content {get;set;}
}

public static class Workforce
{
    public static readonly HashSet<string> Masters = ["companies","branches","departments","designations","teams","employment-types","grades","locations"];
    public static readonly HashSet<string> Modules = [..Masters,"workforce","contacts","documents","promotions","transfers","employee-devices","salary-records","leave-records","performance-records","asset-records"];
    public static string NavigationGroup(string page) => Masters.Contains(page) ? "Organisation" :
        Modules.Contains(page) || page=="hierarchy" ? "Employee management" : "Access management";
    private const string Removed="whitehatone:removed-employee",Inactive="whitehatone:inactive-employee";
    public static Task<bool> Disabled(Accounts db,string userId) =>
        db.UserClaims.AnyAsync(c=>c.UserId==userId && c.ClaimType==Removed);
    public static IQueryable<AccessRecord> Directory(Accounts db) =>
        from e in db.Set<Employee>()
        join profile in db.Set<EmployeeDetails>() on e.Id equals profile.EmployeeId into profiles
        from d in profiles.DefaultIfEmpty()
        let removed=db.UserClaims.Any(c=>c.UserId==e.UserId && c.ClaimType==Removed)
        select new AccessRecord {Page="workforce",Id=e.Id,EmployeeId=e.Id,Name=e.Name,Email=e.Email,
            Code=d.Code, Department=e.Department,Designation=e.Designation,OfficeId=e.OfficeId,ShiftId=e.ShiftId,
            Company=db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==e.Id).Select(c=>c.Company).FirstOrDefault()??"WhitehatOne",
            Category=d.EmploymentType,Revision=e.Revision,IsSystem=false,BranchId=null,CreatedBy="",Active=!removed,
            TeamId=db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==e.Id).Select(c=>c.TeamId).FirstOrDefault(),
            GradeId=db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==e.Id).Select(c=>c.GradeId).FirstOrDefault(),
            Archived=removed && !db.UserClaims.Any(c=>c.UserId==e.UserId && c.ClaimType==Inactive)};

    private static void Require(bool valid,string message)
    { if(!valid) throw new ValidationException(message); }

    public static async Task<AccessRecord> Change(Accounts db,AccessPolicy policy,string actor,string operation,int id,AccessRecord input,UserManager<IdentityUser>? users=null)
    {
        var action=operation switch {"archive"=>"Delete","restore"=>"Restore","save" when id==0=>"Create",_=>"Edit"};
        var original=id==0?null:await (await policy.Allowed(actor,"workforce",action)).SingleOrDefaultAsync(e=>e.Id==id)??throw new AccessDenied();
        if(original!=null && original.Revision!=input.Revision) throw new AccessConflict("Employee changed. Reopen the editor.");
        var staff=id==0?null:await db.Set<Employee>().SingleAsync(e=>e.Id==id);
        if(operation=="save")
        {
            if(staff!=null && !await policy.Administrator(actor))
            {
                if(await policy.Administrator(staff.UserId))throw new AccessDenied();
                if(staff.UserId==actor && (input.Department!=staff.Department || input.OfficeId!=staff.OfficeId ||
                    input.Designation!=staff.Designation || input.TeamId!=original!.TeamId || input.GradeId!=original.GradeId))
                    throw new ValidationException("Another authorised manager must change your own assignment.");
            }
            Require(original?.Archived!=true,"Restore this employee before editing.");
            var company=await policy.Live.SingleOrDefaultAsync(c=>c.Page=="companies" && c.Company==input.Company);
            Require(company!=null,"Select an active company.");
            Require(original==null || original.Company==input.Company,"Use the transfer workflow for employment changes.");
            Require(await policy.Live.AnyAsync(r=>r.Page=="locations" && r.OfficeId==input.OfficeId && r.Company==input.Company),"Select an active office in this company.");
            foreach(var (page,name) in new[]{("departments",input.Department),("designations",input.Designation)})
                Require(await policy.Live.AnyAsync(r=>r.Page==page && r.Name==name && r.Company==input.Company),"Select an active entry from "+page+".");
            if(!string.IsNullOrWhiteSpace(input.Category))
                Require(await policy.Live.AnyAsync(r=>r.Page=="employment-types" && r.Name==input.Category && r.Company==input.Company),"Select an active employment type.");
            var email=input.Email?.Trim()??"";
            var employee=new Employee(email,input.Name,input.Department!,input.Designation!,input.OfficeId??0,input.ShiftId??0)
                {Revision=input.Revision,JobRoleId=staff?.JobRoleId};
            if(id==0 && users!=null && await users.FindByEmailAsync(email)==null)
            {
                var account=await users.CreateAsync(new IdentityUser{Email=email,UserName=email});
                Require(account.Succeeded,string.Join(" ",account.Errors.Select(e=>e.Description)));
            }
            await new Attendance(db,TimeProvider.System).SaveEmployee(id==0?null:id,employee);
            if(id==0)
            {
                staff=await db.Set<Employee>().SingleAsync(e=>e.Email==email);
            }
            foreach(var (page,key) in new[]{("teams",input.TeamId),("grades",input.GradeId)})
                if(key.HasValue) Require(await policy.Live.AnyAsync(c=>c.Id==key && c.Page==page && c.Company==input.Company),"Select an active record in "+page+".");
            var assignment=await db.Set<EmployeeCompany>().FindAsync(staff!.Id);
            if(assignment==null){assignment=new EmployeeCompany{EmployeeId=staff.Id,Company=input.Company};db.Add(assignment);}
            assignment.TeamId=input.TeamId;assignment.GradeId=input.GradeId;
            var details=await db.Set<EmployeeDetails>().FindAsync(staff!.Id);
            if(details==null){details=new EmployeeDetails{EmployeeId=staff.Id};db.Add(details);}
            if(string.IsNullOrWhiteSpace(details.Code))
            {
                var basis=company!.Code+"-"+staff.Id.ToString("D6");
                var candidate=basis;
                for(var suffix=1;await db.Set<EmployeeDetails>().AnyAsync(d=>d.EmployeeId!=staff.Id && d.Code==candidate);suffix++)
                    candidate=basis+"-"+suffix;
                details.Code=candidate;
            }
            details.EmploymentType=input.Category;
            Require(!input.EffectiveDate.HasValue || !details.BirthDate.HasValue ||
                DateOnly.FromDateTime(input.EffectiveDate.Value)>details.BirthDate,"Joining date must follow birth date.");
            details.Joined=input.EffectiveDate.HasValue?DateOnly.FromDateTime(input.EffectiveDate.Value):null;
        }
        else
        {
            Require(staff!=null,"Employee not found.");
            Require(staff!.UserId!=actor,"You cannot change your own employment status.");
            Require(!await policy.Administrator(staff.UserId),"This administrator account is protected.");
            Require(operation=="restore" || original?.Archived!=true,"Restore this employee first.");
            var claims=await db.UserClaims.Where(c=>c.UserId==staff.UserId && (c.ClaimType==Removed || c.ClaimType==Inactive)).ToListAsync();
            db.RemoveRange(claims);
            if(operation=="archive" || operation=="status" && !input.Active)
            {
                db.Add(new IdentityUserClaim<string>{ClaimType=Removed,ClaimValue=actor,UserId=staff.UserId});
                if(operation=="status")db.Add(new IdentityUserClaim<string>{ClaimType=Inactive,ClaimValue=actor,UserId=staff.UserId});
            }
            staff.Revision++;
            var account=await db.Users.FindAsync(staff.UserId);
            if(account!=null)account.SecurityStamp=Guid.NewGuid().ToString();
        }
        await db.SaveChangesAsync();
        var saved=await Directory(db).SingleAsync(e=>e.Id==staff!.Id);
        db.Add(new EmploymentEvent{EmployeeId=saved.Id,Actor=actor,At=DateTime.UtcNow,Operation=operation,
            BeforeJson=original==null?null:JsonSerializer.Serialize(original),AfterJson=JsonSerializer.Serialize(saved)});
        await db.SaveChangesAsync();
        return saved;
    }

    public static async Task Prepare(Accounts db,AccessPolicy policy,AccessRecord r,AccessRecord input,string actor)
    {
        if(Masters.Contains(r.Page))
        {
            Require(!string.IsNullOrWhiteSpace(r.Name) && !string.IsNullOrWhiteSpace(r.Code),"Name and code are required.");
            if(r.Page=="companies")
            {
                Require(Regex.IsMatch(r.Code!,@"^[A-Za-z0-9-]{1,20}$"),"The employee code prefix must contain 1–20 letters, digits or hyphens.");
                Require(!await db.Set<AccessRecord>().AnyAsync(c=>c.Page=="companies" && c.Company==r.Company && c.Id!=r.Id),"This company already exists.");
            }
            else Require(await policy.Live.AnyAsync(c=>c.Page=="companies" && c.Company==r.Company),"Choose an active company.");
            Require(!await policy.Live.AnyAsync(c=>c.Page==r.Page && c.Company==r.Company && c.Name==r.Name && c.Id!=r.Id),"This name is already in use.");
            if(r.Page=="locations")
            {
                Require(input.Latitude is >= -90 and <=90 && input.Longitude is >= -180 and <=180 && input.RadiusMeters is >=1 and <=10000,"Enter valid coordinates and radius.");
                if(r.BranchId.HasValue) Require(await policy.Live.AnyAsync(b=>b.Id==r.BranchId && b.Page=="branches" && b.Company==r.Company),"Select a branch in this company.");
                var office=new Office(r.Name,input.Latitude!.Value,input.Longitude!.Value,input.RadiusMeters!.Value);
                if(r.OfficeId.HasValue)
                {
                    var existing=await db.Set<Office>().SingleAsync(o=>o.Id==r.OfficeId);
                    db.Entry(existing).CurrentValues.SetValues(office with{Id=existing.Id});
                }
                else {db.Add(office);await db.SaveChangesAsync();r.OfficeId=office.Id;}
            }
            return;
        }
        var employee=await db.Set<Employee>().SingleOrDefaultAsync(e=>e.Id==r.EmployeeId);
        Require(employee!=null,"Select an employee.");
        r.Company=await db.Set<EmployeeCompany>().Where(c=>c.EmployeeId==r.EmployeeId).Select(c=>c.Company).SingleOrDefaultAsync()??"WhitehatOne";
        if(r.Id==0)r.Code=Guid.NewGuid().ToString("N");
        if(r.Page is "transfers" or "promotions")
        {
            if(!await (await policy.Allowed(actor,r.Page,"Create",Directory(db))).AnyAsync(e=>e.Id==r.EmployeeId && e.Active))
                throw new AccessDenied();
            if(!await policy.Administrator(actor) && (employee!.UserId==actor || await policy.Administrator(employee.UserId)))throw new AccessDenied();
            Require(r.EffectiveDate.HasValue && r.EffectiveDate.Value.Date<=DateTime.UtcNow.Date,"Choose an effective date up to today.");
            Require(!string.IsNullOrWhiteSpace(r.Description),"Enter the reason for this change.");
            var before=JsonSerializer.Serialize(employee);
            Employee next;
            if(r.Page=="transfers")
            {
                Require(await policy.Live.AnyAsync(c=>c.Page=="locations" && c.Company==r.Company && c.OfficeId==r.OfficeId),"Choose an office in this company.");
                Require(await policy.Live.AnyAsync(c=>c.Page=="departments" && c.Company==r.Company && c.Name==r.Department),"Choose a department in this company.");
                next=employee! with{OfficeId=r.OfficeId!.Value,Department=r.Department!};
            }
            else
            {
                Require(await policy.Live.AnyAsync(c=>c.Page=="designations" && c.Company==r.Company && c.Name==r.Designation),"Choose a designation in this company.");
                next=employee! with{Designation=r.Designation!};
            }
            next.Revision++;
            db.Entry(employee!).CurrentValues.SetValues(next);
            r.Name=employee!.Name;
            db.Add(new EmploymentEvent{EmployeeId=employee.Id,Actor=actor,At=DateTime.UtcNow,Operation=r.Page,BeforeJson=before,AfterJson=JsonSerializer.Serialize(next)});
        }
        else Require(!string.IsNullOrWhiteSpace(r.Name),"Enter a title or name.");
        if(r.Page=="contacts")Require(!string.IsNullOrWhiteSpace(r.Description) && new PhoneAttribute().IsValid(r.Description),"Enter a valid emergency phone number.");
        if(r.Page=="salary-records")Require(r.Amount is >=0 && r.EffectiveDate.HasValue,"Enter a nonnegative amount and an effective date.");
        if(r.Page=="documents" && r.Id==0) Require(!string.IsNullOrEmpty(input.FileContent),"Select a document scan.");
    }

    public static async Task SaveDocument(Accounts db,int recordId,string content)
    {
        byte[] bytes;
        try {bytes=Convert.FromBase64String(content);}catch(FormatException){throw new ValidationException("Invalid document encoding.");}
        Require(bytes.Length is > 4 and <= 2097152 && (bytes.AsSpan().StartsWith(new byte[]{255,216,255}) ||
            bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})),"Choose a JPEG or PNG scan up to 2 MB.");
        var doc=await db.Set<StaffDocument>().FindAsync(recordId);
        if(doc==null)db.Add(new StaffDocument{RecordId=recordId,Content=bytes});else doc.Content=bytes;
    }

    public static async Task CheckDependencies(Accounts db,AccessRecord r)
    {
        if(!Masters.Contains(r.Page))return;
        var used= r.Page switch {
            "companies"=>await db.Set<AccessRecord>().AnyAsync(c=>c.Company==r.Company && c.Id!=r.Id && !c.Archived) ||
                await db.Set<EmployeeCompany>().AnyAsync(c=>c.Company==r.Company),
            "locations"=>await db.Set<Employee>().AnyAsync(e=>e.OfficeId==r.OfficeId),
            "branches"=>await db.Set<AccessRecord>().AnyAsync(c=>c.BranchId==r.Id && !c.Archived),
            "teams"=>await db.Set<EmployeeCompany>().AnyAsync(c=>c.TeamId==r.Id),
            "grades"=>await db.Set<EmployeeCompany>().AnyAsync(c=>c.GradeId==r.Id),
            "departments"=>await Directory(db).AnyAsync(e=>e.Company==r.Company && e.Department==r.Name),
            "designations"=>await Directory(db).AnyAsync(e=>e.Company==r.Company && e.Designation==r.Name),
            "employment-types"=>await Directory(db).AnyAsync(e=>e.Company==r.Company && e.Category==r.Name),_=>false};
        if(used)throw new AccessConflict("This record is referenced by employees or organisation records.");
    }
}
