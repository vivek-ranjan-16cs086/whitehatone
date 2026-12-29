using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

namespace Whitehatone.Endpoints;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public abstract partial class AccessDataController(Accounts db, AccessPolicy policy, AccessChanges changes) : Controller
{
    protected string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new AccessDenied();
    protected AccessPolicy Policy => policy;

    [HttpGet("{page}/list")]
    public async Task<IActionResult> List(string page, int draw = 0, int start = 0, int length = 25,
        string? search = null, string? sort = null, bool descending = false, bool archived = false, DateOnly? date = null)
    {
        if (!AccessCatalog.Pages.ContainsKey(page)) return NotFound();
        if (!await policy.Administrator(Actor) && !await policy.HasGrant(Actor,page,"View")) return StatusCode(403);
        var query = (await policy.Allowed(Actor,page,"View")).AsNoTracking().Where(r => r.Archived == archived);
        var total = await query.CountAsync();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(r => r.Name.Contains(search) || (r.Code != null && r.Code.Contains(search)) || r.Company.Contains(search) || (page=="modules" && r.Category != null && r.Category.Contains(search)));
        query = On(query, page, date);
        var filtered = await query.CountAsync();
        var ordered = sort switch {
            "email" when page=="workforce" => descending ? query.OrderByDescending(r=>r.Email) : query.OrderBy(r=>r.Email),
            "officeId" when page=="workforce" => descending ? query.OrderByDescending(r=>r.OfficeId) : query.OrderBy(r=>r.OfficeId),
            "shiftId" when page=="workforce" => descending ? query.OrderByDescending(r=>r.ShiftId) : query.OrderBy(r=>r.ShiftId),
            "department" => descending ? query.OrderByDescending(r=>r.Department) : query.OrderBy(r=>r.Department),
            "designation" => descending ? query.OrderByDescending(r=>r.Designation) : query.OrderBy(r=>r.Designation),
            "company" => descending ? query.OrderByDescending(r=>r.Company) : query.OrderBy(r=>r.Company),
            "category" => descending ? query.OrderByDescending(r=>r.Category) : query.OrderBy(r=>r.Category),
            "description" => descending ? query.OrderByDescending(r=>r.Description) : query.OrderBy(r=>r.Description),
            "createdAt" when page!="workforce" => descending ? query.OrderByDescending(r=>r.CreatedAt) : query.OrderBy(r=>r.CreatedAt),
            "effectiveDate" => descending ? query.OrderByDescending(r=>r.EffectiveDate) : query.OrderBy(r=>r.EffectiveDate),
            "active" => descending ? query.OrderByDescending(r=>r.Active) : query.OrderBy(r=>r.Active),
            "code" => descending ? query.OrderByDescending(r=>r.Code) : query.OrderBy(r=>r.Code),
            _ => descending ? query.OrderByDescending(r=>r.Name) : query.OrderBy(r=>r.Name)
        };
        var data = await ordered.ThenBy(r=>r.Id).Skip(Math.Max(start,0)).Take(Math.Clamp(length,1,100)).ToListAsync();
        var ids = data.Select(r=>r.Id).ToArray();
        var actions = new Dictionary<string,int[]>();
        if (page is not ("transfers" or "promotions") && await policy.MayAdminister(Actor,page))
            foreach (var action in new[]{"Edit","Delete","Restore"})
                actions[action] = await (await policy.Allowed(Actor,page,action)).Where(r=>ids.Contains(r.Id) && !r.IsSystem).Select(r=>r.Id).ToArrayAsync();
        return Json(new { draw, recordsTotal = total, recordsFiltered = filtered, data, actions });
    }

    // Employees have no creation time, so their directory is not filtered by it.
    private static IQueryable<AccessRecord> On(IQueryable<AccessRecord> query, string page, DateOnly? date)
    {
        if (date is not { } day || page == "workforce") return query;
        var (from, to) = ListDate.Utc(day);
        return query.Where(r => r.CreatedAt >= from && r.CreatedAt < to);
    }

    [HttpGet("{page}/record/{id:int}")]
    public async Task<IActionResult> Details(string page,int id)
    {
        if (!AccessCatalog.Pages.ContainsKey(page)) return NotFound();
        var row = await (await policy.Allowed(Actor,page,"View")).AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id);
        if(row!=null && page=="workforce")
        {
            var joined=await db.Set<EmployeeDetails>().Where(d=>d.EmployeeId==id).Select(d=>d.Joined).SingleOrDefaultAsync();
            row.EffectiveDate=joined?.ToDateTime(TimeOnly.MinValue);
        }
        return row == null ? NotFound() : Json(row);
    }

    [HttpGet("{page}/output/{format}")]
    public async Task<IActionResult> Output(string page,string format,string? search,string? columns,bool archived=false,DateOnly? date=null)
    {
        if (!AccessCatalog.Pages.ContainsKey(page) || format is not ("csv" or "xlsx" or "print")) return NotFound();
        var action = format=="print" ? "Print" : "Export";
        if (!await policy.Administrator(Actor) && !await policy.HasGrant(Actor,page,action)) return StatusCode(403);
        var view = await policy.Allowed(Actor,page,"View");
        var permitted = await policy.Allowed(Actor,page,action);
        var query = view.Where(r=>r.Archived==archived && permitted.Any(p=>p.Id==r.Id));
        if (!string.IsNullOrWhiteSpace(search))
            query=query.Where(r=>r.Name.Contains(search) || (r.Code!=null && r.Code.Contains(search)) || r.Company.Contains(search) || (page=="modules" && r.Category != null && r.Category.Contains(search)));
        query = On(query, page, date);
        var selected = AccessExport.GridColumns(page).Where(c=>columns==null || columns.Split(',').Contains(c,StringComparer.OrdinalIgnoreCase)).ToArray();
        if (selected.Length==0) return BadRequest(new {message="Choose a column."});
        var bytes=await AccessExport.Render(query.AsNoTracking().OrderBy(r=>r.Name).ThenBy(r=>r.Id),format,selected);
        return format switch {
            "print"=> File(bytes,"text/html; charset=utf-8"),
            "xlsx"=> File(bytes,"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",page+".xlsx"),
            _=> File(bytes,"text/csv; charset=utf-8",page+".csv")
        };
    }

    [HttpGet("matrix/{id:int}")]
    public async Task<IActionResult> Matrix(int id)
    {
        var role=await (await policy.Allowed(Actor,"roles","View")).SingleOrDefaultAsync(r=>r.Id==id);
        if (role==null) return NotFound();
        if (!await policy.Administrator(Actor) && !await policy.HasGrant(Actor,"role-permissions","View")) return StatusCode(403);
        if(role.IsSystem && role.Code=="SUPERADMIN")
            return Json(from module in AccessCatalog.Pages.Keys from action in AccessCatalog.Actions
                        select new { module,action,scope="All Companies" });
        var grants = await policy.Allowed(Actor,"role-permissions","View");
        var cells = await (from g in grants join p in policy.Live on g.PermissionId equals (int?)p.Id
            where g.RoleId == id && g.Active && !g.Archived select new {p.Module,p.Action,g.Scope}).ToListAsync();
        return Json(cells);
    }

    /// <summary>Employees to choose from. With an id, only that one, so a form can show the name of a saved choice.</summary>
    [HttpGet("employees")]
    public async Task<IActionResult> Employees(string? search,int? id=null)
    {
        if (!await policy.Administrator(Actor)) return StatusCode(403);
        var query = db.Set<Employee>().Where(e=>!db.UserClaims.Any(c=>c.UserId==e.UserId && c.ClaimType=="whitehatone:removed-employee"));
        if (id!=null) query=db.Set<Employee>().Where(e=>e.Id==id);
        else if (!string.IsNullOrWhiteSpace(search)) query=query.Where(e=>e.Name.Contains(search));
        return Json(await query.OrderBy(e=>e.Name).ThenBy(e=>e.Id).Take(100).Select(e=>new {e.Id,e.Name,Detail=e.Department}).ToArrayAsync());
    }

    /// <summary>Suggestions for the employee, transfer and promotion forms.</summary>
    [HttpGet("choices/{kind}")]
    public async Task<IActionResult> Choices(string kind,string? search,int? id=null)
    {
        if (!await policy.Administrator(Actor) && !await policy.HasGrant(Actor,"workforce","Create") && !await policy.HasGrant(Actor,"workforce","Edit") &&
            !await policy.HasGrant(Actor,"transfers","Create") && !await policy.HasGrant(Actor,"promotions","Create")) return StatusCode(403);
        search = search?.Trim() ?? "";
        if (kind=="offices") return Json(await db.Set<Office>().Where(o=>id!=null ? o.Id==id : o.Active && o.Name.Contains(search)).OrderBy(o=>o.Name).Take(100).Select(o=>new {o.Id,o.Name}).ToArrayAsync());
        if (kind=="shifts") return Json(await db.Set<Shift>().Where(s=>id!=null ? s.Id==id : s.Name.Contains(search)).OrderBy(s=>s.Name).Take(100).Select(s=>new {s.Id,s.Name}).ToArrayAsync());
        var staff = await policy.Allowed(Actor,"workforce","View");
        var names = kind switch {
            "departments" => staff.Select(e=>e.Department), "designations" => staff.Select(e=>e.Designation),
            "employment-types" => staff.Select(e=>e.Category), _ => null };
        if (names==null) return NotFound();
        var used = await names.Where(n=>n!=null && n!="" && n.Contains(search)).Distinct().Take(100).ToListAsync();
        if (kind=="employment-types") used.AddRange(EmploymentTypes.Where(t=>t.Contains(search,StringComparison.OrdinalIgnoreCase)));
        return Json(used.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(name=>new {name}));
    }
    private static readonly string[] EmploymentTypes = ["Full-time","Part-time","Contract","Intern"];

    /// <summary>The ticked boxes of one role, as "module/column" entries.</summary>
    [HttpGet("role-access/{id:int}")]
    public Task<IActionResult> RoleAccess(int id) =>
        Guard(async () => await changes.RoleAccess(Actor,id) is { } access ? Json(access) : NotFound());

    [HttpPost("role-access/{id:int}")]
    public Task<IActionResult> SaveRoleAccess(int id,[FromBody] RoleAccessInput? input) =>
        Guard(async () => Json(await changes.SaveRoleAccess(Actor,id,input!)), input != null);

    [HttpPost("employee-role/{id:int}")]
    public Task<IActionResult> SaveEmployeeRole(int id,[FromBody] EmployeeRoleInput? input) =>
        Guard(async () => { await changes.SaveEmployeeRole(Actor,id,input!); return Json(new {message="Role saved."}); }, input != null);

    [HttpPost("{page}/{operation}/{id:int}")]
    public Task<IActionResult> Change(string page,string operation,int id,[FromBody] AccessRecord? input) =>
        Guard(async () => Json(await changes.Apply(Actor,page,operation,id,input!)), input != null);

    private async Task<IActionResult> Guard(Func<Task<IActionResult>> run,bool valid=true)
    {
        if(!valid || !ModelState.IsValid) return BadRequest(new {message="Check the submitted fields."});
        try { return await run(); }
        catch(AccessDenied) { return StatusCode(403,new {message="You do not have access to this operation."}); }
        catch(ValidationException e) { return BadRequest(new {message=e.Message}); }
        catch(AttendanceError e) { return BadRequest(new {message=e.Message}); }
        catch(AccessConflict e) { return Conflict(new {message=e.Message}); }
        catch(DbUpdateConcurrencyException) { return Conflict(new {message="Another user changed this record. Reopen it."}); }
        catch(DbUpdateException e) when(e.InnerException is MySqlException {Number:1062 or 1213 or 1205})
        { return Conflict(new {message="A matching record exists or a concurrent change occurred. Refresh and retry."}); }
    }
}

[Authorize(AuthenticationSchemes="Bearer")]
[Route("api/v1/access")]
public sealed class MobileAccessController(Accounts db, AccessPolicy policy, AccessChanges changes) : AccessDataController(db,policy,changes);

