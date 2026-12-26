using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>Read-only figures for the dashboard. Day results come from <see cref="Attendance.Calculate"/>, as in the reports.</summary>
public sealed class DashboardService(Accounts db, AccessPolicy policy, TimeProvider clock)
{
    private const int TrendDays = 30, ListSize = 12, ApprovalSize = 20;
    private static readonly TimeSpan Offset = TimeSpan.FromMinutes(330);

    private sealed record Person(int Id, string UserId, string Name, string Department, int OfficeId, int ShiftId,
        string Company, DateOnly? Joined, DateOnly? BirthDate, DateTime? Enrolled);
    private sealed record Absence(int EmployeeId, DateOnly From, DateOnly To);

    private static DateOnly Local(DateTimeOffset time) => DateOnly.FromDateTime(time.ToOffset(Offset).DateTime);
    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    public async Task<RoleDashboardSummary> Load(DashboardAccess access, string? company, string? department, bool trend)
    {
        var now = clock.GetUtcNow();
        var today = Local(now);
        var everyone = await (from e in db.Set<Employee>().AsNoTracking()
                              join d in db.Set<EmployeeDetails>() on e.Id equals d.EmployeeId into details
                              from d in details.DefaultIfEmpty()
                              join c in db.Set<EmployeeCompany>() on e.Id equals c.EmployeeId into companies
                              from c in companies.DefaultIfEmpty()
                              select new { e.Id, e.UserId, e.Name, e.Department, e.OfficeId, e.ShiftId, Company = c == null ? null : c.Company,
                                  Joined = d == null ? null : d.Joined, BirthDate = d == null ? null : d.BirthDate,
                                  Enrolled = d == null ? null : d.EnrolledUtc }).ToListAsync();
        var people = everyone.Select(e => new Person(e.Id, e.UserId, e.Name, e.Department.Trim(), e.OfficeId, e.ShiftId,
            e.Company ?? "WhitehatOne", e.Joined, e.BirthDate, e.Enrolled)).ToArray();
        var claims = await db.UserClaims.Where(c => c.ClaimType == "whitehatone:removed-employee" ||
            c.ClaimType == "whitehatone:inactive-employee").Select(c => new { c.UserId, c.ClaimType }).ToListAsync();
        var removed = claims.Where(c => c.ClaimType == "whitehatone:removed-employee").Select(c => c.UserId).ToHashSet();
        var deactivated = claims.Where(c => c.ClaimType == "whitehatone:inactive-employee").Select(c => c.UserId).ToHashSet();
        // Deleted employees stay in history but are not part of the headcount; deactivated ones are "inactive".
        var current = people.Where(p => !removed.Contains(p.UserId) || deactivated.Contains(p.UserId)).ToArray();

        company = string.IsNullOrWhiteSpace(company) ? null : company.Trim();
        department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        bool InCompany(Person p) => company == null || Same(p.Company, company);
        bool InScope(Person p) => InCompany(p) && (department == null || Same(p.Department, department));
        var filters = new DashboardFilters(Names(current.Select(p => p.Company)), Names(current.Where(InCompany).Select(p => p.Department)));
        var scoped = current.Where(InScope).ToArray();
        var active = scoped.Where(p => !removed.Contains(p.UserId)).ToArray();
        var filtered = company != null || department != null;
        var inScope = people.Where(InScope).ToDictionary(p => p.Id);

        DashboardToday? day = null;
        DashboardTrendDay[]? days = null;
        if (access.Attendance)
            (day, days) = await AttendanceFigures(active, current.Where(p => !removed.Contains(p.UserId)).ToArray(), now, today, trend);
        var presentIds = day?.People.Where(p => p.FirstIn != null).Select(p => p.Id).ToHashSet();
        DashboardGroup[] Groups(Func<Person, string> key) => active.GroupBy(key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new DashboardGroup(g.Key, g.Count(), presentIds == null ? null : g.Count(p => presentIds.Contains(p.Id))))
            .OrderByDescending(g => g.Total).ThenBy(g => g.Name).ToArray();
        DashboardGroup[]? departments = null, branches = null;
        if (access.Employees)
        {
            var offices = await BranchNames();
            departments = Groups(p => p.Department.Length == 0 ? "Not set" : p.Department);
            branches = Groups(p => offices.GetValueOrDefault(p.OfficeId, "Not set"));
        }
        var (approvals, waiting) = await Approvals(access, inScope);
        return new(now, filters,
            access.Employees ? new(scoped.Length, active.Length, scoped.Length - active.Length) : null,
            day, days, departments, branches, approvals, waiting,
            await Upcoming(access, active, company, today),
            await Activity(access, inScope, filtered));
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string[] Names(IEnumerable<string> values) => values.Where(v => v.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private async Task<Dictionary<int, string>> BranchNames()
    {
        var names = await db.Set<Office>().AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Name);
        var linked = await (from location in policy.Live
                            join branch in policy.Live on location.BranchId equals (int?)branch.Id
                            where location.Page == "locations" && branch.Page == "branches" && location.OfficeId != null
                            select new { location.OfficeId, branch.Name }).ToListAsync();
        foreach (var link in linked) names[link.OfficeId!.Value] = link.Name;
        return names;
    }

    private async Task<(DashboardToday, DashboardTrendDay[]?)> AttendanceFigures(Person[] staff, Person[] everyone,
        DateTimeOffset now, DateOnly today, bool trend)
    {
        var from = trend ? today.AddDays(1 - TrendDays) : today;
        var shifts = await db.Set<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id);
        // Selecting the columns keeps the stored punch photos out of memory.
        var rows = await db.Set<Punch>().AsNoTracking().Where(p => p.Day >= from && p.Day <= today).OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.EmployeeId, p.Day, p.CheckIn, p.At, p.DistanceMeters, p.OfficeId, p.ShiftId }).ToListAsync();
        var logs = rows.Select(p => new Punch(p.EmployeeId, p.Day, p.CheckIn, p.At, p.DistanceMeters, Guid.Empty, p.OfficeId, p.ShiftId) { Id = p.Id })
            .ToLookup(p => (p.EmployeeId, p.Day));
        var leave = (await db.Set<LeaveApplication>().AsNoTracking().Where(a => a.Status == "Approved" && a.EndDate >= from && a.StartDate <= today)
            .Select(a => new { a.EmployeeId, a.StartDate, a.EndDate }).ToListAsync())
            .Select(a => new Absence(a.EmployeeId, a.StartDate, a.EndDate)).ToLookup(a => a.EmployeeId);
        var holidays = (await db.Set<Holiday>().AsNoTracking().Where(h => h.Active && !h.Restricted && h.HolidayDate >= from && h.HolidayDate <= today)
            .ToListAsync()).ToLookup(h => h.HolidayDate);
        var starts = await StartDates(staff, today);
        var companies = everyone.ToDictionary(p => p.Id, p => p.Company);
        var working = rows.Where(p => companies.ContainsKey(p.EmployeeId)).Select(p => (companies[p.EmployeeId].ToUpperInvariant(), p.Day)).ToHashSet();

        (string State, DayReport Report) Classify(Person person, DateOnly date)
        {
            var punches = logs[(person.Id, date)].ToArray();
            var shift = shifts[punches.FirstOrDefault()?.ShiftId ?? person.ShiftId];
            var report = Attendance.Calculate(person.Id, date, shift, punches, now);
            var state = punches.Length > 0 ? date == today && punches[^1].CheckIn ? "In" : "Out" :
                date < starts[person.Id] ? "Not started" :
                leave[person.Id].Any(a => a.From <= date && a.To >= date) ? "On leave" :
                holidays[date].Any(h => Same(h.Company, person.Company)) ? "Holiday" :
                date == today && now.ToOffset(Offset).DateTime <= date.ToDateTime(shift.Start).AddMinutes(shift.GraceMinutes) ? "Not due yet" :
                date < today && !working.Contains((person.Company.ToUpperInvariant(), date)) ? "Not recorded" : "Absent";
            return (state, report);
        }

        var order = new[] { "In", "Out", "Absent", "On leave", "Not due yet", "Holiday", "Not started" };
        var list = staff.Select(person =>
        {
            var (state, report) = Classify(person, today);
            return new DashboardPerson(person.Id, person.Name, person.Department, state, report.Late, report.Punches.FirstOrDefault()?.At,
                report.Punches.LastOrDefault(p => !p.CheckIn)?.At, report.WorkedMinutes);
        }).OrderBy(p => Array.IndexOf(order, p.State)).ThenBy(p => p.Name).ToArray();
        int Count(string state) => list.Count(p => p.State == state);
        var figures = new DashboardToday(Count("In") + Count("Out"), list.Count(p => p.Late), Count("On leave"), Count("Absent"),
            Count("Not due yet"), Count("Holiday"), Count("In"), list);
        if (!trend) return (figures, null);

        var days = Enumerable.Range(0, TrendDays).Select(index => from.AddDays(index)).Select(date =>
        {
            var results = staff.Select(person => Classify(person, date)).ToArray();
            var present = results.Count(r => r.Report.Punches.Length > 0);
            var late = results.Count(r => r.Report.Late);
            var holiday = holidays[date].FirstOrDefault(h => staff.Any(p => Same(p.Company, h.Company)))?.Name;
            return new DashboardTrendDay(date, present - late, late, results.Count(r => r.State == "On leave"),
                results.Count(r => r.State == "Absent"), results.Any(r => r.State is "In" or "Out" or "On leave" or "Absent"), holiday);
        }).ToArray();
        return (figures, days);
    }

    /// <summary>The bulk form of <see cref="Attendance.AttendanceStartDate"/>: nobody is absent before they started.</summary>
    private async Task<Dictionary<int, DateOnly>> StartDates(Person[] staff, DateOnly today)
    {
        var first = staff.Any(p => p.Joined == null)
            ? await db.Set<Punch>().GroupBy(p => p.EmployeeId).Select(g => new { g.Key, Id = g.Min(p => p.Id) })
                .Join(db.Set<Punch>(), g => g.Id, p => p.Id, (g, p) => new { g.Key, p.Day }).ToDictionaryAsync(g => g.Key, g => g.Day)
            : [];
        var enrolled = first.Count == 0 && staff.All(p => p.Joined != null) ? []
            : await db.Set<FaceAudit>().Where(a => a.Action == "Enrollment").GroupBy(a => a.EmployeeId)
                .Select(g => new { g.Key, At = g.Min(a => a.AtUtc) }).ToDictionaryAsync(g => g.Key, g => g.At);
        return staff.ToDictionary(p => p.Id, p =>
        {
            if (p.Joined is { } joined) return joined;
            DateOnly? enrollment = enrolled.TryGetValue(p.Id, out var at) ? Local(Utc(at)) : p.Enrolled is { } saved ? Local(Utc(saved)) : null;
            DateOnly? punch = first.TryGetValue(p.Id, out var day) ? day : null;
            return punch < enrollment ? punch.Value : enrollment ?? punch ?? today;
        });
    }

    private async Task<(DashboardApproval[], int)> Approvals(DashboardAccess access, Dictionary<int, Person> scope)
    {
        var items = new List<DashboardApproval>();
        if (access.Attendance)
        {
            var requests = await db.Set<AttendanceRequest>().AsNoTracking().Where(r => r.Status == "Pending").ToListAsync();
            items.AddRange(from r in requests where scope.ContainsKey(r.EmployeeId)
                select new DashboardApproval("request", r.Id, scope[r.EmployeeId].Name,
                    r.Type switch { "MissedPunch" => "Missed punch", "WorkFromHome" => "Work from home", _ => r.Type } + $" · {r.RequestDate:dd MMM}",
                    r.Reason, r.SubmittedUtc, access.ApproveAttendance, null));
            var corrections = await (from c in db.Set<AttendanceCorrection>().AsNoTracking()
                                     join p in db.Set<Punch>() on c.PunchId equals p.Id
                                     where c.Status == "Pending"
                                     select new { c.Id, p.EmployeeId, c.CorrectedAt, c.CorrectedCheckIn, c.Reason, c.RequestedUtc }).ToListAsync();
            items.AddRange(from c in corrections where scope.ContainsKey(c.EmployeeId)
                select new DashboardApproval("correction", c.Id, scope[c.EmployeeId].Name,
                    $"Correct {(c.CorrectedCheckIn ? "clock-in" : "clock-out")} to {c.CorrectedAt.ToOffset(Offset):dd MMM, HH:mm}",
                    c.Reason, c.RequestedUtc, access.ApproveAttendance, null));
        }
        if (access.Leave)
        {
            var leave = await (from a in db.Set<LeaveApplication>().AsNoTracking()
                               join t in db.Set<LeaveType>() on a.LeaveTypeId equals t.Id
                               where a.Status == "Pending"
                               select new { a.Id, a.EmployeeId, Type = t.Name, a.StartDate, a.EndDate, a.RequestedDays, a.Reason, a.SubmittedUtc }).ToListAsync();
            var levels = (await (from step in db.Set<LeaveApproval>().AsNoTracking()
                                 join a in db.Set<LeaveApplication>() on step.ApplicationId equals a.Id
                                 where a.Status == "Pending" && step.Status == "Pending"
                                 select new { step.ApplicationId, step.Level, step.ApproverId }).ToListAsync()).ToLookup(s => s.ApplicationId);
            foreach (var a in leave.Where(a => scope.ContainsKey(a.EmployeeId)))
            {
                var person = scope[a.EmployeeId];
                var approver = levels[a.Id].OrderBy(s => s.Level).FirstOrDefault()?.ApproverId;
                var blocked = !access.ApproveLeave ? null : person.UserId == access.Actor ? "Your own request" :
                    approver != null && approver != access.Actor ? "Waiting for another approver" : null;
                items.Add(new("leave", a.Id, person.Name, $"{a.Type} · {a.StartDate:dd MMM}" +
                    (a.EndDate == a.StartDate ? "" : $" – {a.EndDate:dd MMM}") + $" ({a.RequestedDays:0.##} {(a.RequestedDays == 1 ? "day" : "days")})",
                    a.Reason, a.SubmittedUtc, access.ApproveLeave && blocked == null, blocked));
            }
        }
        return (items.OrderByDescending(i => i.CanDecide).ThenBy(i => i.At).Take(ApprovalSize).ToArray(), items.Count);
    }

    private async Task<DashboardEvent[]> Upcoming(DashboardAccess access, Person[] active, string? company, DateOnly today)
    {
        var until = today.AddDays(90);
        var holidays = await db.Set<Holiday>().AsNoTracking().Where(h => h.Active && h.HolidayDate >= today && h.HolidayDate <= until).ToListAsync();
        var several = holidays.Select(h => h.Company).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        var events = holidays.Where(h => company == null || Same(h.Company, company)).Select(h => new DashboardEvent("holiday", h.HolidayDate, h.Name,
            string.Join(" · ", new[] { h.Restricted ? "Optional holiday" : "Holiday", several && company == null ? h.Company : null }.OfType<string>()))).ToList();
        if (access.Employees)
        {
            var soon = today.AddDays(30);
            foreach (var p in active)
            {
                if (p.BirthDate is { } born && Next(born, today) is var birthday && birthday <= soon) events.Add(new("birthday", birthday, p.Name, "Birthday"));
                if (p.Joined is { } joined && Next(joined, today) is var date && date <= soon && date.Year > joined.Year)
                {
                    var years = date.Year - joined.Year;
                    events.Add(new("anniversary", date, p.Name, $"{years} {(years == 1 ? "year" : "years")} with the company"));
                }
            }
        }
        return events.OrderBy(e => e.Day).ThenBy(e => e.Title).Take(ListSize).ToArray();
    }

    /// <summary>The next occurrence of a yearly date; 29 February falls on the 28th in other years.</summary>
    public static DateOnly Next(DateOnly date, DateOnly today)
    {
        DateOnly In(int year) => new(year, date.Month, Math.Min(date.Day, DateTime.DaysInMonth(year, date.Month)));
        return In(today.Year) < today ? In(today.Year + 1) : In(today.Year);
    }

    private async Task<DashboardActivity[]> Activity(DashboardAccess access, Dictionary<int, Person> scope, bool filtered)
    {
        var ids = scope.Keys.ToList();
        var items = new List<DashboardActivity>();
        void Add(string kind, int employee, string text, DateTimeOffset at)
        {
            if (scope.TryGetValue(employee, out var person)) items.Add(new(kind, person.Name, text, at));
        }
        if (access.Attendance)
        {
            foreach (var p in await db.Set<Punch>().AsNoTracking().Where(p => !filtered || ids.Contains(p.EmployeeId)).OrderByDescending(p => p.Id)
                .Take(ListSize).Select(p => new { p.EmployeeId, p.CheckIn, p.At, p.DistanceMeters }).ToListAsync())
                Add("attendance", p.EmployeeId, (p.CheckIn ? "Clocked in" : "Clocked out") + (p.DistanceMeters == -1 ? " (manual entry)" : ""), p.At);
            foreach (var r in await db.Set<AttendanceRequest>().AsNoTracking().Where(r => !filtered || ids.Contains(r.EmployeeId)).OrderByDescending(r => r.Id)
                .Take(ListSize).ToListAsync())
                Add("request", r.EmployeeId, "Sent an attendance request · " + r.Status, r.SubmittedUtc);
        }
        if (access.Leave)
            foreach (var a in await db.Set<LeaveApplication>().AsNoTracking().Where(a => !filtered || ids.Contains(a.EmployeeId)).OrderByDescending(a => a.Id)
                .Take(ListSize).ToListAsync())
                Add("leave", a.EmployeeId, $"Applied for leave from {a.StartDate:dd MMM} · {a.Status}", a.SubmittedUtc);
        if (access.Employees)
            foreach (var e in await db.Set<EmploymentEvent>().AsNoTracking().Where(e => !filtered || ids.Contains(e.EmployeeId)).OrderByDescending(e => e.Id)
                .Take(ListSize).Select(e => new { e.EmployeeId, e.Operation, e.At, Added = e.BeforeJson == null }).ToListAsync())
                Add("employee", e.EmployeeId, e.Operation switch
                {
                    "save" => e.Added ? "Joined the directory" : "Profile updated", "personal-update" => "Personal details updated",
                    "promotions" => "Promotion recorded", "transfers" => "Transfer recorded", "status" => "Status changed",
                    "archive" => "Removed from the directory", "restore" => "Restored to the directory", _ => "Record updated"
                }, Utc(e.At));
        return items.OrderByDescending(i => i.At).Take(ListSize).ToArray();
    }
}
