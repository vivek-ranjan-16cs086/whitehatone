using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance")]
public class StaffController(Attendance service, Accounts accounts, UserManager<IdentityUser> users, AccessPolicy policy) : Controller
{
    private bool Ajax => Request.Headers["X-Requested-With"] == "XMLHttpRequest";
    private IActionResult ValidationErrors() => BadRequest(new
    {
        message = string.Join(" ", ModelState.Values.SelectMany(value => value.Errors)
            .Select(error => string.IsNullOrEmpty(error.ErrorMessage) ? "Check the submitted values." : error.ErrorMessage))
    });

    [HttpGet("employees/data"), Permit("employees", "View")]
    public async Task<IActionResult> EmployeeData(int draw=0,int start=0,int length=25,string? search=null,string? sort=null,bool descending=false,bool export=false,DateOnly? date=null)
    {
        var query = from employee in accounts.Set<Employee>().AsNoTracking()
                    join office in accounts.Set<Office>() on employee.OfficeId equals office.Id
                    join shift in accounts.Set<Shift>() on employee.ShiftId equals shift.Id
                    join role in accounts.Set<JobRole>() on employee.JobRoleId equals (int?)role.Id into roles
                    from role in roles.DefaultIfEmpty()
                    let off=accounts.UserClaims.Any(c=>c.UserId==employee.UserId && c.ClaimType=="whitehatone:removed-employee")
                    // Inactive employees stay in the list; removed ones do not.
                    where !off || accounts.UserClaims.Any(c=>c.UserId==employee.UserId && c.ClaimType=="whitehatone:inactive-employee")
                    select new {
                        employee.Id,employee.Name,employee.Email,employee.Department,employee.Designation,employee.Revision,Active=!off,
                        JobRole=role==null ? "Unassigned" : role.Name,Office=office.Name,Shift=shift.Name,
                        Registered=accounts.Set<EmployeeDetails>().Any(d=>d.EmployeeId==employee.Id && d.ProtectedFace!=null),
                        Joined=accounts.Set<EmployeeDetails>().Where(d=>d.EmployeeId==employee.Id).Select(d=>d.Joined).FirstOrDefault()
                    };
        var total = await query.CountAsync();
        if(!string.IsNullOrWhiteSpace(search))
            query=query.Where(e=>e.Name.Contains(search) || e.Email.Contains(search) || e.Department.Contains(search) ||
                e.Designation.Contains(search) || e.Office.Contains(search) || e.JobRole.Contains(search) || e.Shift.Contains(search));
        if(date!=null) query=query.Where(e=>accounts.Set<EmployeeDetails>().Any(d=>d.EmployeeId==e.Id && d.Joined==date));
        var filtered = await query.CountAsync();
        var ordered=sort switch {
            "department"=>descending?query.OrderByDescending(e=>e.Department):query.OrderBy(e=>e.Department),
            "designation"=>descending?query.OrderByDescending(e=>e.Designation):query.OrderBy(e=>e.Designation),
            "office"=>descending?query.OrderByDescending(e=>e.Office):query.OrderBy(e=>e.Office),
            "shift"=>descending?query.OrderByDescending(e=>e.Shift):query.OrderBy(e=>e.Shift),
            "jobRole"=>descending?query.OrderByDescending(e=>e.JobRole):query.OrderBy(e=>e.JobRole),
            "active"=>descending?query.OrderByDescending(e=>e.Active):query.OrderBy(e=>e.Active),
            "joined"=>descending?query.OrderByDescending(e=>e.Joined):query.OrderBy(e=>e.Joined),
            "registered"=>descending?query.OrderByDescending(e=>e.Registered):query.OrderBy(e=>e.Registered),
            _=>descending?query.OrderByDescending(e=>e.Name):query.OrderBy(e=>e.Name)
        };
        var page=export ? ordered.ThenBy(e=>e.Id) : ordered.ThenBy(e=>e.Id).Skip(Math.Max(0,start)).Take(Math.Clamp(length,1,100));
        return Json(new {draw,recordsTotal=total,recordsFiltered=filtered,
            data=await page.ToArrayAsync(),
            canRemove=await HttpContext.Can("employees","Delete")});
    }

    [HttpGet("roles/data"), Permit("employees", "View")]
    public async Task<IActionResult> RoleData()
    {
        var counts=await service.ActiveEmployeeCountsByRole();
        return Json((await service.JobRoles()).Select(role=>new{role.Id,role.Name,Employees=counts.GetValueOrDefault(role.Id)}));
    }
    [HttpGet("employees"), Permit("employees", "View")]
    public async Task<IActionResult> Employees()
    {
        var (staff, roles) = await service.EmployeeDirectory();
        ViewBag.JobRoles = roles;
        ViewBag.RegisteredIds = (await accounts.Set<EmployeeDetails>().Where(d => d.ProtectedFace != null)
            .Select(d => d.EmployeeId).ToArrayAsync()).ToHashSet();
        if (roles == null)
            ViewBag.Error = "Employees are read-only until the database administrator runs attendance.sql to enable job roles.";
        return View("Employees/List", staff);
    }

    [HttpGet("employees/add"), Permit("employees", "Create")]
    public Task<IActionResult> AddEmployee() => Editor(new Employee("", "", "", "", 0, 0));

    [HttpPost("employees/{id:int}/remove"), Permit("employees", "Delete")]
    public async Task<IActionResult> RemoveEmployee(int id,int? revision)
    {
        try
        {
            if(Ajax)
            {
                var employee=await accounts.Set<Employee>().SingleOrDefaultAsync(e=>e.Id==id);
                if(employee==null)return NotFound(new {message="Employee not found."});
                if(revision!=employee.Revision)return Conflict(new {message="Employee changed. Refresh and try again."});
            }
            await service.RemoveEmployee(id, users.GetUserId(User)!);
            if(Ajax)return Json(new {message="Employee archived. Attendance history is retained."});
            TempData["Saved"] = "Employee removed from the active directory.";
        }
        catch (AttendanceError error)
        {
            if(Ajax)return BadRequest(new {message=error.Message});
            TempData["Error"] = error.Message;
        }
        return RedirectToAction(nameof(Employees));
    }

    [HttpGet("employees/{id:int}/edit"), Permit("employees", "Edit")]
    public async Task<IActionResult> EditEmployee(int id)
    {
        var roster = await service.Directory();
        var employee = roster.Employees.SingleOrDefault(e => e.Id == id);
        return employee == null ? NotFound() : await Editor(employee, roster);
    }

    private async Task<IActionResult> Editor(Employee employee, Roster? roster = null)
    {
        roster ??= await service.Directory();
        ViewBag.Offices = roster.Offices.Where(o => o.Active || o.Id == employee.OfficeId).ToArray();
        ViewBag.Shifts = roster.Shifts;
        ViewBag.Departments = await policy.Live.Where(r => r.Page == "departments").Select(r => r.Name).Distinct().OrderBy(n => n).ToArrayAsync();
        ViewBag.JobRoles = await service.JobRoles();
        ViewBag.FaceEnabled = service.FaceEnabled;
        ViewBag.Import = employee.Id == 0 && (await policy.Administrator(users.GetUserId(User)!) ||
            await policy.HasGrant(users.GetUserId(User)!, "workforce", "Import") && await policy.HasGrant(users.GetUserId(User)!, "workforce", "Create"));
        var details = employee.Id > 0 ? await service.Details(employee.Id) : null;
        ViewBag.Details = details;
        if (employee.Id > 0 && await policy.MayAdminister(users.GetUserId(User)!, "employee-roles"))
        {
            var company = await accounts.Set<EmployeeCompany>().Where(c => c.EmployeeId == employee.Id)
                .Select(c => c.Company).SingleOrDefaultAsync() ?? "WhitehatOne";
            ViewBag.AccessRoles = await policy.Live.AsNoTracking().Where(r => r.Page == "roles" && r.Company == company && !r.IsSystem)
                .OrderBy(r => r.Name).ToArrayAsync();
            ViewBag.CurrentAccessRoles = await policy.Live.Where(r => r.Page == "employee-roles" && r.EmployeeId == employee.Id)
                .Select(r => r.RoleId ?? 0).ToArrayAsync();
        }
        return View(employee.Id > 0 ? "Employees/Edit" : "Employees/Add", employee);
    }

    [HttpPost("employees/add"), Permit("employees", "Create")]
    public Task<IActionResult> CreateEmployee([FromForm] Employee input, [FromForm] EmployeeInput profile,
        [FromForm] string? initialPassword)
        => SaveEmployee(null, input, profile, initialPassword);

    [HttpPost("employees/{id:int}/edit"), Permit("employees", "Edit")]
    public Task<IActionResult> UpdateEmployee([FromRoute] int id, [FromForm] Employee input, [FromForm] EmployeeInput profile)
        => SaveEmployee(id, input, profile);

    private async Task<IActionResult> SaveEmployee(int? id, Employee input, EmployeeInput profile,
        string? initialPassword = null)
    {
        if (id is <= 0) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                await using var transaction = await accounts.Database.BeginTransactionAsync();
                if (id == null)
                {
                    var email = input.Email.Trim();
                    var account = await users.FindByEmailAsync(email);
                    if (account == null)
                    {
                        if (string.IsNullOrWhiteSpace(initialPassword))
                            throw new AttendanceError("Enter an initial password for the new employee login.");
                        var result = await users.CreateAsync(new IdentityUser { Email = email, UserName = email }, initialPassword);
                        if (!result.Succeeded)
                            throw new AttendanceError(string.Join(" ", result.Errors.Select(e => e.Description)));
                    }
                    else if (!string.IsNullOrEmpty(initialPassword))
                        throw new AttendanceError("This account already exists. Leave the initial password blank to link it.");
                }
                await service.SaveEmployee(id, input, profile);
                await transaction.CommitAsync();
                if(Ajax)return Json(new {message=id==null ? "Employee added." : "Employee updated."});
                TempData["Saved"] = id == null ? "Employee added." : "Employee updated.";
                return RedirectToAction(nameof(Employees));
            }
            catch (AttendanceError ex) { ModelState.AddModelError("", ex.Message); }
        }
        ViewBag.Submitted = profile;
        if(Ajax)return ValidationErrors();
        return await Editor(input with { Id = id ?? 0 });
    }

    [HttpPost("employees/{id:int}/reset-face"), Permit("employees", "Edit")]
    public async Task<IActionResult> ResetFace(int id, string reason, int revision)
    {
        try
        {
            await service.ResetEnrollment(id, users.GetUserId(User)!, reason, revision);
            if(Ajax)return Json(new{message="Enrollment reset approved."});
            TempData["Saved"] = "Reset approved.";
        }
        catch (AttendanceError e)
        {
            if(Ajax)return BadRequest(new{message=e.Message});
            TempData["Error"] = e.Message;
        }
        return RedirectToAction(nameof(EditEmployee), new { id });
    }

    [HttpGet("roles"), Permit("employees", "View")]
    public async Task<IActionResult> Roles()
    {
        ViewBag.Counts = await service.ActiveEmployeeCountsByRole();
        return View("Roles/List", await service.JobRoles());
    }

    [HttpGet("roles/add"), Permit("employees", "Create")]
    public IActionResult AddRole()
    {
        return View("Roles/Add", new JobRole { Name = "" });
    }

    [HttpGet("roles/{id:int}/edit"), Permit("employees", "Edit")]
    public async Task<IActionResult> EditRole(int id)
    {
        var role = await accounts.Set<JobRole>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);
        ViewBag.OriginalName = role?.Name;
        return role == null ? NotFound() : View("Roles/Edit", role);
    }

    [HttpPost("roles/add"), Permit("employees", "Create")]
    public Task<IActionResult> CreateRole([FromForm] string name) => SaveRole(null, name);

    [HttpPost("roles/{id:int}/edit"), Permit("employees", "Edit")]
    public Task<IActionResult> UpdateRole([FromRoute] int id, [FromForm] string name, [FromForm] string? originalName)
        => SaveRole(id, name, originalName);

    private async Task<IActionResult> SaveRole(int? id, string name, string? originalName = null)
    {
        if (id is <= 0) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                await service.SaveRole(id, name, originalName);
                if(Ajax)return Json(new{message=id==null ? "Job role added." : "Job role updated."});
                TempData["Saved"] = id == null ? "Role added." : "Role updated.";
                return RedirectToAction(nameof(Roles));
            }
            catch (AttendanceError ex) { ModelState.AddModelError("", ex.Message); }
        }
        ViewBag.OriginalName = originalName;
        if(Ajax)return ValidationErrors();
        return View(id.HasValue ? "Roles/Edit" : "Roles/Add", new JobRole { Id = id ?? 0, Name = name ?? "" });
    }
}
