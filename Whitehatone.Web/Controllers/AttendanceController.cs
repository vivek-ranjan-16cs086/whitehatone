using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance")]
public class AttendanceController(Attendance service, IWebHostEnvironment environment, IConfiguration config) : Controller
{
    private string Account => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool FaceOnlyTest => environment.IsDevelopment() && config.GetValue<bool>("Attendance:FaceOnlyTest") &&
        HttpContext.Connection.RemoteIpAddress is { } address && System.Net.IPAddress.IsLoopback(address);

    [HttpGet]
    public async Task<IActionResult> Index(string? month = null)
    {
        if (!string.IsNullOrEmpty(month)) return RedirectToAction(nameof(History), new { month });
        if (await HttpContext.Owns("own-attendance")) return await EmployeePage(nameof(Capture));
        TempData.Keep();
        // Recording attendance is switched off for this role: open the first page it does have.
        if ((await HttpContext.Dashboard()).Any) return LocalRedirect("/dashboard");
        foreach (var (page, url) in new[] { ("own-history", "/attendance/history"), ("own-shift", "/attendance/my-shift"), ("own-leave", "/leave/my"),
            ("own-payslips", "/salary/my"), ("own-profile", "/account/profile") })
            if (await HttpContext.Owns(page)) return LocalRedirect(url);
        return LocalRedirect("/account/password");
    }

    [HttpGet("punch"), OwnPage("own-attendance")]
    public Task<IActionResult> Capture() => EmployeePage(nameof(Capture));

    [HttpGet("my-shift"), OwnPage("own-shift")]
    public Task<IActionResult> MyShift() => EmployeePage(nameof(MyShift));

    [HttpGet("history"), OwnPage("own-history")]
    public Task<IActionResult> History(string? month = null) => EmployeePage(nameof(History), month);

    private async Task<IActionResult> EmployeePage(string view, string? month = null)
    {
        try
        {
            var profile = await service.Profile(Account);
            if (!profile.FaceRequired) return RedirectToAction(nameof(Registration));
            ViewBag.FaceEnabled = service.FaceEnabled;
            ViewBag.FaceOnlyTest = FaceOnlyTest;
            if (view == nameof(Capture))
            {
                var weekStart = profile.Today.Day.AddDays(-(((int)profile.Today.Day.DayOfWeek + 6) % 7));
                ViewBag.WeekHistory = await service.History(Account, weekStart, profile.Today.Day);
                ViewBag.WeekAttendanceStart = await service.AttendanceStartDate(profile.Employee.Id);
            }
            if (view != nameof(History)) return View(view, profile);
            var today = profile.Today.Day;
            var currentMonth = new DateOnly(today.Year, today.Month, 1);
            var selectedMonth = DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var requested) && requested <= currentMonth
                ? requested : currentMonth;
            var monthEnd = selectedMonth.AddDays(DateTime.DaysInMonth(selectedMonth.Year, selectedMonth.Month) - 1);
            var reportEnd = monthEnd < today ? monthEnd : today;
            var attendanceStart = await service.AttendanceStartDate(profile.Employee.Id);
            ViewBag.History = new AttendanceHistoryView(await service.History(Account, selectedMonth, reportEnd), today, selectedMonth, attendanceStart);
            return View(view, profile);
        }
        catch (AttendanceError e) { ViewBag.Error = e.Message; return View(view); }
    }

    [HttpGet("register-face")]
    public async Task<IActionResult> Registration()
    {
        if (!await service.PendingEnrollment(Account)) return RedirectToAction(nameof(Index));
        return View();
    }

    [HttpGet("manage"), Permit("attendance-setup", "View")]
    public async Task<IActionResult> Manage() => View("Offices/List", await service.Directory());

    [HttpGet("setup-data/{kind}"), Permit("attendance-setup", "View")]
    public async Task<IActionResult> SetupData(string kind)
    {
        var roster=await service.Directory();
        return kind switch {
            "offices"=>Json(roster.Offices),
            "shifts"=>Json(roster.Shifts),
            _=>NotFound()
        };
    }

    [HttpGet("shifts"), Permit("attendance-setup", "View")]
    public async Task<IActionResult> Shifts()
    {
        ViewData["ShiftsOnly"] = true;
        return View("Shifts/List", await service.Directory());
    }

    [HttpGet("reports"), Permit("attendance", "View")]
    public async Task<IActionResult> Reports(DateOnly? from, DateOnly? to, int? employeeId, string? layout = null)
    {
        var staff = (await service.Directory()).Employees;
        ViewBag.Staff = staff;
        ViewBag.From = (from ?? service.Today).ToString("yyyy-MM-dd");
        ViewBag.To = (to ?? service.Today).ToString("yyyy-MM-dd");
        ViewBag.Selected = employeeId;
        ViewBag.AdminTimecards = true;
        ViewBag.ReportCards = (from ?? service.Today) == (to ?? service.Today) && layout != "table";
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Check dates and employee.");
            return View(await service.Reports(from ?? service.Today, to ?? service.Today, employeeId));
        }
        catch (AttendanceError e) { ViewBag.Error = e.Message; return View(Array.Empty<DayReport>()); }
    }

    [HttpGet("calendar"), Permit("attendance", "View")]
    public async Task<IActionResult> Calendar(int? employeeId, string? month = null, string? layout = null)
    {
        if (!ModelState.IsValid) return BadRequest();
        var staff = (await service.Directory()).Employees;
        var employee = employeeId.HasValue ? staff.SingleOrDefault(e => e.Id == employeeId) : staff.FirstOrDefault();
        if (employeeId.HasValue && employee == null) return NotFound();
        var today = service.Today;
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var selectedMonth = DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var requested) && requested <= currentMonth ? requested : currentMonth;
        var monthEnd = selectedMonth.AddDays(DateTime.DaysInMonth(selectedMonth.Year, selectedMonth.Month) - 1);
        var days = employee == null ? [] : await service.Reports(selectedMonth, monthEnd < today ? monthEnd : today, employee.Id);
        var start = employee == null ? today : await service.AttendanceStartDate(employee.Id);
        return View(new AdminAttendanceCalendar(staff, employee, selectedMonth, today, start, days, layout == "list"));
    }

    [HttpGet("timecard"), Permit("attendance", "View")]
    public async Task<IActionResult> Timecard(int employeeId, DateOnly? day, [FromServices] Accounts accounts)
    {
        var date = day ?? service.Today;
        if (!ModelState.IsValid || date > service.Today) return BadRequest();
        var roster = await service.Directory();
        var employee = roster.Employees.SingleOrDefault(e => e.Id == employeeId);
        if (employee == null) return NotFound();
        var report = (await service.Reports(date, date, employee.Id)).Single();
        var shift = roster.Shifts.Single(s => s.Id == (report.Punches.FirstOrDefault()?.ShiftId ?? employee.ShiftId));
        var office = roster.Offices.Single(o => o.Id == (report.Punches.FirstOrDefault()?.OfficeId ?? employee.OfficeId));
        var display = AttendanceDayDisplay.From(report, service.Today, await service.AttendanceStartDate(employee.Id));
        var details = await service.Details(employee.Id);
        var photo = (await AccountDisplay.Load(accounts, employee.UserId)).Photo;
        var entries = await service.ManualEntries(employee.Id, date);
        var approverIds = entries.Select(entry => entry.ApprovedBy).Distinct().ToArray();
        var approvers = approverIds.Length == 0 ? new Dictionary<string, string>() : await accounts.Users.AsNoTracking()
            .Where(user => approverIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.Email ?? user.Id);
        return View(new AdminTimecard(employee, details?.Code, photo, shift, office, report, display, service.Today, entries, approvers));
    }

    [HttpGet("manual"), Permit("attendance", "Create")]
    public async Task<IActionResult> ManualAttendance(int? employeeId)
    {
        var (roster, _) = await service.EmployeeDirectory();
        var today = service.Today;
        var employee = roster.Employees.SingleOrDefault(e => e.Id == employeeId);
        if (employee == null)
            return View(new ManualAttendanceView(roster.Employees, null, null, today, true, false));

        var day = (await service.Reports(today, today, employee.Id)).Single();
        var nextIn = day.Punches.LastOrDefault()?.CheckIn != true;
        var shift = roster.Shifts.Single(s => s.Id == employee.ShiftId);
        var canRecord = !nextIn || day.Punches.Length == 0 || shift.MultiplePunches;
        return View(new ManualAttendanceView(roster.Employees, employee, day, today, nextIn, canRecord));
    }

    private async Task<IActionResult> Submit(Func<Task> operation, string target = nameof(Manage), string success = "Saved successfully.")
    {
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Check the required fields and number formats.");
            await operation();
            if(Request.Headers["X-Requested-With"]=="XMLHttpRequest") return Json(new{message=success});
            TempData["Saved"] = success;
        }
        catch (AttendanceError e)
        {
            if(Request.Headers["X-Requested-With"]=="XMLHttpRequest")return BadRequest(new{message=e.Message});
            TempData["Error"] = e.Message;
        }
        return RedirectToAction(target);
    }

    [HttpPost("punch"), OwnPage("own-attendance")]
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
                var display = AttendanceDayDisplay.From(day, service.Today);
                return Ok(new
                {
                    message, checks, day.Status, day.WorkedMinutes, day.Late,
                    recordedAt = punch.At.ToOffset(TimeSpan.FromMinutes(330)).ToString("HH:mm:ss 'IST'"),
                    nextIn = !day.Punches.Last().CheckIn,
                    requestId = Guid.NewGuid(),
                    dayNumber = day.Day.DayNumber,
                    attendanceCategory = display.Category,
                    attendanceLabel = display.Label,
                    punches = string.Join(" · ", day.Punches.Select(p =>
                        (p.CheckIn ? "In " : "Out ") + p.At.ToOffset(TimeSpan.FromMinutes(330)).ToString("HH:mm")
                        + (p.DistanceMeters == Attendance.FaceOnlyTestDistance ? " (face-only test)" : p.DistanceMeters < 0 ? " (manual)" : "")))
                });
            }
        }
        catch (FaceRetryCooldownError e)
        {
            if (json) return Cooldown(e);
            TempData["Error"] = e.Message;
        }
        catch (AttendanceError e)
        {
            var message = $"{action} failed. {e.Message}";
            if (json) return BadRequest(new { message, checks });
            TempData["Error"] = message;
        }
        return RedirectToAction(nameof(Capture));
    }

    [HttpPost("punch-time"), OwnPage("own-attendance")]
    public async Task<IActionResult> PunchTime([FromForm] Guid requestId, [FromForm] bool checkIn)
    {
        if (!ModelState.IsValid || !Request.Form.ContainsKey("CheckIn")) return BadRequest(new { message = "Invalid attendance action." });
        try { await service.CheckPunchTime(Account, requestId, checkIn, FaceOnlyTest); return Ok(new { passed = true }); }
        catch (AttendanceError e) { return BadRequest(new { message = e.Message }); }
    }

    [HttpPost("punch-location"), OwnPage("own-attendance")]
    public async Task<IActionResult> PunchLocation([FromForm] double latitude, [FromForm] double longitude)
    {
        if (!ModelState.IsValid || (!FaceOnlyTest && (!Request.Form.ContainsKey("Latitude") || !Request.Form.ContainsKey("Longitude"))))
            return BadRequest(new { message = "Invalid attendance location." });
        try { await service.CheckPunchLocation(Account, latitude, longitude, FaceOnlyTest); return Ok(new { passed = true }); }
        catch (AttendanceError e) { return BadRequest(new { message = e.Message }); }
    }

    [HttpPost("punch-camera"), RequestSizeLimit(800000), OwnPage("own-attendance")]
    public async Task<IActionResult> PunchCamera([FromForm] byte[]? frame, [FromForm] Guid requestId,
        [FromForm] bool checkIn, [FromForm] string? ticket)
    {
        if (!ModelState.IsValid || frame == null || !Request.Form.ContainsKey("checkIn") || !service.FaceEnabled)
            return BadRequest(new { message = "Live camera verification is unavailable." });
        try
        {
            return Ok(await service.CheckPunchCamera(Account, new(requestId, checkIn, frame, ticket)));
        }
        catch (FaceRetryCooldownError e) { return Cooldown(e); }
        catch (AttendanceError e) { return BadRequest(new { message = e.Message }); }
    }

    [HttpGet("punch-photo/{punchId:int}")]
    [IgnoreAntiforgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PunchPhoto(int punchId)
    {
        var (photo, _, userId) = await service.PunchPhoto(punchId);
        if (photo == null) return NotFound();
        if (!string.Equals(userId, Account, StringComparison.Ordinal) && !await HttpContext.Can("attendance", "View"))
            return Forbid();
        return File(photo, "image/jpeg");
    }

    private IActionResult Cooldown(FaceRetryCooldownError error)
    {
        Response.Headers["Retry-After"] = error.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return StatusCode(StatusCodes.Status429TooManyRequests, new { message = error.Message, error.RetryAfterSeconds });
    }

    [HttpPost("enroll"), RequestSizeLimit(3100000)]
    public Task<IActionResult> Enroll([FromForm] byte[]? faceImage, [FromForm] bool consent) =>
        Submit(() => {
            EnrollmentCameraController.RequireCapture(HttpContext, "self", faceImage);
            return service.EnrollSelf(Account, faceImage, consent);
        }, nameof(Index), "Your face was registered successfully.");

    [HttpPost("office"), Permit("attendance-setup", "Create")]
    public Task<IActionResult> Office([FromForm] Office office) => Submit(() => office.HasAddress ? service.AddOffice(office)
        : throw new AttendanceError("Enter the address, city and state of the company."));

    [HttpPost("manual"), Permit("attendance", "Create")]
    public async Task<IActionResult> Manual(int employeeId, [Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired] bool checkIn,
        Guid requestId, string reason, TimeOnly? time)
    {
        try
        {
            if (!ModelState.IsValid) throw new AttendanceError("Select an employee, enter a reason and check the time.");
            await service.RecordManual(employeeId, checkIn, requestId, Account, reason, time);
            TempData["Saved"] = checkIn ? "Manual clock-in recorded successfully." : "Manual clock-out recorded successfully.";
        }
        catch (AttendanceError error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(ManualAttendance), new { employeeId });
    }

    [HttpPost("shift"), Permit("attendance-setup", "Create")]
    public Task<IActionResult> Shift([FromForm] Shift shift) => Submit(() => service.AddShift(shift), nameof(Shifts));

    [HttpPost("employee"), Permit("employees", "Create")]
    public Task<IActionResult> Employee([FromForm] Employee employee) => Submit(() => service.AddEmployee(employee));
}
