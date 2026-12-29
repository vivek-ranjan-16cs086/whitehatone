using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualBasic.FileIO;

namespace Whitehatone.Endpoints;

public abstract partial class AccessDataController
{
    [HttpGet("workforce/profile/{id:int}/{tab}")]
    public async Task<IActionResult> ProfileTab(int id,string tab)
    {
        var employee=await (await policy.Allowed(Actor,"workforce","View")).SingleOrDefaultAsync(e=>e.Id==id);
        if(employee==null)return NotFound();
        var personal=await policy.Administrator(Actor) || await db.Set<Employee>().AnyAsync(e=>e.Id==id && e.UserId==Actor);
        if(tab=="overview")
        {
            var details=personal?await db.Set<EmployeeDetails>().Where(d=>d.EmployeeId==id)
                .Select(d=>new{d.Mobile,d.Address,d.BirthDate,d.EmergencyContact,d.EmergencyPhone}).SingleOrDefaultAsync():null;
            var contacts=await (await policy.Allowed(Actor,"contacts","View")).Where(r=>r.EmployeeId==id && r.Active && !r.Archived)
                .Select(r=>new{r.Name,Relationship=r.Category,Phone=r.Description}).ToListAsync();
            return Json(new {employee.Name,employee.Code,employee.Email,employee.Company,personal=details,contacts,
                canEditPersonal=personal && !employee.Archived && await (await policy.Allowed(Actor,"workforce","Edit")).AnyAsync(r=>r.Id==id),employee.Revision});
        }
        if(tab=="employment")
        {
            var manager=await (from h in policy.Live join e in db.Set<Employee>() on h.ManagerId equals (int?)e.Id
                where h.Page=="hierarchy" && h.EmployeeId==id select e.Name).FirstOrDefaultAsync();
            var devices=await (await policy.Allowed(Actor,"employee-devices","View")).Where(r=>r.EmployeeId==id && r.Active && !r.Archived)
                .Select(r=>new {r.Name,r.Category}).ToListAsync();
            var joined=await db.Set<EmployeeDetails>().Where(d=>d.EmployeeId==id).Select(d=>d.Joined).SingleOrDefaultAsync();
            return Json(new{employee.Department,employee.Designation,EmploymentType=employee.Category,joined,manager,
                Status=employee.Archived?"Archived":employee.Active?"Active":"Inactive",Office=await db.Set<Office>().Where(o=>o.Id==employee.OfficeId).Select(o=>o.Name).FirstOrDefaultAsync(),
                Shift=await db.Set<Shift>().Where(o=>o.Id==employee.ShiftId).Select(o=>o.Name).FirstOrDefaultAsync(),devices});
        }
        if(tab=="attendance")
            return Json(await db.Set<Punch>().Where(p=>p.EmployeeId==id).OrderByDescending(p=>p.At).Take(100)
                .Select(p=>new {p.Day,p.At,Direction=p.CheckIn?"In":"Out"}).ToListAsync());
        if(tab=="activity-history")
            return Json(await db.Set<EmploymentEvent>().Where(e=>e.EmployeeId==id).OrderByDescending(e=>e.Id).Take(100)
                .Select(e=>new{e.At,e.Operation,e.Actor}).ToListAsync());
        if(tab=="responsibilities")
        {
            var memberships=await policy.Allowed(Actor,"employee-roles","View");
            var roles=from m in memberships join r in policy.Live on m.RoleId equals (int?)r.Id
                      where m.EmployeeId==id && m.Active && !m.Archived select r;
            var mappings=await policy.Allowed(Actor,"role-responsibilities","View");
            var direct=await policy.Allowed(Actor,"employee-responsibilities","View");
            var responsibilities=await (await policy.Allowed(Actor,"responsibilities","View")).Where(r=>r.Active && !r.Archived &&
                (direct.Any(d=>d.EmployeeId==id && d.Active && !d.Archived && d.ResponsibilityId==r.Id) ||
                 roles.Any(role=>role.Id==r.RoleId || mappings.Any(m=>m.RoleId==role.Id && m.ResponsibilityId==r.Id && m.Active && !m.Archived))))
                .Select(r=>new{r.Name,r.Frequency,r.Outcome}).ToListAsync();
            return Json(new{roles=await roles.Select(r=>r.Name).ToListAsync(),responsibilities});
        }
        if(tab=="assets")
        {
            if(!await policy.Administrator(Actor) && !User.IsInRole("HR") && !(await policy.ModuleGrants(Actor)).Contains("asset-inventory/View"))return StatusCode(403);
            return Json(await (from l in db.Set<AssetAllocation>() join a in db.Set<Asset>() on l.AssetId equals a.Id where l.EmployeeId==id
                orderby l.Id descending select new{a.Tag,a.Name,a.Category,l.GivenOn,l.DueOn,l.ReturnedOn}).Take(100).ToListAsync());
        }
        var page=tab=="documents"?"documents":null;
        if(page==null)return NotFound();
        if(!await policy.Administrator(Actor) && !await policy.HasGrant(Actor,page,"View"))return StatusCode(403);
        return Json(await (await policy.Allowed(Actor,page,"View")).Where(r=>r.EmployeeId==id && !r.Archived)
            .OrderByDescending(r=>r.Id).Take(100).Select(r=>new{r.Id,r.Name,r.Category,r.Description,r.EffectiveDate}).ToListAsync());
    }

    [HttpPost("workforce/profile/{id:int}/personal")]
    public async Task<IActionResult> Personal(int id,[FromBody] PersonalUpdate value)
    {
        if(!ModelState.IsValid || value.BirthDate>DateOnly.FromDateTime(DateTime.UtcNow))
            return BadRequest(new{message="Check phone, birth date and address."});
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if(!await (await policy.Allowed(Actor,"workforce","Edit")).AnyAsync(r=>r.Id==id && !r.Archived))return NotFound();
        var employee=await db.Set<Employee>().SingleAsync(e=>e.Id==id);
        if(employee.UserId!=Actor && !await policy.Administrator(Actor))return StatusCode(403);
        if(employee.Revision!=value.Revision)return Conflict(new{message="Employee changed. Reopen the profile."});
        var details=await db.Set<EmployeeDetails>().FindAsync(id);
        if(details==null){details=new EmployeeDetails{EmployeeId=id};db.Add(details);}
        if(value.BirthDate.HasValue && details.Joined<=value.BirthDate)return BadRequest(new{message="Birth date must precede joining date."});
        details.BirthDate=value.BirthDate;details.Mobile=value.Mobile;details.Address=value.Address;employee.Revision++;
        db.Add(new EmploymentEvent{EmployeeId=id,Actor=Actor,At=DateTime.UtcNow,Operation="personal-update",AfterJson="{}"});
        await db.SaveChangesAsync();await tx.CommitAsync();return Json(new{employee.Revision});
    }

    [HttpGet("documents/file/{id:int}")]
    public async Task<IActionResult> DownloadDocument(int id)
    {
        if(!await (await policy.Allowed(Actor,"documents","View")).AnyAsync(r=>r.Id==id && !r.Archived))return NotFound();
        var bytes=await db.Set<StaffDocument>().Where(d=>d.RecordId==id).Select(d=>d.Content).SingleOrDefaultAsync();
        if(bytes==null)return NotFound();
        Response.Headers["X-Content-Type-Options"]="nosniff";
        return File(bytes,"application/octet-stream","document-"+id+(bytes[0]==255?".jpg":".png"));
    }

    [HttpPost("workforce/import")]
    [Microsoft.AspNetCore.Mvc.RequestSizeLimit(1048576)]
    public async Task<IActionResult> ImportStaff([FromBody] StaffCsv upload)
    {
        if(!await policy.Administrator(Actor) && (!await policy.HasGrant(Actor,"workforce","Import") || !await policy.HasGrant(Actor,"workforce","Create")))return StatusCode(403);
        if(string.IsNullOrWhiteSpace(upload.Csv) || upload.Csv.Length>500000)return BadRequest(new {message="Select a CSV file under 500 KB."});
        using var parser=new TextFieldParser(new StringReader(upload.Csv.TrimStart('\uFEFF'))){TextFieldType=FieldType.Delimited,HasFieldsEnclosedInQuotes=true};
        parser.SetDelimiters(",");
        string[] header=["Name","Email","Company","Department","Designation","OfficeId","ShiftId"];
        var rows=new List<string[]>();
        try
        {
            if(parser.EndOfData || !header.SequenceEqual(parser.ReadFields()??[],StringComparer.OrdinalIgnoreCase))
                return BadRequest(new{message="Expected headers: "+string.Join(",",header)});
            while(!parser.EndOfData)
            {
                rows.Add(parser.ReadFields()??[]);
                if(rows.Count>500)return BadRequest(new{message="A single import supports up to 500 rows."});
            }
        }
        catch(MalformedLineException){return BadRequest(new{message="Malformed CSV at line "+parser.ErrorLineNumber});}
        var errors=new List<object>();var inserted=0;
        for(var i=0;i<rows.Count;i++)
        {
            var row=rows[i];
            try
            {
                if(row.Length!=header.Length || !int.TryParse(row[5],out var office) || !int.TryParse(row[6],out var shift))
                    throw new ValidationException("Expected seven columns with numeric office and shift IDs.");
                await changes.Apply(Actor,"workforce","save",0,new AccessRecord{Name=row[0],Email=row[1],Company=row[2],Department=row[3],Designation=row[4],OfficeId=office,ShiftId=shift},true);
                inserted++;
            }
            catch(Exception e) when(e is ValidationException or AttendanceError or AccessDenied or DbUpdateException)
            {
                errors.Add(new{row=i+2,message=e is ValidationException or AttendanceError?e.Message:"Access denied or a conflicting record exists."});
            }
            db.ChangeTracker.Clear();
        }
        return Json(new{inserted,errors});
    }
}
public sealed record StaffCsv(string Csv);
public sealed record PersonalUpdate(int Revision,[MaxLength(32),Phone] string? Mobile,
    [MaxLength(300)] string? Address,DateOnly? BirthDate);
