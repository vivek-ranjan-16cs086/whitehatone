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
    [HttpGet("employees/compare-faces")]
    public IActionResult CompareFaces() => View();

    [HttpPost("employees/compare-faces")]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> CompareFaces([FromServices] IFaceVerifier verifier,
        IFormFile? referencePhoto, IFormFile? comparisonPhoto)
    {
        if (verifier is not LocalFaceVerifier local || !local.Enabled)
            ModelState.AddModelError("", "Enable the local Windows face matcher to run this test.");
        else if (referencePhoto?.Length is not (> 0 and <= 2097152) ||
                 comparisonPhoto?.Length is not (> 0 and <= 2097152))
            ModelState.AddModelError("", "Choose two photos, each up to 2 MB.");
        else
        {
            try
            {
                using var reference = new MemoryStream();
                using var comparison = new MemoryStream();
                await referencePhoto.CopyToAsync(reference);
                await comparisonPhoto.CopyToAsync(comparison);
                var scope = Guid.NewGuid().ToString();
                var template = await local.Enroll(scope, reference.ToArray());
                await local.ComparePortraits(scope, template, comparison.ToArray());
                ViewBag.Result = "Face match passed.";
            }
            catch (FaceMismatchError) { ViewBag.Result = "The two faces did not match."; }
            catch (AttendanceError error) { ModelState.AddModelError("", error.Message); }
        }
        return View();
    }

    [HttpGet("employees")]
    public async Task<IActionResult> Employees()
    {
        var (staff, roles) = await service.EmployeeDirectory();
        ViewBag.JobRoles = roles;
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
    public Task<IActionResult> CreateEmployee([FromForm] Employee input, [FromForm] EmployeeInput profile, IFormFile? photo,
        [FromForm] string? initialPassword)
        => SaveEmployee(null, input, profile, photo, initialPassword);

    [HttpPost("employees/{id:int}/edit")]
    public Task<IActionResult> UpdateEmployee([FromRoute] int id, [FromForm] Employee input, [FromForm] EmployeeInput profile, IFormFile? photo)
        => SaveEmployee(id, input, profile, photo);

    private async Task<IActionResult> SaveEmployee(int? id, Employee input, EmployeeInput profile, IFormFile? photo,
        string? initialPassword = null)
    {
        if (id is <= 0) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                if (photo?.Length > 2097152) throw new AttendanceError("Choose a photo up to 2 MB.");
                using var buffer = new MemoryStream();
                if (photo != null)
                {
                    await photo.CopyToAsync(buffer);
                    EnrollmentCameraController.RequireCapture(HttpContext, input.Email.Trim().ToUpperInvariant(), buffer.ToArray());
                }
                await using var transaction = await accounts.Database.BeginTransactionAsync();
                if (id == null && User.IsInRole("SuperAdmin"))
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
                await service.SaveEmployee(id, input, profile, photo == null ? null : buffer.ToArray(),
                    User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value);
                await transaction.CommitAsync();
                TempData["Saved"] = id == null ? "Employee added." : "Employee updated.";
                return RedirectToAction(nameof(Employees));
            }
            catch (AttendanceError ex) { ModelState.AddModelError("", ex.Message); }
        }
        ViewBag.Submitted = profile;
        return await Editor(input with { Id = id ?? 0 });
    }

    [HttpGet("roles")]
    public async Task<IActionResult> Roles()
    {
        ViewBag.Counts = (await service.Directory()).Employees.Where(e => e.JobRoleId != null)
            .GroupBy(e => e.JobRoleId!.Value).ToDictionary(g => g.Key, g => g.Count());
        return View(await service.JobRoles());
    }

    [HttpGet("roles/add")]
    public IActionResult AddRole() => View("RoleForm", new JobRole { Name = "" });

    [HttpGet("roles/{id:int}/edit")]
    public async Task<IActionResult> EditRole(int id)
    {
        var role = (await service.JobRoles()).SingleOrDefault(r => r.Id == id);
        return role == null ? NotFound() : View("RoleForm", role);
    }

    [HttpPost("roles/add")]
    public Task<IActionResult> CreateRole([FromForm] string name) => SaveRole(null, name);

    [HttpPost("roles/{id:int}/edit")]
    public Task<IActionResult> UpdateRole([FromRoute] int id, [FromForm] string name) => SaveRole(id, name);

    private async Task<IActionResult> SaveRole(int? id, string name)
    {
        if (id is <= 0) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                await service.SaveRole(id, name);
                TempData["Saved"] = id == null ? "Role added." : "Role updated.";
                return RedirectToAction(nameof(Roles));
            }
            catch (AttendanceError ex) { ModelState.AddModelError("", ex.Message); }
        }
        return View("RoleForm", new JobRole { Id = id ?? 0, Name = name ?? "" });
    }
}
