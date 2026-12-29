using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("attendance/admin")]
public sealed class AttendanceManagementController(Accounts db, TimeProvider clock) : Controller
{
    [HttpGet("management"), Permit("attendance", "View")]
    public IActionResult Management() => View("Requests/List");

    [HttpGet("management/add"), Permit("attendance", "Create")]
    public IActionResult AddRequest()
    {
        ViewData["Title"] = "Add attendance request";
        ViewBag.SaveUrl = "/attendance/admin/requests";
        return View("Requests/Add");
    }

    [HttpGet("management/{id:int}/edit"), Permit("attendance", "Edit")]
    public async Task<IActionResult> EditRequest(int id)
    {
        var item = await db.Set<AttendanceRequest>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        if (item.Status != "Pending") return Conflict("Reviewed requests cannot be edited.");
        ViewData["Title"] = "Edit attendance request";
        ViewBag.Record = item;
        ViewBag.SaveUrl = $"/attendance/admin/requests/{id}/edit";
        return View("Requests/Edit");
    }

    [HttpPost("requests/{id:int}/edit"), Permit("attendance", "Edit")]
    public async Task<IActionResult> UpdateRequest(int id, [FromForm] AttendanceRequest input)
    {
        ModelState.Remove(nameof(AttendanceRequest.SubmittedBy));
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Reason) ||
            !new[] { "MissedPunch", "Regularisation", "WorkFromHome" }.Contains(input.Type))
            return BadRequest("Check request fields.");
        var item = await db.Set<AttendanceRequest>().FindAsync(id);
        if (item == null) return NotFound();
        if (item.Status != "Pending") return Conflict("Reviewed requests cannot be edited.");
        item.Type = input.Type; item.RequestDate = input.RequestDate; item.Reason = input.Reason;
        await db.SaveChangesAsync();
        return Ok(new { item.Id });
    }

    [HttpGet("requests"), Permit("attendance", "View")]
    public async Task<IActionResult> Requests()
    {
        var rows = await (from request in db.Set<AttendanceRequest>()
                          join employee in db.Set<Employee>() on request.EmployeeId equals employee.Id
                          orderby request.SubmittedUtc descending
                          select new
                          {
                              request.Id, request.EmployeeId, EmployeeName = employee.Name, request.Type,
                              request.RequestDate, request.RequestedPunchAt, request.Reason, request.Status,
                              request.SubmittedUtc, request.ReviewedBy, request.ReviewedUtc
                          }).Take(500).ToArrayAsync();
        return Ok(rows);
    }

    [HttpPost("requests"), Permit("attendance", "Create")]
    public async Task<IActionResult> SubmitRequest([FromForm] AttendanceRequest input)
    {
        if (!new[] { "MissedPunch", "Regularisation", "WorkFromHome" }.Contains(input.Type))
            return BadRequest("Unsupported attendance request type.");
        var account = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == account);
        if (employee == null) return BadRequest("No employee record is linked to this account.");
        input.EmployeeId = employee.Id;
        input.SubmittedBy = account;
        input.SubmittedUtc = clock.GetUtcNow();
        input.Status = "Pending";
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("requests/{id:int}/decision"), Permit("attendance", "Approve")]
    public async Task<IActionResult> DecideRequest(int id, [FromForm] string decision, [FromForm] string? note)
    {
        if (decision is not ("Approved" or "Rejected")) return BadRequest("Decision must be Approved or Rejected.");
        var request = await db.Set<AttendanceRequest>().FindAsync(id);
        if (request == null) return NotFound();
        if (request.Status != "Pending") return Conflict("Request has already been reviewed.");
        request.Status = decision;
        request.ReviewedBy = User.FindFirstValue(ClaimTypes.NameIdentifier);
        request.ReviewedUtc = clock.GetUtcNow();
        await db.SaveChangesAsync();
        return Ok(new { request.Id, request.Status });
    }

    /// <summary>A clock-in or clock-out whose time or location did not match.</summary>
    [HttpPost("punches/{id:int}/decision"), Permit("attendance", "Approve")]
    public async Task<IActionResult> DecidePunch(int id, [FromForm] string decision, [FromServices] Attendance attendance)
    {
        try { await attendance.DecidePunch(id, decision, User.FindFirstValue(ClaimTypes.NameIdentifier)!, User.IsInRole("SuperAdmin")); }
        catch (AttendanceError e) { return BadRequest(e.Message); }
        return Ok(new { id, Status = decision });
    }

    [HttpPost("corrections"), Permit("attendance", "Create")]
    public async Task<IActionResult> RequestCorrection([FromForm] int punchId, [FromForm] DateTimeOffset correctedAt,
        [FromForm] bool correctedCheckIn, [FromForm] string reason)
    {
        var punch = await db.Set<Punch>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == punchId);
        if (punch == null) return NotFound();
        if (string.IsNullOrWhiteSpace(reason)) return BadRequest("A reason is required.");
        db.Add(new AttendanceCorrection
        {
            PunchId = punchId,
            OriginalAt = punch.At,
            CorrectedAt = correctedAt,
            OriginalCheckIn = punch.CheckIn,
            CorrectedCheckIn = correctedCheckIn,
            Reason = reason.Trim(),
            RequestedBy = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
            Status = "Pending",
            RequestedUtc = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        return Ok(new { success = true });
    }

    [HttpPost("corrections/{id:int}/decision"), Permit("attendance", "Approve")]
    public async Task<IActionResult> DecideCorrection(int id, [FromForm] string decision)
    {
        if (decision is not ("Approved" or "Rejected")) return BadRequest("Decision must be Approved or Rejected.");
        var correction = await db.Set<AttendanceCorrection>().FindAsync(id);
        if (correction == null) return NotFound();
        if (correction.Status != "Pending") return Conflict("Correction has already been reviewed.");
        correction.Status = decision;
        correction.ApproverId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        correction.ApprovedUtc = clock.GetUtcNow();
        await db.SaveChangesAsync();
        return Ok(new { correction.Id, correction.Status });
    }

    [HttpGet("statuses"), Permit("attendance", "View")]
    public async Task<IActionResult> Statuses() =>
        Ok(await db.Set<AttendanceStatus>().AsNoTracking().OrderBy(s => s.Name).ToArrayAsync());
}
