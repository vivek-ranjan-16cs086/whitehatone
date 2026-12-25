using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("enterprise")]
public sealed class EnterpriseController(Accounts db, TimeProvider clock) : Controller
{
    private const string Admin = "SuperAdmin,HR";
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet("recruitment"), Authorize(Roles = Admin)]
    public IActionResult Recruitment() => View();

    [HttpGet("candidates"), Authorize(Roles = Admin)]
    public async Task<IActionResult> Candidates() =>
        Ok(await db.Set<Candidate>().AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(500).ToArrayAsync());

    [HttpPost("candidates"), Authorize(Roles = Admin)]
    public async Task<IActionResult> CreateCandidate([FromForm] Candidate input)
    {
        if (!ModelState.IsValid) return BadRequest("Check candidate fields.");
        input.CreatedUtc = clock.GetUtcNow();
        input.CreatedBy = Actor;
        db.Add(input);
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("candidates/{id:long}/stage"), Authorize(Roles = Admin)]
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

    [HttpGet("hr"), Authorize(Roles = Admin)]
    public IActionResult HrOperations() => View();

    [HttpGet("requests")]
    public async Task<IActionResult> Requests()
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        var admin = User.IsInRole("SuperAdmin") || User.IsInRole("HR");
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
