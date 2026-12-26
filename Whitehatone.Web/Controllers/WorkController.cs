using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("work")]
public sealed class WorkController(Accounts db, TimeProvider clock) : Controller
{
    private string Actor => User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpGet]
    public IActionResult Index() => View("List");

    [HttpGet("add"), Permit("tasks", "Create")]
    public async Task<IActionResult> Add()
    {
        ViewData["Title"] = "Add task";
        ViewBag.Employees = await db.Set<Employee>().AsNoTracking().OrderBy(x => x.Name).ToArrayAsync();
        return View(new WorkTask());
    }

    [HttpGet("{id:long}/edit"), Permit("tasks", "Edit")]
    public async Task<IActionResult> Edit(long id)
    {
        var task = await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (task == null) return NotFound();
        ViewData["Title"] = "Edit task";
        ViewBag.Employees = await db.Set<Employee>().AsNoTracking().OrderBy(x => x.Name).ToArrayAsync();
        return View(task);
    }

    [HttpPost("save/{id:long}"), Permit("tasks", "Create", "Edit")]
    public async Task<IActionResult> Save(long id, [FromForm] WorkTask input)
    {
        if (!await HttpContext.Can("tasks", id == 0 ? "Create" : "Edit")) return Forbid("Web");
        // These values are server-owned on creation and are never copied from this form.
        ModelState.Remove(nameof(WorkTask.AssignedBy));
        ModelState.Remove(nameof(WorkTask.RevisionToken));
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Title) ||
            !new[] { "Low", "Normal", "High", "Urgent" }.Contains(input.Priority) ||
            input.DueDate.HasValue && input.StartDate.HasValue && input.DueDate < input.StartDate)
            return BadRequest("Check the task fields and dates.");
        if (!await db.Set<Employee>().AnyAsync(x => x.Id == input.AssignedEmployeeId)) return BadRequest("Choose an employee.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        var task = id == 0 ? new WorkTask { AssignedBy = Actor } : await db.Set<WorkTask>().FindAsync(id);
        if (task == null) return NotFound();
        if (id != 0 && task.RevisionToken != input.RevisionToken) return Conflict("Task changed. Reopen it and retry.");
        var before = id == 0 ? null : JsonSerializer.Serialize(task);
        task.Title = input.Title.Trim(); task.Description = input.Description;
        task.AssignedEmployeeId = input.AssignedEmployeeId; task.Priority = input.Priority;
        task.StartDate = input.StartDate; task.DueDate = input.DueDate; task.EstimatedHours = input.EstimatedHours;
        task.RevisionToken = Guid.NewGuid().ToString("N");
        if (id == 0) db.Add(task);
        await db.SaveChangesAsync();
        db.Add(new WorkTaskHistory { TaskId = task.Id, Actor = Actor, Operation = id == 0 ? "Created" : "Updated",
            BeforeJson = before, AfterJson = JsonSerializer.Serialize(task), AtUtc = clock.GetUtcNow() });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Ok(new { task.Id });
    }

    [HttpGet("tasks")]
    public async Task<IActionResult> Tasks(string? view = "list")
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        var admin = await HttpContext.Can("tasks", "View");
        IQueryable<WorkTask> query = db.Set<WorkTask>().AsNoTracking();
        if (!admin)
        {
            if (employee == null) return Ok(Array.Empty<WorkTask>());
            query = query.Where(t => t.AssignedEmployeeId == employee.Id);
        }
        var rows = await query.OrderByDescending(t => t.DueDate).ThenByDescending(t => t.Id).Take(500).ToArrayAsync();
        return Ok(new { view, data = rows });
    }

    [HttpPost("tasks")]
    public async Task<IActionResult> Create([FromBody] WorkTask input)
    {
        if (input.AssignedEmployeeId <= 0) return BadRequest("Choose an assigned employee.");
        if (input.DueDate.HasValue && input.StartDate.HasValue && input.DueDate < input.StartDate)
            return BadRequest("Due date cannot precede start date.");
        input.AssignedBy = Actor;
        input.RevisionToken = Guid.NewGuid().ToString("N");
        db.Add(input);
        await db.SaveChangesAsync();
        db.Add(new WorkTaskHistory
        {
            TaskId = input.Id, Actor = Actor, Operation = "Created",
            AfterJson = JsonSerializer.Serialize(input), AtUtc = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        return Ok(new { input.Id });
    }

    [HttpPost("tasks/{id:long}/status")]
    public async Task<IActionResult> Status(long id, [FromBody] WorkTaskStatusUpdate input)
    {
        var allowed = new[] { "Pending", "InProgress", "OnHold", "UnderReview", "Completed", "Rejected", "Cancelled" };
        if (!allowed.Contains(input.Status)) return BadRequest("Unsupported task status.");
        var task = await db.Set<WorkTask>().SingleOrDefaultAsync(t => t.Id == id);
        if (task == null) return NotFound();
        if (task.RevisionToken != input.RevisionToken) return Conflict("Task changed. Refresh and retry.");
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == Actor);
        var admin = await HttpContext.Can("tasks", "Edit");
        if (!admin && (employee == null || task.AssignedEmployeeId != employee.Id))
            return Forbid();
        var before = JsonSerializer.Serialize(task);
        task.Status = input.Status;
        task.Progress = input.Progress;
        task.ActualHours = input.ActualHours;
        task.RevisionToken = Guid.NewGuid().ToString("N");
        db.Add(new WorkTaskHistory
        {
            TaskId = task.Id, Actor = Actor, Operation = "StatusUpdated",
            BeforeJson = before, AfterJson = JsonSerializer.Serialize(task), AtUtc = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        return Ok(new { task.Id, task.Status, task.RevisionToken });
    }

    [HttpPost("tasks/{id:long}/comments")]
    public async Task<IActionResult> Comment(long id, [FromBody] WorkCommentInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Comment)) return BadRequest("Comment is required.");
        if (!await db.Set<WorkTask>().AnyAsync(t => t.Id == id)) return NotFound();
        db.Add(new WorkTaskComment { TaskId = id, Actor = Actor, Comment = input.Comment.Trim(), AtUtc = clock.GetUtcNow() });
        await db.SaveChangesAsync();
        return Ok(new { success = true });
    }
}

public sealed record WorkTaskStatusUpdate(string RevisionToken, string Status, decimal Progress, decimal? ActualHours);
public sealed record WorkCommentInput(string Comment);
