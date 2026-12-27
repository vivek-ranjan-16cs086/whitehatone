using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>A kind of leave together with its rules, such as "Casual leave, 12 days a year".</summary>
public sealed class LeavePolicy
{
    public int Id { get; set; }
    [MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [MaxLength(100)] public string Name { get; set; } = "";
    /// <summary>Unpaid leave has no yearly limit, so it needs no balance.</summary>
    public bool Paid { get; set; } = true;
    [Precision(6, 1)] public decimal DaysPerYear { get; set; }
    [Precision(6, 1)] public decimal CarryForward { get; set; }
    [Precision(6, 1)] public decimal? MaxDays { get; set; }
    public bool HalfDay { get; set; } = true;
    /// <summary>Whether someone who joins during the year gets only the days for the remaining months.</summary>
    public bool Prorate { get; set; } = true;
    [MaxLength(500)] public string? Description { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>The first year that gives days; earlier years carry nothing forward.</summary>
    public int FromYear { get; set; }
}

public sealed class LeaveRequest
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int PolicyId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool HalfDay { get; set; }
    /// <summary>Working days only: holidays and weekly offs in between are not counted.</summary>
    [Precision(6, 1)] public decimal Days { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "Pending";
    [MaxLength(255)] public string SubmittedBy { get; set; } = "";
    public DateTime SubmittedUtc { get; set; }
    [MaxLength(255)] public string? DecidedBy { get; set; }
    public DateTime? DecidedUtc { get; set; }
}

/// <summary>Days added to or taken from a balance by hand, for example the opening balance.</summary>
public sealed class LeaveAdjustment
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int PolicyId { get; set; }
    public int Year { get; set; }
    [Precision(6, 1)] public decimal Days { get; set; }
    [MaxLength(300)] public string Reason { get; set; } = "";
    [MaxLength(255)] public string Actor { get; set; } = "";
    public DateTime AtUtc { get; set; }
}

/// <summary>A dated holiday, or a weekday that is off every week.</summary>
public sealed class Holiday
{
    public const string Public = "Public holiday", Optional = "Optional holiday", Weekly = "Weekly off";
    public static readonly string[] Kinds = [Public, Optional, Weekly];
    public int Id { get; set; }
    [MaxLength(100)] public string Company { get; set; } = "WhitehatOne";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = Public;
    public DateOnly? Day { get; set; }
    /// <summary>0 is Sunday, as in <see cref="DayOfWeek"/>.</summary>
    public int? Weekday { get; set; }
}

public sealed record LeaveInput(int? EmployeeId, int? PolicyId, DateOnly? StartDate, DateOnly? EndDate, bool HalfDay, string? Reason);
/// <summary>Left is null when the leave has no limit.</summary>
public sealed record LeaveBalance(int EmployeeId, string Employee, string Department, int PolicyId, string Policy,
    decimal Entitled, decimal Carried, decimal Adjusted, decimal Used, decimal Pending, decimal? Left, string Company = "");

public sealed class LeaveService(Accounts db, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromMinutes(330)).DateTime);
    private static void Require(bool valid, string message) { if (!valid) throw new AttendanceError(message); }
    private static string Text(decimal days) => days.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + (days == 1 ? " day" : " days");

    /// <summary>Rules and holidays stored under this name apply to all companies.</summary>
    public const string Shared = "WhitehatOne";
    public static string Label(string company) => company == Shared ? "All companies" : company;

    /// <summary>The names whose rules apply to each employee: the company they work at first, then the shared one.</summary>
    private static async Task<Dictionary<int, string[]>> CompaniesOf(Accounts db, int? employeeId = null) =>
        (await (from e in db.Set<Employee>().AsNoTracking()
                where employeeId == null || e.Id == employeeId
                join o in db.Set<Office>() on e.OfficeId equals o.Id into offices
                from o in offices.DefaultIfEmpty()
                join c in db.Set<EmployeeCompany>() on e.Id equals c.EmployeeId into companies
                from c in companies.DefaultIfEmpty()
                select new { e.Id, Site = o == null ? null : o.Name, Tag = c == null ? null : c.Company }).ToListAsync())
        .ToDictionary(e => e.Id, e => new[] { e.Site ?? Shared, e.Tag ?? Shared });

    public async Task<List<string>> CompaniesOf(int employeeId) => [..(await CompaniesOf(db, employeeId)).GetValueOrDefault(employeeId, [Shared])];

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    /// <summary>A leave type of the company itself replaces the shared one of the same name.</summary>
    private static LeavePolicy[] Applying(List<LeavePolicy> policies, string[] companies)
    {
        var own = policies.Where(p => Same(p.Company, companies[0])).ToArray();
        return [..own.Concat(policies.Where(p => Same(p.Company, companies[1]) && !own.Any(o => Same(o.Name, p.Name)))).OrderBy(p => p.Name)];
    }

    /// <summary>The leave types of every employee, or of one.</summary>
    public async Task<Dictionary<int, LeavePolicy[]>> PoliciesOf(int? employeeId = null)
    {
        var policies = await db.Set<LeavePolicy>().AsNoTracking().ToListAsync();
        return (await CompaniesOf(db, employeeId)).ToDictionary(e => e.Key, e => Applying(policies, e.Value));
    }

    public Task<Employee?> Own(string userId) => db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == userId);

    /// <summary>Why somebody without punches was not expected at work on a day, or null. Optional holidays are ordinary working days.</summary>
    public static async Task<Func<int, DateOnly, string?>> DaysOff(Accounts db, DateOnly from, DateOnly to, int? employeeId = null)
    {
        try
        {
            var leave = (await db.Set<LeaveRequest>().AsNoTracking().Where(r => r.Status == "Approved" && r.StartDate <= to && r.EndDate >= from &&
                (employeeId == null || r.EmployeeId == employeeId)).Select(r => new { r.EmployeeId, r.StartDate, r.EndDate, r.HalfDay }).ToListAsync()).ToLookup(r => r.EmployeeId);
            var holidays = (await db.Set<Holiday>().AsNoTracking().Where(h => h.Kind != Holiday.Optional && (h.Day == null || h.Day >= from && h.Day <= to)).ToListAsync())
                .ToLookup(h => h.Company, StringComparer.OrdinalIgnoreCase);
            var companies = holidays.Count == 0 ? [] : await CompaniesOf(db, employeeId);
            return (employee, day) =>
            {
                var off = companies.GetValueOrDefault(employee, [Shared]).Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(c => holidays[c]).Where(h => Falls(h, day)).ToArray();
                if (off.Any(h => h.Day != null)) return "Holiday";
                if (off.Length > 0) return Holiday.Weekly;
                return leave[employee].FirstOrDefault(r => r.StartDate <= day && r.EndDate >= day) is { } taken ? taken.HalfDay ? "Half-day leave" : "On leave" : null;
            };
        }
        // Attendance keeps working when the leave tables have not been added to the database yet.
        catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { return (_, _) => null; }
    }

    private static bool Falls(Holiday holiday, DateOnly day) => holiday.Day == day || holiday.Day == null && holiday.Weekday == (int)day.DayOfWeek;

    /// <summary>Balances of one year. They are always calculated from the policy, adjustments and requests, so they cannot drift.</summary>
    public async Task<LeaveBalance[]> Balances(int year, int? employeeId = null, int? exceptRequest = null)
    {
        var policies = await db.Set<LeavePolicy>().AsNoTracking().ToListAsync();
        var companies = await CompaniesOf(db, employeeId);
        // Days are counted by the name of the leave type, so they stay used when a company gets its own rules or somebody changes company.
        var names = policies.ToDictionary(p => p.Id, p => p.Name.ToUpperInvariant());
        var staff = await (from e in db.Set<Employee>().AsNoTracking()
                           where (employeeId == null || e.Id == employeeId) && (employeeId != null ||
                               !db.UserClaims.Any(c => c.UserId == e.UserId && c.ClaimType == "whitehatone:removed-employee"))
                           join d in db.Set<EmployeeDetails>() on e.Id equals d.EmployeeId into details
                           from d in details.DefaultIfEmpty()
                           orderby e.Name
                           select new { e.Id, e.Name, e.Department, Joined = d == null ? null : d.Joined }).ToListAsync();
        var requests = (await db.Set<LeaveRequest>().AsNoTracking().Where(r => (r.Status == "Approved" || r.Status == "Pending") && r.Id != exceptRequest &&
            (employeeId == null || r.EmployeeId == employeeId)).Select(r => new { r.EmployeeId, r.PolicyId, r.StartDate, r.Days, r.Status }).ToListAsync())
            .ToLookup(r => (r.EmployeeId, names[r.PolicyId], r.StartDate.Year));
        var adjustments = (await db.Set<LeaveAdjustment>().AsNoTracking().Where(a => employeeId == null || a.EmployeeId == employeeId).ToListAsync())
            .ToLookup(a => (a.EmployeeId, names[a.PolicyId], a.Year), a => a.Days);
        var result = new List<LeaveBalance>();
        foreach (var person in staff.Where(p => p.Joined == null || p.Joined.Value.Year <= year))
            foreach (var policy in Applying(policies, companies[person.Id]))
            {
                var name = names[policy.Id];
                var start = policies.Where(p => companies[person.Id].Any(c => Same(c, p.Company)) && Same(p.Name, policy.Name)).Min(p => p.FromYear);
                decimal entitled = 0, carried = 0, adjusted = 0, used = 0, pending = 0, left = 0;
                var first = Math.Min(year, Math.Max(start, person.Joined?.Year ?? 0));
                for (var y = first; y <= year; y++)
                {
                    carried = y == first ? 0 : Math.Min(policy.CarryForward, Math.Max(0, left));
                    entitled = !policy.Paid || y < start ? 0 : policy.DaysPerYear;
                    if (policy.Prorate && person.Joined is { } joined && joined.Year == y) entitled = Math.Floor(entitled * (13 - joined.Month) / 12 * 2) / 2;
                    adjusted = adjustments[(person.Id, name, y)].Sum();
                    used = requests[(person.Id, name, y)].Where(r => r.Status == "Approved").Sum(r => r.Days);
                    pending = requests[(person.Id, name, y)].Where(r => r.Status == "Pending").Sum(r => r.Days);
                    left = carried + entitled + adjusted - used - pending;
                }
                if (policy.Active || used + pending + adjusted != 0)
                    result.Add(new(person.Id, person.Name, person.Department, policy.Id, policy.Name, entitled, carried, adjusted, used, pending, policy.Paid ? left : null, companies[person.Id][0]));
            }
        return [..result];
    }

    /// <summary>Checks a request against the policy, the holidays, other requests and the balance, and counts its days.</summary>
    private async Task Check(LeaveRequest r, bool deciding)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == r.EmployeeId);
        Require(employee != null && !await Workforce.Disabled(db, employee.UserId), "Choose an active employee.");
        var companies = await CompaniesOf(r.EmployeeId);
        var kind = await db.Set<LeavePolicy>().Where(p => p.Id == r.PolicyId).Select(p => p.Name).SingleOrDefaultAsync();
        // A request that is already waiting is decided by the rules that apply now, under the same name.
        var policy = kind == null ? null : (await PoliciesOf(r.EmployeeId))[r.EmployeeId].FirstOrDefault(p => Same(p.Name, kind));
        Require(policy != null && (deciding || policy.Id == r.PolicyId && policy.Active), "Choose a leave type of the employee's company.");
        Require(r.EndDate >= r.StartDate, "The end date cannot be before the start date.");
        Require(r.StartDate.Year == r.EndDate.Year, "Leave across two years needs one request per year.");
        Require(deciding || r.StartDate >= Today.AddYears(-1) && r.EndDate <= Today.AddYears(1), "Choose dates within one year from today.");
        var joined = await db.Set<EmployeeDetails>().Where(d => d.EmployeeId == r.EmployeeId).Select(d => d.Joined).SingleOrDefaultAsync();
        Require(joined == null || r.StartDate >= joined, "Leave cannot start before the joining date.");
        Require(!r.HalfDay || policy!.HalfDay, "This leave type does not allow half days.");
        Require(!r.HalfDay || r.StartDate == r.EndDate, "A half day needs the same start and end date.");
        var holidays = await db.Set<Holiday>().AsNoTracking().Where(h => companies.Contains(h.Company) && h.Kind != Holiday.Optional &&
            (h.Day == null || h.Day >= r.StartDate && h.Day <= r.EndDate)).ToListAsync();
        r.Days = 0;
        for (var day = r.StartDate; day <= r.EndDate; day = day.AddDays(1)) if (!holidays.Any(h => Falls(h, day))) r.Days++;
        Require(r.Days > 0, "These dates are already holidays or weekly offs.");
        if (r.HalfDay) r.Days = 0.5m;
        Require(policy!.MaxDays is not { } longest || r.Days <= longest, $"{policy.Name} allows at most {Text(policy.MaxDays ?? 0)} at a time.");
        Require(!await db.Set<LeaveRequest>().AnyAsync(o => o.Id != r.Id && o.EmployeeId == r.EmployeeId && (o.Status == "Approved" || o.Status == "Pending") &&
            o.StartDate <= r.EndDate && o.EndDate >= r.StartDate), "There is already a leave request for these dates.");
        if (!policy.Paid) return;
        var left = (await Balances(r.StartDate.Year, r.EmployeeId, r.Id)).FirstOrDefault(b => b.PolicyId == policy.Id)?.Left ?? 0;
        Require(r.Days <= left, $"This request needs {Text(r.Days)}, but only {Text(Math.Max(0, left))} of {policy.Name} {(left == 1 ? "is" : "are")} left in {r.StartDate.Year}.");
    }

    public async Task<LeaveRequest> Save(string actor, int id, LeaveInput input)
    {
        Require(input is { EmployeeId: not null, PolicyId: not null, StartDate: not null, EndDate: not null }, "Choose the employee, the leave type and both dates.");
        Require(!string.IsNullOrWhiteSpace(input.Reason) && input.Reason.Trim().Length <= 500, "Enter a reason of at most 500 characters.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var request = id == 0 ? new LeaveRequest { SubmittedBy = actor, SubmittedUtc = clock.GetUtcNow().UtcDateTime } : await Find(id);
        Require(request.Status == "Pending", "Only pending requests can be edited.");
        (request.EmployeeId, request.PolicyId, request.StartDate, request.EndDate, request.HalfDay, request.Reason) =
            (input.EmployeeId!.Value, input.PolicyId!.Value, input.StartDate!.Value, input.EndDate!.Value, input.HalfDay, input.Reason!.Trim());
        await Check(request, false);
        if (id == 0) db.Add(request);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return request;
    }

    private async Task<LeaveRequest> Find(int id) =>
        await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == id) ?? throw new AttendanceError("This leave request no longer exists.");

    /// <summary>Only a Super Admin may decide their own request; everyone else needs a colleague for that.</summary>
    public async Task Decide(string actor, bool superAdmin, int id, string decision)
    {
        Require(decision is "Approved" or "Rejected" or "Cancelled", "Choose Approve, Reject or Cancel.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var request = await Find(id);
        Require(superAdmin || (await Own(actor))?.Id != request.EmployeeId, "Somebody else has to decide your own leave.");
        Require(request.Status == (decision == "Cancelled" ? "Approved" : "Pending"), decision == "Cancelled" ? "Only approved leave can be cancelled." : "This request was already decided.");
        if (decision == "Approved") await Check(request, true);
        (request.Status, request.DecidedBy, request.DecidedUtc) = (decision, actor, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task Withdraw(string actor, int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var request = await Find(id);
        Require((await Own(actor))?.Id == request.EmployeeId, "This leave request no longer exists.");
        Require(request.Status == "Pending", "Only pending requests can be cancelled. Ask HR to cancel approved leave.");
        (request.Status, request.DecidedBy, request.DecidedUtc) = ("Cancelled", actor, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task Adjust(string actor, int employeeId, int policyId, int year, decimal days, string? reason)
    {
        Require(days != 0 && Math.Abs(days) <= 366 && days * 2 == Math.Truncate(days * 2), "Enter the days to add or take away, in steps of 0.5.");
        Require(year >= Today.Year - 1 && year <= Today.Year + 1, "Choose last year, this year or next year.");
        Require(!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 300, "Enter a reason of at most 300 characters.");
        Require((await PoliciesOf(employeeId)).GetValueOrDefault(employeeId, []).Any(p => p.Id == policyId && p.Paid),
            "Choose an employee and a paid leave type of the same company.");
        db.Add(new LeaveAdjustment { EmployeeId = employeeId, PolicyId = policyId, Year = year, Days = days, Reason = reason!.Trim(), Actor = actor, AtUtc = clock.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync();
    }

    public async Task SavePolicy(int id, LeavePolicy input)
    {
        static bool Days(decimal value) => value is >= 0 and <= 366 && value * 2 == Math.Truncate(value * 2);
        var name = input.Name?.Trim() ?? "";
        Require(name.Length is > 0 and <= 100, "Enter a name of at most 100 characters.");
        Require(Days(input.DaysPerYear) && Days(input.CarryForward) && Days(input.MaxDays ?? 0), "Enter days between 0 and 366, in steps of 0.5.");
        Require(!input.Paid || input.DaysPerYear > 0, "Enter the days per year for paid leave.");
        Require(input.MaxDays is null or > 0, "Leave the longest request empty for no limit.");
        Require(!(input.Description?.Length > 500), "Use at most 500 characters for the description.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var policy = id == 0 ? new LeavePolicy { Company = input.Company, FromYear = Today.Year } :
            await db.Set<LeavePolicy>().SingleOrDefaultAsync(p => p.Id == id) ?? throw new AttendanceError("This leave policy no longer exists.");
        Require(!await db.Set<LeavePolicy>().AnyAsync(p => p.Id != id && p.Company == policy.Company && p.Name == name), "This name is already in use in this company.");
        (policy.Name, policy.Paid, policy.DaysPerYear, policy.CarryForward) = (name, input.Paid, input.Paid ? input.DaysPerYear : 0, input.Paid ? input.CarryForward : 0);
        (policy.MaxDays, policy.HalfDay, policy.Prorate, policy.Active) = (input.MaxDays, input.HalfDay, input.Prorate, input.Active);
        policy.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        if (id == 0) db.Add(policy);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task SaveHoliday(int id, Holiday input)
    {
        Require(Holiday.Kinds.Contains(input.Kind), "Choose the type of holiday.");
        var weekly = input.Kind == Holiday.Weekly;
        Require(weekly ? input.Weekday is >= 0 and <= 6 : input.Day != null, weekly ? "Choose the weekday." : "Choose the date.");
        var name = weekly ? ((DayOfWeek)input.Weekday!.Value).ToString() : input.Name?.Trim() ?? "";
        Require(name.Length is > 0 and <= 120, "Enter a name of at most 120 characters.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var holiday = id == 0 ? new Holiday() : await db.Set<Holiday>().SingleOrDefaultAsync(h => h.Id == id) ?? throw new AttendanceError("This holiday no longer exists.");
        DateOnly? day = weekly ? null : input.Day;
        int? weekday = weekly ? input.Weekday : null;
        Require(!await db.Set<Holiday>().AnyAsync(h => h.Id != id && h.Company == input.Company && h.Day == day && h.Weekday == weekday), "This day is already in the calendar of this company.");
        (holiday.Company, holiday.Name, holiday.Kind, holiday.Day, holiday.Weekday) = (input.Company, name, input.Kind, day, weekday);
        if (id == 0) db.Add(holiday);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
