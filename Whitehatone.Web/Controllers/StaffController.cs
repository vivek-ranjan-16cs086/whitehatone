using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web", Roles = "SuperAdmin,HR")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance")]
public class StaffController(Attendance service, Accounts accounts, UserManager<IdentityUser> users) : Controller
{
    [HttpGet("employees")]
    public async Task<IActionResult> Employees()
    {
        var (staff, roles) = await service.EmployeeDirectory();
        ViewBag.JobRoles = roles;
        ViewBag.RegisteredIds = (await accounts.Set<EmployeeDetails>().Where(d => d.ProtectedFace != null)
            .Select(d => d.EmployeeId).ToArrayAsync()).ToHashSet();
        if (roles == null)
            ViewBag.Error = "Employees are read-only until the database administrator runs attendance.sql to enable job roles.";
        return View(staff);
    }

    [HttpGet("employees/add")]
    public Task<IActionResult> AddEmployee() => Editor(new Employee("", "", "", "", 0, 0));

    [HttpPost("employees/{id:int}/remove"), Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> RemoveEmployee(int id)
    {
        try
        {
            await service.RemoveEmployee(id, users.GetUserId(User)!);
            TempData["Saved"] = "Employee removed from the active directory.";
        }
        catch (AttendanceError error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Employees));
    }

    [HttpGet("employees/{id:int}/edit")]
    public async Task<IActionResult> EditEmployee(int id)
    {
        var roster = await service.Directory();
        var employee = roster.Employees.SingleOrDefault(e => e.Id == id);
        return employee == null ? NotFound() : await Editor(employee, roster);
    }

    private async Task<IActionResult> Editor(Employee employee, Roster? roster = null)
    {
        roster ??= await service.Directory();
        ViewBag.Offices = roster.Offices;
        ViewBag.Shifts = roster.Shifts;
        ViewBag.JobRoles = await service.JobRoles();
        ViewBag.FaceEnabled = service.FaceEnabled;
        var details = employee.Id > 0 ? await service.Details(employee.Id) : null;
        ViewBag.Details = details;
        return View("EmployeeForm", employee);
    }

    [HttpPost("employees/add")]
    public Task<IActionResult> CreateEmployee([FromForm] Employee input, [FromForm] EmployeeInput profile,
        [FromForm] string? initialPassword)
        => SaveEmployee(null, input, profile, initialPassword);

    [HttpPost("employees/{id:int}/edit")]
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
                TempData["Saved"] = id == null ? "Employee added." : "Employee updated.";
                return RedirectToAction(nameof(Employees));
            }
            catch (AttendanceError ex) { ModelState.AddModelError("", ex.Message); }
        }
        ViewBag.Submitted = profile;
        return await Editor(input with { Id = id ?? 0 });
    }

    [HttpPost("employees/{id:int}/reset-face")]
    public async Task<IActionResult> ResetFace(int id, string reason, int revision)
    {
        try { await service.ResetEnrollment(id, users.GetUserId(User)!, reason, revision); TempData["Saved"] = "Reset approved."; }
        catch (AttendanceError e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(EditEmployee), new { id });
    }

    [HttpGet("roles")]
    public async Task<IActionResult> Roles()
    {
        ViewBag.Counts = await service.ActiveEmployeeCountsByRole();
        return View(await service.JobRoles());
    }

    [HttpGet("roles/add")]
    public IActionResult AddRole() => View("RoleForm", new JobRole { Name = "" });

    [HttpGet("roles/{id:int}/edit")]
    public async Task<IActionResult> EditRole(int id)
    {
        var role = await accounts.Set<JobRole>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);
        ViewBag.OriginalName = role?.Name;
        return role == null ? NotFound() : View("RoleForm", role);
    }

    [HttpPost("roles/add")]
    public Task<IActionResult> CreateRole([FromForm] string name) => SaveRole(null, name);

    [HttpPost("roles/{id:int}/edit")]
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
                TempData["Saved"] = id == null ? "Role added." : "Role updated.";
                return RedirectToAction(nameof(Roles));
            }
            catch (AttendanceError ex) { ModelState.AddModelError("", ex.Message); }
        }
        ViewBag.OriginalName = originalName;
        return View("RoleForm", new JobRole { Id = id ?? 0, Name = name ?? "" });
    }
}
