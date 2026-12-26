using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("enterprise")]
public sealed class EnterpriseController(Accounts db, TimeProvider clock) : Controller
{
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet("recruitment"), Permit("recruitment", "View")]
    public IActionResult Recruitment() => View("Candidates/List");

    [HttpGet("recruitment/add"), Permit("recruitment", "Create")]
    public IActionResult AddCandidate()
    {
        ViewData["Title"] = "Add candidate";
        ViewBag.SaveUrl = "/enterprise/candidates";
        return View("Candidates/Add");
    }

    [HttpGet("recruitment/{id:long}/edit"), Permit("recruitment", "Edit")]
    public async Task<IActionResult> EditCandidate(long id)
    {
        var item = await db.Set<Candidate>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        ViewData["Title"] = "Edit candidate";
        ViewBag.Record = new { item.Id, item.Name, item.Email, item.Phone };
        ViewBag.SaveUrl = $"/enterprise/candidates/{id}/edit";
        return View("Candidates/Edit");
    }

    [HttpPost("candidates/{id:long}/edit"), Permit("recruitment", "Edit")]
    public async Task<IActionResult> UpdateCandidate(long id, [FromForm] Candidate input)
    {
        if (!ModelState.IsValid) return BadRequest("Check candidate fields.");
        var item = await db.Set<Candidate>().FindAsync(id);
        if (item == null) return NotFound();
        item.Name = input.Name.Trim(); item.Email = input.Email.Trim(); item.Phone = input.Phone?.Trim();
        await db.SaveChangesAsync();
        return Ok(new { item.Id });
    }

    [HttpGet("candidates"), Permit("recruitment", "View")]
    public async Task<IActionResult> Candidates() =>
        Ok(await db.Set<Candidate>().AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(500).ToArrayAsync());

    [HttpPost("candidates"), Permit("recruitment", "Create")]
    public async Task<IActionResult> CreateCandidate([FromForm] Candidate input)
    {
        if (!ModelState.IsValid) return BadRequest("Check candidate fields.");
        input.CreatedUtc = clock.GetUtcNow();
        input.CreatedBy = Actor;
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("candidates/{id:long}/stage"), Permit("recruitment", "Edit")]
    public async Task<IActionResult> ChangeCandidateStage(long id, [FromForm] string stage)
    {
        var stages = new[] { "ApplicationReceived", "Screening", "Interview", "Selection", "Offer", "Joined", "Rejected" };
        if (!stages.Contains(stage)) return BadRequest("Unsupported candidate stage.");
        var candidate = await db.Set<Candidate>().FindAsync(id);
        if (candidate == null) return NotFound();
        candidate.Status = stage;
        await db.SaveChangesAsync();
        return Ok(new { candidate.Id, candidate.Status });
    }

    [HttpGet("hr"), Permit("hr-requests", "View")]
    public IActionResult HrOperations() => View("Requests/List");

    [HttpGet("hr/add"), Permit("hr-requests", "Create")]
    public IActionResult AddRequest()
    {
        ViewData["Title"] = "Add HR request";
        ViewBag.SaveUrl = "/enterprise/requests";
        return View("Requests/Add");
    }

    [HttpGet("hr/{id:long}/edit"), Permit("hr-requests", "Edit")]
    public async Task<IActionResult> EditRequest(long id)
    {
        var item = await db.Set<HrRequest>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        if (item.Status != "Open") return Conflict("Only open requests can be edited.");
        ViewData["Title"] = "Edit HR request";
        ViewBag.Record = item;
        ViewBag.SaveUrl = $"/enterprise/requests/{id}/edit";
        return View("Requests/Edit");
    }

    [HttpPost("requests/{id:long}/edit"), Permit("hr-requests", "Edit")]
    public async Task<IActionResult> UpdateRequest(long id, [FromForm] HrRequest input)
    {
        if (!ModelState.IsValid) return BadRequest("Check request fields.");
        var item = await db.Set<HrRequest>().FindAsync(id);
        if (item == null) return NotFound();
        if (item.Status != "Open") return Conflict("Only open requests can be edited.");
        item.Category = input.Category; item.Subject = input.Subject; item.Description = input.Description; item.Priority = input.Priority;
        await db.SaveChangesAsync();
        return Ok(new { item.Id });
    }

    [HttpGet("requests")]
    public async Task<IActionResult> Requests()
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        var admin = await HttpContext.Can("hr-requests", "View");
        var query = db.Set<HrRequest>().AsNoTracking();
        if (!admin)
        {
            if (employee == null) return Ok(Array.Empty<HrRequest>());
            query = query.Where(r => r.EmployeeId == employee.Id);
        }
        return Ok(await query.OrderByDescending(r => r.SubmittedUtc).Take(500).ToArrayAsync());
    }

    [HttpPost("requests")]
    public async Task<IActionResult> CreateRequest([FromForm] HrRequest input)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        if (employee == null) return BadRequest("No employee record is linked to this account.");
        input.EmployeeId = employee.Id;
        input.Status = "Open";
        input.SubmittedUtc = clock.GetUtcNow();
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications() =>
        Ok(await db.Set<NotificationItem>().AsNoTracking().Where(n => n.RecipientUserId == Actor)
            .OrderByDescending(n => n.CreatedUtc).Take(100).ToArrayAsync());

    [HttpPost("notifications/{id:long}/read")]
    public async Task<IActionResult> ReadNotification(long id)
    {
        var item = await db.Set<NotificationItem>().SingleOrDefaultAsync(n => n.Id == id && n.RecipientUserId == Actor);
        if (item == null) return NotFound();
        item.Read = true;
        await db.SaveChangesAsync();
        return Ok(new { item.Id, item.Read });
    }

    [HttpGet("audit")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Audit(int start = 0, int length = 25, string? search = null,
        string? module = null, string? user = null)
    {
        var query = db.Set<SecurityAuditRecord>().AsNoTracking().Where(x => x.ArchivedUtc == null);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(x => (x.Description ?? "").Contains(search) || (x.EmployeeName ?? "").Contains(search));
        if (!string.IsNullOrWhiteSpace(module)) query = query.Where(x => x.Module == module);
        if (!string.IsNullOrWhiteSpace(user)) query = query.Where(x => x.ActorUserId == user);
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(x => x.AtUtc).Skip(start).Take(Math.Clamp(length, 1, 100)).ToArrayAsync();
        return Ok(new { recordsTotal = total, data = rows });
    }
}
