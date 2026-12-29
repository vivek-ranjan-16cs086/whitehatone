using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>Read-only figures for the dashboard. Day results come from <see cref="Attendance.Calculate"/>, as in the reports.</summary>
public sealed class DashboardService(Accounts db, AccessPolicy policy, TimeProvider clock)
{
    private const int TrendDays = 30, ListSize = 12, ApprovalSize = 20;
    private static readonly TimeSpan Offset = TimeSpan.FromMinutes(330);

    private sealed record Person(int Id, string UserId, string Name, string Department, int OfficeId, int ShiftId,
        string Site, DateOnly? Joined, DateOnly? BirthDate, DateTime? Enrolled);

    private static DateOnly Local(DateTimeOffset time) => DateOnly.FromDateTime(time.ToOffset(Offset).DateTime);
    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    public async Task<RoleDashboardSummary> Load(DashboardAccess access, string? company, string? department, bool trend)
    {
        var now = clock.GetUtcNow();
        var today = Local(now);
        var offices = await db.Set<Office>().AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Name);
        var everyone = await (from e in db.Set<Employee>().AsNoTracking()
                              join d in db.Set<EmployeeDetails>() on e.Id equals d.EmployeeId into details
                              from d in details.DefaultIfEmpty()
                              select new { e.Id, e.UserId, e.Name, e.Department, e.OfficeId, e.ShiftId,
                                  Joined = d == null ? null : d.Joined, BirthDate = d == null ? null : d.BirthDate,
                                  Enrolled = d == null ? null : d.EnrolledUtc }).ToListAsync();
        var people = everyone.Select(e => new Person(e.Id, e.UserId, e.Name, e.Department.Trim(), e.OfficeId, e.ShiftId,
            offices.GetValueOrDefault(e.OfficeId, "Not set"), e.Joined, e.BirthDate, e.Enrolled)).ToArray();
        var claims = await db.UserClaims.Where(c => c.ClaimType == "whitehatone:removed-employee" ||
            c.ClaimType == "whitehatone:inactive-employee").Select(c => new { c.UserId, c.ClaimType }).ToListAsync();
        var removed = claims.Where(c => c.ClaimType == "whitehatone:removed-employee").Select(c => c.UserId).ToHashSet();
        var deactivated = claims.Where(c => c.ClaimType == "whitehatone:inactive-employee").Select(c => c.UserId).ToHashSet();
        // Deleted employees stay in history but are not part of the headcount; deactivated ones are "inactive".
        var current = people.Where(p => !removed.Contains(p.UserId) || deactivated.Contains(p.UserId)).ToArray();

        company = string.IsNullOrWhiteSpace(company) ? null : company.Trim();
        department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        bool InCompany(Person p) => company == null || Same(p.Site, company);
        bool InScope(Person p) => InCompany(p) && (department == null || Same(p.Department, department));
        var filters = new DashboardFilters(Names(current.Select(p => p.Site)), Names(current.Where(InCompany).Select(p => p.Department)));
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
            departments = Groups(p => p.Department.Length == 0 ? "Not set" : p.Department);
            branches = Groups(p => p.Site);
        }
        var (approvals, waiting) = await Approvals(access, inScope);
        return new(now, filters,
            access.Employees ? new(scoped.Length, active.Length, scoped.Length - active.Length) : null,
            day, days, departments, branches, approvals, waiting,
            access.Employees ? Upcoming(active, today) : [],
            await Activity(access, inScope, filtered));
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string[] Names(IEnumerable<string> values) => values.Where(v => v.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private async Task<(DashboardToday, DashboardTrendDay[]?)> AttendanceFigures(Person[] staff, Person[] everyone,
        DateTimeOffset now, DateOnly today, bool trend)
    {
        var from = trend ? today.AddDays(1 - TrendDays) : today;
        var shifts = await db.Set<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id);
        // Selecting the columns keeps the stored punch photos out of memory.
        var rows = await db.Set<Punch>().AsNoTracking().Where(p => p.Day >= from && p.Day <= today).OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.EmployeeId, p.Day, p.CheckIn, p.At, p.DistanceMeters, p.OfficeId, p.ShiftId }).ToListAsync();
        var logs = PunchReviews.ByDay(rows.Select(p => new Punch(p.EmployeeId, p.Day, p.CheckIn, p.At, p.DistanceMeters, Guid.Empty, p.OfficeId, p.ShiftId) { Id = p.Id }),
            await PunchReviews.Load(db, from, today));
        var starts = await StartDates(staff, today);
        var companies = everyone.ToDictionary(p => p.Id, p => p.Site);
        var off = await LeaveService.DaysOff(db, from, today);
        var working = rows.Where(p => companies.ContainsKey(p.EmployeeId)).Select(p => (companies[p.EmployeeId].ToUpperInvariant(), p.Day)).ToHashSet();

        (string State, DayReport Report) Classify(Person person, DateOnly date)
        {
            var punches = logs[(person.Id, date)].ToArray();
            var shift = shifts[punches.FirstOrDefault()?.ShiftId ?? person.ShiftId];
            var report = Attendance.Calculate(person.Id, date, shift, punches, now);
            var state = punches.Length > 0 ? date == today && punches[^1].CheckIn ? "In" : "Out" :
                date < starts[person.Id] ? "Not started" :
                off(person.Id, date) is { } reason ? reason == "Half-day leave" ? "On leave" : reason :
                date == today && now.ToOffset(Offset).DateTime <= date.ToDateTime(shift.Start).AddMinutes(shift.GraceMinutes) ? "Not due yet" :
                date < today && !working.Contains((person.Site.ToUpperInvariant(), date)) ? "Not recorded" : "Absent";
            return (state, report);
        }

        var order = new[] { "In", "Out", "Absent", "Not due yet", "On leave", "Holiday", Holiday.Weekly, "Not started" };
        var list = staff.Select(person =>
        {
            var (state, report) = Classify(person, today);
            return new DashboardPerson(person.Id, person.Name, person.Department, state, report.Late, report.Punches.FirstOrDefault()?.At,
                report.Punches.LastOrDefault(p => !p.CheckIn)?.At, report.WorkedMinutes);
        }).OrderBy(p => Array.IndexOf(order, p.State)).ThenBy(p => p.Name).ToArray();
        int Count(string state) => list.Count(p => p.State == state);
        var figures = new DashboardToday(Count("In") + Count("Out"), list.Count(p => p.Late), Count("Absent"),
            Count("Not due yet"), Count("In"), list);
        if (!trend) return (figures, null);

        var days = Enumerable.Range(0, TrendDays).Select(index => from.AddDays(index)).Select(date =>
        {
            var results = staff.Select(person => Classify(person, date)).ToArray();
            var present = results.Count(r => r.Report.Punches.Length > 0);
            var late = results.Count(r => r.Report.Late);
            return new DashboardTrendDay(date, present - late, late,
                results.Count(r => r.State == "Absent"), results.Any(r => r.State is "In" or "Out" or "Absent"));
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
                    r.Reason, r.SubmittedUtc, access.ApproveAttendance));
            var corrections = await (from c in db.Set<AttendanceCorrection>().AsNoTracking()
                                     join p in db.Set<Punch>() on c.PunchId equals p.Id
                                     where c.Status == "Pending"
                                     select new { c.Id, p.EmployeeId, c.CorrectedAt, c.CorrectedCheckIn, c.Reason, c.RequestedUtc }).ToListAsync();
            items.AddRange(from c in corrections where scope.ContainsKey(c.EmployeeId)
                select new DashboardApproval("correction", c.Id, scope[c.EmployeeId].Name,
                    $"Correct {(c.CorrectedCheckIn ? "clock-in" : "clock-out")} to {c.CorrectedAt.ToOffset(Offset):dd MMM, HH:mm}",
                    c.Reason, c.RequestedUtc, access.ApproveAttendance));
            try
            {
                var punches = await db.Set<PunchReview>().AsNoTracking().Where(r => r.Status == "Pending")
                    .Select(r => new { r.Id, r.Punch.EmployeeId, r.Punch.CheckIn, r.Punch.At, r.Reason }).ToListAsync();
                items.AddRange(from r in punches where scope.ContainsKey(r.EmployeeId)
                    select new DashboardApproval("punch", r.Id, scope[r.EmployeeId].Name,
                        $"{(r.CheckIn ? "Clock-in" : "Clock-out")} at {r.At.ToOffset(Offset):dd MMM, HH:mm}", r.Reason, r.At,
                        access.ApproveAttendance && (access.SuperAdmin || scope[r.EmployeeId].UserId != access.Actor)));
            }
            catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
        }
        if (access.Leave)
            try
            {
                var requests = await (from r in db.Set<LeaveRequest>().AsNoTracking()
                                      join p in db.Set<LeavePolicy>() on r.PolicyId equals p.Id
                                      where r.Status == "Pending"
                                      select new { r.Id, r.EmployeeId, p.Name, r.Days, r.StartDate, r.Reason, r.SubmittedUtc }).ToListAsync();
                items.AddRange(from r in requests where scope.ContainsKey(r.EmployeeId)
                    select new DashboardApproval("leave", r.Id, scope[r.EmployeeId].Name,
                        $"{r.Name}, {r.Days:0.#} {(r.Days == 1 ? "day" : "days")} from {r.StartDate:dd MMM}", r.Reason, Utc(r.SubmittedUtc),
                        access.DecideLeave && (access.SuperAdmin || scope[r.EmployeeId].UserId != access.Actor)));
            }
            catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
        return (items.OrderByDescending(i => i.CanDecide).ThenBy(i => i.At).Take(ApprovalSize).ToArray(), items.Count);
    }

    private static DashboardEvent[] Upcoming(Person[] active, DateOnly today)
    {
        var events = new List<DashboardEvent>();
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
