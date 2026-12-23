using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

public sealed class ActivityQuery : IValidatableObject
{
    [Range(0, int.MaxValue)] public int Draw { get; set; }
    [Range(0, int.MaxValue)] public int Start { get; set; }
    [AllowedValues(5, 10, 25, 50, 100, 500, 1000, 1500)] public int Size { get; set; } = 10;
    [MaxLength(150)] public string? Search { get; set; }
    [MaxLength(50)] public string? Type { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    [AllowedValues("action", "browser", "platform", "address", "time")]
    public string Sort { get; set; } = "time";
    [AllowedValues("asc", "desc")] public string Direction { get; set; } = "desc";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (From >= To) yield return new ValidationResult("Invalid date range.");
    }
}

[Authorize(AuthenticationSchemes = "Web", Roles = "SuperAdmin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("dashboard/activity")]
public class ActivityController(ActivityHistory history) : Controller
{
    private static readonly string[] Labels = ["Activity", "Browser", "Platform", "IP Address", "Date and time (UTC)"];
    private static string[] Fields(WebActivity row) =>
        [row.Action, row.Browser, row.Platform, row.Address, row.Time.ToString("O")];

    private IEnumerable<WebActivity> Query(ActivityQuery q, out int total)
    {
        var snapshot = history.For(User.FindFirstValue(ClaimTypes.NameIdentifier)!, int.MaxValue);
        total = snapshot.Length;
        IEnumerable<WebActivity> rows = snapshot;
        if (q.From is {} from) rows = rows.Where(r => r.Time >= from);
        if (q.To is {} to) rows = rows.Where(r => r.Time < to);
        if (q.Type != null) rows = rows.Where(r => r.Action == q.Type);
        if (q.Search?.Trim() is { Length: > 0 } term)
            rows = rows.Where(r => Fields(r).Any(f => f.Contains(term, StringComparison.OrdinalIgnoreCase)));

        if (q.Sort == "time")
            return q.Direction == "asc" ? rows.OrderBy(r => r.Time) : rows.OrderByDescending(r => r.Time);
        Func<WebActivity,string> key = q.Sort switch
        {
            "action" => r => r.Action, "browser" => r => r.Browser,
            "platform" => r => r.Platform, _ => r => r.Address
        };
        return (q.Direction == "asc" ? rows.OrderBy(key) : rows.OrderByDescending(key))
            .ThenByDescending(r => r.Time);
    }

    [HttpGet("list")]
    public IActionResult List([FromQuery] ActivityQuery query)
    {
        if (!ModelState.IsValid) return BadRequest();
        var rows = Query(query, out var total).ToArray();
        return Json(new { query.Draw, recordsTotal = total, recordsFiltered = rows.Length,
            data = rows.Skip(query.Start).Take(query.Size) });
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] ActivityQuery query, [FromQuery] string columns = "01234",
        [FromQuery] bool copy = false)
    {
        if (!ModelState.IsValid || string.IsNullOrEmpty(columns) || columns.Length > Labels.Length ||
            columns.Any(c => c < '0' || c > '4')) return BadRequest();
        var indexes = columns.Distinct().Select(c => c - '0').ToArray();
        var rows = Query(query, out _);
        Response.ContentType = copy ? "text/plain; charset=utf-8" : "text/csv; charset=utf-8";
        if (!copy) Response.Headers.ContentDisposition = "attachment; filename=whitehatone-activity.csv";
        await using var writer = new StreamWriter(Response.Body, new UTF8Encoding(false), 16384, leaveOpen: true);
        string Line(string[] values) => string.Join(copy ? "\t" : ",", indexes.Select(i =>
            copy ? values[i] : "\"" + values[i].Replace("\"", "\"\"") + "\""));
        await writer.WriteLineAsync(Line(Labels));
        foreach (var row in rows)
        {
            if (HttpContext.RequestAborted.IsCancellationRequested) break;
            await writer.WriteLineAsync(Line(Fields(row)));
        }
        return new EmptyResult();
    }
}
