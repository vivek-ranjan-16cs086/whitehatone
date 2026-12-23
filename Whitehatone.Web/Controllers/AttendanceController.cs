using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance")]
public class AttendanceController(Attendance service, IWebHostEnvironment environment, IConfiguration config) : Controller
{
    private const string Admin = "SuperAdmin,HR";
    private string Account => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool FaceOnlyTest => environment.IsDevelopment() && config.GetValue<bool>("Attendance:FaceOnlyTest") &&
        HttpContext.Connection.RemoteIpAddress is { } address && System.Net.IPAddress.IsLoopback(address);

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        try
        {
            var profile = await service.Profile(Account);
            if (!profile.FaceRequired) return RedirectToAction(nameof(Registration));
            ViewBag.FaceEnabled = service.FaceEnabled;
            ViewBag.FaceOnlyTest = FaceOnlyTest;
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
        var faceOnlyTest = FaceOnlyTest;
        if ((!faceOnlyTest && (!Request.Form.ContainsKey("Latitude") || !Request.Form.ContainsKey("Longitude"))) || !Request.Form.ContainsKey("CheckIn"))
            ModelState.AddModelError("", "Missing location or action.");
        var success = request.CheckIn ? "You are clocked in." : "You are clocked out.";
        var action = request.CheckIn ? "Clock-in" : "Clock-out";
        var json = Request.Headers.Accept.ToString() == "application/json";
        var checks = new PunchChecks();
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Check the required fields and number formats.");
            var day = await service.Record(Account, request, checks, faceOnlyTest);
            var punch = day.Punches.Single(p => p.RequestId == request.RequestId);
            var location = punch.DistanceMeters == Attendance.FaceOnlyTestDistance ? "GPS skipped (local test)" : "✓ Within office radius";
            TempData["Saved"] = $"{success} ✓ Face matched · {location} · ✓ Recorded at {punch.At.ToOffset(TimeSpan.FromMinutes(330)):HH:mm:ss} IST.";
            if (json)
            {
                var message = TempData["Saved"] as string;
                return Ok(new
                {
                    message, checks, day.Status, day.WorkedMinutes, day.Late,
                    recordedAt = punch.At.ToOffset(TimeSpan.FromMinutes(330)).ToString("HH:mm:ss 'IST'"),
                    nextIn = !day.Punches.Last().CheckIn,
                    requestId = Guid.NewGuid(),
                    dayNumber = day.Day.DayNumber,
                    punches = string.Join(" · ", day.Punches.Select(p =>
                        (p.CheckIn ? "In " : "Out ") + p.At.ToOffset(TimeSpan.FromMinutes(330)).ToString("HH:mm")
                        + (p.DistanceMeters == Attendance.FaceOnlyTestDistance ? " (face-only test)" : p.DistanceMeters < 0 ? " (manual)" : "")))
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

    [HttpPost("punch-camera"), RequestSizeLimit(800000)]
    public async Task<IActionResult> PunchCamera([FromForm] byte[]? frame)
    {
        if (frame == null || frame.Length > 524288 || !service.FaceEnabled)
            return BadRequest(new { message = "Live camera verification is unavailable." });

        var inFrame = false;
        try
        {
            await service.VerifyPunchPreview(Account, frame, (yaw, width, x, y) =>
            {
                inFrame = Math.Abs(x - .5) <= .20 && Math.Abs(y - .5) <= .25;
                if (!inFrame) throw new AttendanceError("Move your face into the center of the guide.");
                if (Math.Abs(yaw) > .18) throw new AttendanceError("Look straight at the camera.");
            });
            return Ok(new { inFrame, ready = true, liveness = true, face = true, message = "Live face matched. Recording attendance." });
        }
        catch (FaceLivenessError) { return Ok(new { inFrame, ready = false, liveness = false, message = "Live check pending. Face a light source and hold still." }); }
        catch (FaceMismatchError) { return Ok(new { inFrame, ready = false, liveness = true, face = false, message = "Face does not match the registered face. Look straight at the camera." }); }
        catch (AttendanceError e) { return Ok(new { inFrame, ready = false, message = e.Message }); }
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
