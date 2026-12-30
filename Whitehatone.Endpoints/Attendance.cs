using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;


namespace Whitehatone.Endpoints;

public sealed record Office(string Name, double Latitude, double Longitude, int RadiusMeters)
{
    public int Id { get; init; }
    [MaxLength(300)] public string? Address { get; init; }
    [MaxLength(100)] public string? City { get; init; }
    [MaxLength(100)] public string? State { get; init; }
    [MaxLength(12)] public string? PostalCode { get; init; }
    /// <summary>An inactive company keeps its people and their attendance, but nobody new can be assigned to it.</summary>
    public bool Active { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasAddress =>
        !string.IsNullOrWhiteSpace(Address) && !string.IsNullOrWhiteSpace(City) && !string.IsNullOrWhiteSpace(State);
}

public sealed record Shift(string Name, TimeOnly Start, int GraceMinutes, int HalfDayMinutes,
    int FullDayMinutes, bool MultiplePunches)
{
    public int Id { get; init; }
    /// <summary>The first clock-in of a day is accepted only between these times (IST).
    /// A shift saved without them opens at its start and closes 30 minutes later, never after midnight.</summary>
    public TimeOnly? ClockInFrom { get => field ?? Start; init; }
    public TimeOnly? ClockInUntil { get => field ?? (Start < new TimeOnly(23, 30) ? Start.AddMinutes(30) : new TimeOnly(23, 59)); init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool ValidClockIn => ClockInFrom <= Start && Start <= ClockInUntil;

    /// <summary>Why a clock-in at this time needs HR approval, or null. The last minute counts in full.</summary>
    public string? ClockInProblem(TimeOnly time)
    {
        static string Show(TimeOnly value) => value.ToString("hh:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        return time < ClockInFrom ? $"Clock-in opens at {Show(ClockInFrom.Value)}."
            : new TimeOnly(time.Hour, time.Minute) > ClockInUntil
                ? $"Clock-in closed at {Show(ClockInUntil.Value)}." : null;
    }
}

public sealed class JobRole
{
    public int Id { get; set; }
    [MaxLength(100), ConcurrencyCheck] public required string Name { get; set; }
}

public sealed record Employee(string Email, string Name, string Department, string Designation,
    int OfficeId, int ShiftId)
{
    public int Id { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string UserId { get; init; } = "";
    public int? JobRoleId { get; init; }
    [ConcurrencyCheck, System.Text.Json.Serialization.JsonIgnore] public int Revision { get; set; }
}

public sealed record PunchRequest(bool CheckIn, double Latitude, double Longitude, Guid RequestId, byte[]? FaceImage = null,
    string? CaptureTicket = null, string? SecuritySessionId = null);
public sealed record PunchCameraFrame(Guid RequestId, bool CheckIn, byte[] Frame, string? Ticket = null);
public sealed record PunchTimeRequest(Guid RequestId, bool CheckIn);
public sealed record PunchLocationRequest(double Latitude, double Longitude);
public sealed class ManualEntry
{
    [Key] public int Id { get; set; }
    public Punch Punch { get; set; } = null!;
    public int PunchId { get; set; }
    [MaxLength(255)] public required string ApprovedBy { get; set; }
    [MaxLength(300)] public required string Reason { get; set; }
}
public sealed record Punch(int EmployeeId, DateOnly Day, bool CheckIn, DateTimeOffset At,
    int DistanceMeters, Guid RequestId, int OfficeId, int ShiftId)
{
    public int Id { get; init; }
    /// <summary>Stored encrypted, so never sent. Apps load <see cref="PhotoUrl"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public byte[]? Photo { get; set; }
    /// <summary>Where the captured image is served, or null without one. Only the mobile API sets it.</summary>
    [NotMapped] public string? PhotoUrl { get; set; }
    /// <summary>"Pending" or "Approved" when HR had to review this punch; null when it was approved automatically.</summary>
    [NotMapped] public string? Approval { get; set; }
    [NotMapped] public string? ApprovalReason { get; set; }
}
public sealed record DayReport(int EmployeeId, DateOnly Day, int WorkedMinutes, bool Late,
    string Status, Punch[] Punches);
public sealed record MyAttendance(Employee Employee, Office Office, Shift Shift, DayReport Today, bool FaceRequired = false, int RetryAfterSeconds = 0,
    string? ClockInNotice = null);
public sealed record AttendanceDashboard(MyAttendance Profile, DayReport[] History);
public sealed record Roster(Employee[] Employees, Office[] Offices, Shift[] Shifts);
public class AttendanceError(string message) : Exception(message);
public sealed class FaceMismatchError() : AttendanceError("Your face did not match the enrolled photo. Look directly at the camera and retry. If this persists, ask HR to check your enrollment.");
public sealed class FaceLivenessError() : AttendanceError("Live capture could not be confirmed. Face the camera in even lighting and retry.");

public sealed class Attendance(Accounts db, TimeProvider clock, IFaceVerifier? verifier = null, PunchCaptureChallenge? challenge = null,
    FaceRetryTracker? retries = null, IDataProtectionProvider? protectionProvider = null)
{
    public const int FaceOnlyTestDistance = -2;
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(Offset).DateTime);
    private static readonly TimeSpan Offset = TimeSpan.FromMinutes(330);

    public async Task<Roster> Directory() => new(
        await db.Set<Employee>().OrderBy(e => e.Name).ToArrayAsync(),
        await db.Set<Office>().OrderBy(e => e.Name).ToArrayAsync(),
        await db.Set<Shift>().OrderBy(e => e.Name).ToArrayAsync());

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new AttendanceError(message);
    }

    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 100;
    private static bool Coordinates(double lat, double lon) =>
        lat is >= -90 and <= 90 && lon is >= -180 and <= 180;

    public async Task AddOffice(Office office)
    {
        Require(Text(office.Name) && Coordinates(office.Latitude, office.Longitude)
            && office.RadiusMeters is >= 1 and <= 10000, "Enter a name, valid GPS coordinates and a radius of 1–10000 metres.");
        Require(!await db.Set<Office>().AnyAsync(o => o.Name == office.Name), "This company already exists.");
        db.Add(office with { Id = 0 });
        await Save();
    }

    public const string ClockInRule = "The shift must start between the two clock-in times.";

    public async Task AddShift(Shift shift)
    {
        Require(Text(shift.Name) && shift.GraceMinutes is >= 0 and <= 240
            && shift.HalfDayMinutes > 0 && shift.HalfDayMinutes < shift.FullDayMinutes
            && shift.FullDayMinutes <= 1440, "Use 0–240 grace minutes and a positive half day shorter than a full day (maximum 1440 minutes).");
        Require(shift.ValidClockIn, ClockInRule);
        db.Add(shift with { Id = 0 });
        await Save();
    }

    public Task<JobRole[]> JobRoles() => db.Set<JobRole>().OrderBy(r => r.Name).ToArrayAsync();

    private const string RemovedEmployeeClaim = "whitehatone:removed-employee";
    private IQueryable<string> RemovedUsers => db.UserClaims.Where(c => c.ClaimType == RemovedEmployeeClaim).Select(c => c.UserId);

    public Task<Dictionary<int, int>> ActiveEmployeeCountsByRole() =>
        db.Set<Employee>().Where(e => e.JobRoleId.HasValue && !RemovedUsers.Contains(e.UserId))
            .GroupBy(e => e.JobRoleId!.Value)
            .Select(group => new { RoleId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.RoleId, row => row.Count);

    public async Task RemoveEmployee(int id, string actor)
    {
        var employee = await db.Set<Employee>().FindAsync(id) ?? throw new AttendanceError("Employee not found.");
        Require(employee.UserId != actor, "You cannot remove your own employee profile.");
        if (await RemovedUsers.ContainsAsync(employee.UserId)) return;
        db.UserClaims.Add(new Microsoft.AspNetCore.Identity.IdentityUserClaim<string>
            { UserId = employee.UserId, ClaimType = RemovedEmployeeClaim, ClaimValue = actor });
        employee.Revision++;
        await Save();
    }

    public async Task<(Roster Staff, JobRole[]? Roles)> EmployeeDirectory()
    {
        try
        {
            var roles = await JobRoles();
            var roster = await Directory();
            var removed = (await RemovedUsers.ToListAsync()).ToHashSet();
            return (roster with { Employees = roster.Employees.Where(e => !removed.Contains(e.UserId)).ToArray() }, roles);
        }
        catch (MySql.Data.MySqlClient.MySqlException ex) when (
            (ex.Number == 1146 && ex.Message.Contains("hr_job_roles", StringComparison.OrdinalIgnoreCase)) ||
            (ex.Number == 1054 && ex.Message.Contains("JobRoleId", StringComparison.OrdinalIgnoreCase)))
        {
            // The original schema predates job roles. Read only its existing fields.
            var employees = await db.Set<Employee>().AsNoTracking().OrderBy(e => e.Name)
                .Select(e => new Employee(e.Email, e.Name, e.Department, e.Designation, e.OfficeId, e.ShiftId)
                    { Id = e.Id }).ToArrayAsync();
            return (new Roster(employees, await db.Set<Office>().AsNoTracking().ToArrayAsync(),
                await db.Set<Shift>().AsNoTracking().ToArrayAsync()), null);
        }
    }

    public async Task SaveRole(int? id, string name, string? originalName = null)
    {
        Require(Text(name), "Enter a job responsibility of up to 100 characters.");
        name = name.Trim();
        var roles = db.Set<JobRole>();
        Require(!await roles.AnyAsync(r => r.Id != id && r.Name.ToUpper() == name.ToUpper()),
            "This job responsibility already exists.");
        if (id == null) db.Add(new JobRole { Name = name });
        else
        {
            var role = await roles.SingleOrDefaultAsync(r => r.Id == id) ?? throw new AttendanceError("Job responsibility not found.");
            Require(originalName == null || role.Name == originalName,
                "Another user changed this job responsibility. Reopen the editor to see the latest name.");
            role.Name = name;
        }
        await Save();
    }

    public Task AddEmployee(Employee employee) => SaveEmployee(null, employee);

    public bool FaceEnabled => verifier is ILocalFaceVerifier { Enabled: true };
    public Task<EmployeeDetails?> Details(int id) => db.Set<EmployeeDetails>().AsNoTracking()
        .SingleOrDefaultAsync(d => d.EmployeeId == id);
    public async Task<(byte[]? Photo, int EmployeeId, string UserId)> PunchPhoto(int punchId)
    {
        var punch = await db.Set<Punch>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == punchId);
        if (punch == null) return (null, 0, "");
        var employee = await db.Set<Employee>().AsNoTracking().SingleAsync(e => e.Id == punch.EmployeeId);
        if (punch.Photo == null) return (null, punch.EmployeeId, employee.UserId);
        var photo = protectionProvider == null
            ? punch.Photo
            : protectionProvider.CreateProtector("AttendancePunchPhoto.v1", employee.UserId).Unprotect(punch.Photo);
        return (photo, punch.EmployeeId, employee.UserId);
    }

    public Task<ManualEntry[]> ManualEntries(int employeeId, DateOnly day) => db.Set<ManualEntry>().AsNoTracking()
        .Where(entry => entry.Punch.EmployeeId == employeeId && entry.Punch.Day == day).ToArrayAsync();

    public async Task SaveEmployee(int? id, Employee employee, EmployeeInput? profile = null,
        byte[]? photo = null, string? actor = null)
    {
        Require(Text(employee.Name) && Text(employee.Department) && Text(employee.Designation)
            && new EmailAddressAttribute().IsValid(employee.Email) && !string.IsNullOrWhiteSpace(employee.Email),
            "Enter the employee's account email, name, department and designation.");
        Require(await db.Set<Office>().AnyAsync(o => o.Id == employee.OfficeId
                && (o.Active || db.Set<Employee>().Any(e => e.Id == id && e.OfficeId == o.Id)))
            && await db.Set<Shift>().AnyAsync(s => s.Id == employee.ShiftId), "Select an active company and a shift.");
        Require(employee.JobRoleId == null || await db.Set<JobRole>().AnyAsync(r => r.Id == employee.JobRoleId),
            "Choose an existing job responsibility.");
        var values = employee with { Name = employee.Name.Trim(), Department = employee.Department.Trim(),
            Designation = employee.Designation.Trim() };
        Employee saved;
        if (id == null)
        {
            var email = employee.Email.Trim().ToUpperInvariant();
            var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == email);
            if (user == null) throw new AttendanceError("Register this account first.");
            Require(!await db.Set<Employee>().AnyAsync(e => e.UserId == user.Id), "Employee already registered.");
            saved = values with { Id = 0, Email = user.Email ?? employee.Email.Trim(), UserId = user.Id, Revision = 0 };
        }
        else
        {
            var current = await db.Set<Employee>().FindAsync(id.Value) ?? throw new AttendanceError("Employee not found.");
            Require(current.Email == employee.Email, "The linked account cannot be changed.");
            Require(current.Revision == employee.Revision, "Employee changed. Reload the page and try again.");
            saved = current;
        }
        if (id == null) db.Add(saved);
        if (profile != null)
        {
            Require(profile.BirthDate == null || profile.BirthDate <= Today, "Birth date cannot be in the future.");
            Require(profile.Joined == null || profile.BirthDate == null || profile.Joined > profile.BirthDate,
                "Joining date must be after birth date.");
            var details = id.HasValue ? await db.Set<EmployeeDetails>().FindAsync(id.Value) : null;
            if (details == null)
            {
                details = new EmployeeDetails { Employee = saved };
                db.Add(details);
            }
            db.Entry(details).CurrentValues.SetValues(profile);
            Require(photo == null && !profile.RemoveFace, "Use employee enrollment or the approved reset workflow.");
        }

        if (id != null) db.Entry(saved).CurrentValues.SetValues(values with { Id = saved.Id, UserId = saved.UserId,
            Revision = saved.Revision + 1 });
        await Save();
        await AssignCode(saved.Id);
    }

    /// <summary>Employee IDs are generated once (EMP-00001) and never typed in; an existing one is kept.</summary>
    private async Task AssignCode(int employeeId)
    {
        var details = await db.Set<EmployeeDetails>().FindAsync(employeeId);
        if (!string.IsNullOrWhiteSpace(details?.Code)) return;
        if (details == null)
        {
            details = new EmployeeDetails { EmployeeId = employeeId };
            db.Add(details);
        }
        var number = employeeId;
        string code;
        // Skips numbers that were typed in before IDs were generated.
        do code = $"EMP-{number++:D5}";
        while (await db.Set<EmployeeDetails>().AnyAsync(d => d.Code == code));
        details.Code = code;
        await Save();
    }

    private async Task Save()
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new AttendanceError("Attendance changed. Refresh and try again."); }
        catch (DbUpdateException ex) when (ex.InnerException is MySql.Data.MySqlClient.MySqlException { Number: 1062 })
        { throw new AttendanceError("Duplicate record. Refresh and try again."); }
    }

    private async Task<Employee> Find(string userId) =>
        await db.Set<Employee>().SingleOrDefaultAsync(e => e.UserId == userId && !RemovedUsers.Contains(e.UserId))
        ?? throw new AttendanceError("Ask HR to link your account to an employee.");

    public async Task EnrollSelf(string userId, byte[]? image, bool consent)
    {
        if (!FaceEnabled) throw new AttendanceError("Face enrollment is unavailable on this site.");
        if (!consent || image is not { Length: > 0 and <= 2097152 })
            throw new AttendanceError("Capture your face and confirm consent.");
        var employee = await Find(userId);
        var details = await db.Set<EmployeeDetails>().FindAsync(employee.Id);
        if (details?.ProtectedFace != null) throw new AttendanceError("Your face is already enrolled.");
        var template = await verifier!.Enroll(userId, image);
        if (details == null)
        {
            details = new EmployeeDetails { Employee = employee };
            db.Add(details);
        }
        details.ProtectedFace = template;
        Audit(employee.Id, userId, "Enrollment", null);
        details.EnrolledBy = userId;
        details.EnrolledUtc = clock.GetUtcNow().UtcDateTime;
        employee.Revision++;
        await Save();
    }

    public Task<bool> PendingEnrollment(string userId) => db.Set<Employee>().AnyAsync(e => e.UserId == userId &&
        !RemovedUsers.Contains(e.UserId) && !db.Set<EmployeeDetails>().Any(d => d.EmployeeId == e.Id && d.ProtectedFace != null));

    public async Task<MyAttendance> Profile(string userId)
    {
        var e = await Find(userId);
        var today = Today;
        var shift = (await db.Set<Shift>().FindAsync(e.ShiftId))!;
        var report = (await Reports(today, today, e.Id)).Single();
        return new(e, (await db.Set<Office>().FindAsync(e.OfficeId))!, shift, report,
            await db.Set<EmployeeDetails>().AnyAsync(d => d.EmployeeId == e.Id && d.ProtectedFace != null),
            retries == null ? 0 : await retries.RemainingSeconds(e.Id),
            report.Punches.Length == 0 && shift.ClockInProblem(LocalTime(clock.GetUtcNow())) is { } problem
                ? problem + " HR will need to approve your clock-in." : null);
    }

    public async Task<AttendanceDashboard> Dashboard(string userId, DateOnly? from, DateOnly? to)
    {
        var today = Today;
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        var monthEnd = start.AddDays(DateTime.DaysInMonth(start.Year, start.Month) - 1);
        var end = to ?? (monthEnd < today ? monthEnd : today);
        return new(await Profile(userId), await History(userId, start, end));
    }

    private void Audit(int employeeId, string actor, string action, string? reason) =>
        db.Add(new FaceAudit { EmployeeId = employeeId, Actor = actor, Action = action, Reason = reason, AtUtc = clock.GetUtcNow().UtcDateTime });

    public async Task ResetEnrollment(int id, string actor, string reason, int revision)
    {
        Require(!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 300, "Enter a reset reason (maximum 300 characters).");
        var employee = await db.Set<Employee>().FindAsync(id) ?? throw new AttendanceError("Employee not found.");
        Require(employee.UserId != actor && employee.Revision == revision, "Ask another authorized reviewer or refresh the employee record.");
        var details = await db.Set<EmployeeDetails>().FindAsync(id);
        if (details?.ProtectedFace == null) throw new AttendanceError("Enrollment already pending.");
        Audit(id, actor, "Reset approved", reason.Trim());
        details.ProtectedFace = null;
        details.EnrolledBy = null;
        details.EnrolledUtc = null;
        employee.Revision++;
        await Save();
    }

    public async Task WithdrawConsent(string userId)
    {
        var employee = await Find(userId);
        var details = await db.Set<EmployeeDetails>().FindAsync(employee.Id);
        if (details?.ProtectedFace == null) return;
        Audit(employee.Id, userId, "Consent withdrawn", null);
        details.ProtectedFace = null;
        details.EnrolledUtc = null;
        details.EnrolledBy = null;
        employee.Revision++;
        await Save();
    }

    private static TimeOnly LocalTime(DateTimeOffset time) => TimeOnly.FromDateTime(time.ToOffset(Offset).DateTime);

    /// <summary>A punch out of order is refused. TimeProblem is set when the day starts outside the clock-in time of the shift.</summary>
    private async Task<(Punch? Last, string? TimeProblem)> ValidatePunchOrder(Employee e, DateOnly day, Shift shift, bool checkIn)
    {
        var punches = await db.Set<Punch>().AsNoTracking().Where(p => p.EmployeeId == e.Id && p.Day == day).OrderBy(p => p.Id).ToListAsync();
        var last = PunchReviews.Counted(punches, await PunchReviews.Load(db, day, day, e.Id)).LastOrDefault();
        Require(checkIn != (last?.CheckIn ?? false), "Punches must alternate, starting with check-in.");
        Require(!checkIn || last == null || shift.MultiplePunches, "Only one session allowed today.");
        return (last, checkIn && last == null ? shift.ClockInProblem(LocalTime(clock.GetUtcNow())) : null);
    }

    public async Task CheckPunchTime(string userId, Guid requestId, bool checkIn, bool faceOnlyTest = false)
    {
        Require(requestId != Guid.Empty, "Supply a valid attendance request.");
        var employee = await Find(userId);
        var prior = await db.Set<Punch>().SingleOrDefaultAsync(p => p.EmployeeId == employee.Id && p.RequestId == requestId);
        if (prior != null)
        {
            Require(prior.CheckIn == checkIn && (prior.DistanceMeters >= 0 ||
                (faceOnlyTest && prior.DistanceMeters == FaceOnlyTestDistance)), "Request ID already used for another action.");
            return;
        }
        var shift = (await db.Set<Shift>().FindAsync(employee.ShiftId))!;
        if ((await ValidatePunchOrder(employee, Today, shift, checkIn)).TimeProblem is { } problem) throw new AttendanceError(problem);
    }

    public async Task CheckPunchLocation(string userId, double latitude, double longitude, bool faceOnlyTest = false)
    {
        var employee = await Find(userId);
        var office = (await db.Set<Office>().FindAsync(employee.OfficeId))!;
        if (faceOnlyTest) return;
        Require(Coordinates(latitude, longitude), "Supply valid coordinates.");
        if (LocationProblem(office, OfficeDistance(office, latitude, longitude)) is { } problem) throw new AttendanceError(problem);
    }

    private static string? LocationProblem(Office office, double distance) => distance <= office.RadiusMeters ? null
        : $"Outside the assigned office radius ({Math.Round(distance)} m away, limit {office.RadiusMeters} m).";

    private static double OfficeDistance(Office office, double latitude, double longitude)
    {
        const double rad = Math.PI / 180;
        var a = Math.Pow(Math.Sin((latitude - office.Latitude) * rad / 2), 2)
            + Math.Cos(latitude * rad) * Math.Cos(office.Latitude * rad)
            * Math.Pow(Math.Sin((longitude - office.Longitude) * rad / 2), 2);
        return 12742000 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }

    public async Task RecordManual(int employeeId, bool checkIn, Guid requestId, string actor, string reason, TimeOnly? time = null)
    {
        Require(requestId != Guid.Empty && !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 300,
            "Enter a reason for manual attendance (up to 300 characters).");
        var employee = await db.Set<Employee>().FindAsync(employeeId) ?? throw new AttendanceError("Employee not found.");
        Require(!await RemovedUsers.ContainsAsync(employee.UserId), "This employee has been removed from the directory.");
        var prior = await db.Set<ManualEntry>().Include(m => m.Punch).SingleOrDefaultAsync(m =>
            m.Punch.EmployeeId == employeeId && m.Punch.RequestId == requestId);
        if (prior != null)
        {
            Require(prior.ApprovedBy == actor && prior.Punch.CheckIn == checkIn && prior.Reason == reason.Trim(), "Request ID already used.");
            return;
        }
        var now = clock.GetUtcNow();
        var day = DateOnly.FromDateTime(now.ToOffset(Offset).DateTime);
        var shift = (await db.Set<Shift>().FindAsync(employee.ShiftId))!;
        var (last, _) = await ValidatePunchOrder(employee, day, shift, checkIn);
        var at = time is { } entered ? new DateTimeOffset(day.ToDateTime(entered), Offset) : now;
        Require(at <= now, "The time cannot be in the future.");
        Require(last == null || at > last.At, "The time must be after the previous clock-in or clock-out.");
        db.Add(new ManualEntry {
            Punch = new Punch(employee.Id, day, checkIn, at, -1, requestId, employee.OfficeId, shift.Id),
            ApprovedBy = actor, Reason = reason.Trim()
        });
        employee.Revision++;
        await Save();
    }

    public async Task<DayReport[]> History(string userId, DateOnly from, DateOnly to) =>
        await Reports(from, to, (await Find(userId)).Id);

    public async Task<DateOnly> AttendanceStartDate(int employeeId)
    {
        var details = await Details(employeeId);
        if (details?.Joined is { } joined) return joined;

        var firstPunch = await db.Set<Punch>().Where(p => p.EmployeeId == employeeId)
            .OrderBy(p => p.Day).Select(p => (DateOnly?)p.Day).FirstOrDefaultAsync();
        var firstEnrollment = await db.Set<FaceAudit>().Where(a => a.EmployeeId == employeeId && a.Action == "Enrollment")
            .OrderBy(a => a.AtUtc).Select(a => (DateTime?)a.AtUtc).FirstOrDefaultAsync() ?? details?.EnrolledUtc;
        var enrollmentDate = firstEnrollment is { } enrolled
            ? DateOnly.FromDateTime(new DateTimeOffset(DateTime.SpecifyKind(enrolled, DateTimeKind.Utc)).ToOffset(Offset).DateTime)
            : (DateOnly?)null;
        if (firstPunch.HasValue && enrollmentDate.HasValue)
            return firstPunch.Value < enrollmentDate.Value ? firstPunch.Value : enrollmentDate.Value;
        return firstPunch ?? enrollmentDate ?? Today;
    }

    public async Task<DayReport[]> Reports(DateOnly from, DateOnly to, int? employeeId)
    {
        Require(to >= from && to.DayNumber - from.DayNumber < 31 && to <= Today, "Choose up to 31 days ending today or earlier.");
        var staff = await db.Set<Employee>().Where(e => employeeId == null || e.Id == employeeId).ToListAsync();
        var shifts = await db.Set<Shift>().ToDictionaryAsync(s => s.Id);
        var logs = PunchReviews.ByDay(await db.Set<Punch>().Where(p => p.Day >= from && p.Day <= to &&
            (employeeId == null || p.EmployeeId == employeeId)).OrderBy(p => p.Id).ToListAsync(),
            await PunchReviews.Load(db, from, to, employeeId));
        var result = new List<DayReport>();
        var now = clock.GetUtcNow();
        var off = await LeaveService.DaysOff(db, from, to, employeeId);
        foreach (var e in staff)
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var punches = logs[(e.Id, day)].ToArray();
            var shiftId = punches.FirstOrDefault()?.ShiftId ?? e.ShiftId;
            var report = Calculate(e.Id, day, shifts[shiftId], punches, now);
            if (punches.Any(p => p.Approval == "Pending")) report = report with { Status = "Waiting for approval" };
            result.Add(punches.Length == 0 && off(e.Id, day) is { } reason ? report with { Status = reason } : report);
        }
        return result.ToArray();
    }

    public static DayReport Calculate(int id, DateOnly day, Shift shift, Punch[] logs, DateTimeOffset now)
    {
        if (logs.Length == 0) return new(id, day, 0, false, "No punches", logs);
        var start = day.ToDateTime(shift.Start).AddMinutes(shift.GraceMinutes);
        var late = logs[0].At.ToOffset(Offset).DateTime > start;
        var open = logs[^1].CheckIn;
        var missed = open && DateOnly.FromDateTime(now.ToOffset(Offset).DateTime) > day;
        var total = TimeSpan.Zero;
        for (int i = 0; i + 1 < logs.Length; i += 2) total += logs[i+1].At - logs[i].At;
        if (open && !missed) total += now - logs[^1].At;
        var minutes = (int)total.TotalMinutes;
        var status = missed ? "Missing checkout" : open ? "Checked in" :
            minutes >= shift.FullDayMinutes ? "Full day" :
            minutes >= shift.HalfDayMinutes ? "Half day" : "Short day";
        return new(id, day, minutes, late, status, logs);
    }

    public async Task<PunchCameraResult> CheckPunchCamera(string userId, PunchCameraFrame input)
    {
        if (input.Frame == null) throw new AttendanceError("A camera frame is required.");
        var employee = await Find(userId);
        var face = await db.Set<EmployeeDetails>().Where(d => d.EmployeeId == employee.Id)
            .Select(d => d.ProtectedFace).SingleOrDefaultAsync();
        if (face == null) throw new AttendanceError("Complete live face enrollment before recording attendance.");
        if (verifier is not LocalFaceVerifier local || !local.Enabled || challenge == null || retries == null)
            throw new AttendanceError("Attendance requires live identity verification.");
        if (!local.LivenessValidated) throw new AttendanceError("Live verification is disabled in the site configuration.");
        await retries.CheckAttempt(employee.Id, userId);
        var result = await challenge.CheckFrame(userId, input.RequestId, input.CheckIn, input.Frame, input.Ticket,
            (checkLiveness, observe) => local.VerifyCameraFrame(userId, face, input.Frame, checkLiveness, observe));
        if (result.Ready) await retries.Complete(employee.Id, userId);
        return result;
    }

    /// <summary>The face and live checks must pass. A time or location that does not match is recorded and waits for HR.</summary>
    public async Task<DayReport> Record(string userId, PunchRequest input, bool faceOnlyTest = false)
    {
        Require(input.RequestId != Guid.Empty, "Supply a request UUID.");
        Require(faceOnlyTest || Coordinates(input.Latitude, input.Longitude), "Supply valid coordinates.");
        var e = await Find(userId);
        var now = clock.GetUtcNow();
        var day = DateOnly.FromDateTime(now.ToOffset(Offset).DateTime);
        var prior = await db.Set<Punch>().SingleOrDefaultAsync(p => p.EmployeeId == e.Id && p.RequestId == input.RequestId);
        if (prior != null)
        {
            Require(prior.CheckIn == input.CheckIn && (prior.DistanceMeters >= 0 ||
                (faceOnlyTest && prior.DistanceMeters == FaceOnlyTestDistance)), "Request ID already used for another action.");
            var saved = (await Reports(prior.Day, prior.Day, e.Id)).Single();
            Require(saved.Punches.Any(p => p.Id == prior.Id), "HR did not approve this entry. Refresh the page and try again.");
            return saved;
        }
        var office = (await db.Set<Office>().FindAsync(e.OfficeId))!;
        var shift = (await db.Set<Shift>().FindAsync(e.ShiftId))!;
        var (_, timeProblem) = await ValidatePunchOrder(e, day, shift, input.CheckIn);
        var face = await db.Set<EmployeeDetails>().Where(d => d.EmployeeId == e.Id)
            .Select(d => d.ProtectedFace).SingleOrDefaultAsync();
        if (face == null) throw new AttendanceError("Complete live face enrollment before recording attendance.");
        if (!FaceEnabled) throw new AttendanceError("Attendance requires live identity verification.");
        if (verifier is LocalFaceVerifier local)
        {
            if (!local.LivenessValidated || retries == null)
                throw new AttendanceError("Live verification is unavailable in the site configuration.");
            await retries.CheckAttempt(e.Id, userId);
        }
        try
        {
            if (verifier is LocalFaceVerifier)
            {
                if (challenge == null) throw new AttendanceError("Live camera challenge unavailable.");
                challenge.Consume(userId, input);
            }
            await verifier!.Verify(userId, face, input.FaceImage);
        }
        catch (AttendanceError error)
        {
            Audit(e.Id, userId, "Verification rejected", error.GetType().Name);
            await Save();
            throw;
        }
        Audit(e.Id, userId, input.CheckIn ? "Clock-in verified" : "Clock-out verified", null);

        var problems = new List<string>();
        if (timeProblem != null) problems.Add(timeProblem);
        var distance = FaceOnlyTestDistance;
        if (!faceOnlyTest)
        {
            var measured = OfficeDistance(office, input.Latitude, input.Longitude);
            distance = (int)Math.Round(measured);
            if (LocationProblem(office, measured) is { } locationProblem) problems.Add(locationProblem);
        }
        e.Revision++;
        var photo = protectionProvider == null
            ? input.FaceImage
            : protectionProvider.CreateProtector("AttendancePunchPhoto.v1", userId).Protect(input.FaceImage!);
        var punch = new Punch(e.Id, day, input.CheckIn, now, distance, input.RequestId, office.Id, shift.Id) { Photo = photo };
        if (problems.Count == 0) db.Add(punch);
        else db.Add(new PunchReview { Punch = punch, Reason = string.Join(" ", problems) });
        try { await Save(); }
        catch (DbUpdateException ex) when (problems.Count > 0 && ex.InnerException is MySql.Data.MySqlClient.MySqlException { Number: 1146 })
        {
            // The site was updated before its database: nothing is saved, as before HR approval existed.
            throw new AttendanceError(string.Join(" ", problems) + " Ask HR to add your attendance.");
        }
        return (await Reports(day, day, e.Id)).Single();
    }

    /// <summary>The punches that wait for a decision, oldest first.</summary>
    public async Task<WaitingPunch[]> WaitingPunches(string actor, bool superAdmin)
    {
        try
        {
            var rows = await (from r in db.Set<PunchReview>().AsNoTracking()
                              join e in db.Set<Employee>() on r.Punch.EmployeeId equals e.Id
                              where r.Status == "Pending" && !RemovedUsers.Contains(e.UserId)
                              orderby r.Id
                              select new { r.Id, e.Name, e.Department, e.UserId, r.Punch.CheckIn, r.Punch.At, r.Reason }).Take(100).ToListAsync();
            return [..rows.Select(r => new WaitingPunch(r.Id, r.Name, r.Department, r.CheckIn, r.At, r.Reason, superAdmin || r.UserId != actor))];
        }
        catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { return []; }
    }

    /// <summary>HR's decision on a punch whose time or location did not match.</summary>
    public async Task DecidePunch(int reviewId, string decision, string actor, bool superAdmin = false)
    {
        Require(decision is "Approved" or "Rejected", "Decision must be Approved or Rejected.");
        var review = await db.Set<PunchReview>().SingleOrDefaultAsync(r => r.Id == reviewId) ?? throw new AttendanceError("Attendance entry not found.");
        Require(review.Status == "Pending", "This attendance entry has already been reviewed.");
        Require(superAdmin || !await db.Set<Punch>().AnyAsync(p => p.Id == review.PunchId &&
            db.Set<Employee>().Any(e => e.Id == p.EmployeeId && e.UserId == actor)), "Somebody else must review your own attendance.");
        review.Status = decision;
        review.ReviewedBy = actor;
        review.ReviewedUtc = clock.GetUtcNow().UtcDateTime;
        await Save();
    }

}
