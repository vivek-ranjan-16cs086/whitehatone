using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance")]
public class AttendanceController(Attendance service) : Controller
{
    private const string Admin = "SuperAdmin,HR";
    private string Account => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        try
        {
            var profile = await service.Profile(Account);
            if (!profile.FaceRequired) return RedirectToAction(nameof(Registration));
            ViewBag.FaceEnabled = service.FaceEnabled;
            ViewBag.History = await service.History(Account, service.Today.AddDays(-6), service.Today);
            return View(profile);
        }
        catch (AttendanceError e) { ViewBag.Error = e.Message; return View(); }
    }

    [HttpGet("register-face")]
    public async Task<IActionResult> Registration()
    {
        if (!await service.PendingEnrollment(Account)) return RedirectToAction(nameof(Index));
        return View();
    }

    [HttpGet("manage"), Authorize(Roles = Admin)]
    public async Task<IActionResult> Manage() => View(await service.Directory());

    [HttpGet("shifts"), Authorize(Roles = Admin)]
    public async Task<IActionResult> Shifts()
    {
        ViewData["ShiftsOnly"] = true;
        return View("Manage", await service.Directory());
    }

    [HttpGet("reports"), Authorize(Roles = Admin)]
    public async Task<IActionResult> Reports(DateOnly? from, DateOnly? to, int? employeeId)
    {
        var staff = (await service.Directory()).Employees;
        ViewBag.Staff = staff;
        ViewBag.From = (from ?? service.Today).ToString("yyyy-MM-dd");
        ViewBag.To = (to ?? service.Today).ToString("yyyy-MM-dd");
        ViewBag.Selected = employeeId;
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Check dates and employee.");
            return View(await service.Reports(from ?? service.Today, to ?? service.Today, employeeId));
        }
        catch (AttendanceError e) { ViewBag.Error = e.Message; return View(Array.Empty<DayReport>()); }
    }

    private async Task<IActionResult> Submit(Func<Task> operation, string target = nameof(Manage), string success = "Saved successfully.")
    {
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Check the required fields and number formats.");
            await operation();
            TempData["Saved"] = success;
        }
        catch (AttendanceError e) { TempData["Error"] = e.Message; }
        return RedirectToAction(target);
    }

    [HttpPost("punch")]
    public async Task<IActionResult> Punch([FromForm] PunchRequest request)
    {
        if (!Request.Form.ContainsKey("Latitude") || !Request.Form.ContainsKey("Longitude") || !Request.Form.ContainsKey("CheckIn"))
            ModelState.AddModelError("", "Missing location or action.");
        var success = request.CheckIn ? "You are clocked in." : "You are clocked out.";
        var action = request.CheckIn ? "Clock-in" : "Clock-out";
        var json = Request.Headers.Accept.ToString() == "application/json";
        var checks = new PunchChecks();
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Check the required fields and number formats.");
            var day = await service.Record(Account, request, checks);
            var punch = day.Punches.Single(p => p.RequestId == request.RequestId);
            TempData["Saved"] = $"{success} ✓ Face matched · ✓ Within office radius · ✓ Recorded at {punch.At.ToOffset(TimeSpan.FromMinutes(330)):HH:mm:ss} IST.";
            if (json)
            {
                var message = TempData["Saved"] as string;
                return Ok(new
                {
                    message, checks, day.Status, day.WorkedMinutes, day.Late,
                    nextIn = !day.Punches.Last().CheckIn,
                    requestId = Guid.NewGuid(),
                    dayNumber = day.Day.DayNumber,
                    punches = string.Join(" · ", day.Punches.Select(p =>
                        (p.CheckIn ? "In " : "Out ") + p.At.ToOffset(TimeSpan.FromMinutes(330)).ToString("HH:mm")
                        + (p.DistanceMeters < 0 ? " (manual)" : "")))
                });
            }
        }
        catch (AttendanceError e)
        {
            var message = $"{action} failed. {e.Message}";
            if (json) return BadRequest(new { message, checks });
            TempData["Error"] = message;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("enroll"), RequestSizeLimit(3100000)]
    public Task<IActionResult> Enroll([FromForm] byte[]? faceImage, [FromForm] bool consent) =>
        Submit(() => {
            EnrollmentCameraController.RequireCapture(HttpContext, "self", faceImage);
            return service.EnrollSelf(Account, faceImage, consent);
        }, nameof(Index), "Your face was registered successfully.");

    [HttpPost("office"), Authorize(Roles = Admin)]
    public Task<IActionResult> Office([FromForm] Office office) => Submit(() => service.AddOffice(office));

    [HttpPost("manual"), Authorize(Roles = Admin)]
    public Task<IActionResult> Manual(int employeeId, [Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired] bool checkIn,
        Guid requestId, string reason) => Submit(() => service.RecordManual(employeeId, checkIn, requestId, Account, reason),
            nameof(Reports), "Manual attendance recorded.");

    [HttpPost("shift"), Authorize(Roles = Admin)]
    public Task<IActionResult> Shift([FromForm] Shift shift) => Submit(() => service.AddShift(shift), nameof(Shifts));

    [HttpPost("employee"), Authorize(Roles = Admin)]
    public Task<IActionResult> Employee([FromForm] Employee employee) => Submit(() => service.AddEmployee(employee));
}
