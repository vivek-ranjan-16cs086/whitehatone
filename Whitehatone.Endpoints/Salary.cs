using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>How one company splits a salary and what it deducts. Zero percent or an empty amount means "not used".</summary>
public sealed class SalaryRule
{
    public int Id { get; set; }
    [MaxLength(100)] public string Company { get; set; } = "";
    /// <summary>Basic pay as a share of the monthly salary; HRA as a share of the basic pay. The rest is the special allowance.</summary>
    [Precision(5, 2)] public decimal BasicPercent { get; set; } = 50;
    [Precision(5, 2)] public decimal HraPercent { get; set; } = 40;
    [Precision(5, 2)] public decimal PfPercent { get; set; }
    /// <summary>The highest basic pay that provident fund is calculated on.</summary>
    [Precision(12, 2)] public decimal? PfCeiling { get; set; }
    [Precision(5, 2)] public decimal EsiPercent { get; set; }
    /// <summary>ESI applies only up to this monthly salary.</summary>
    [Precision(12, 2)] public decimal? EsiLimit { get; set; }
    [Precision(12, 2)] public decimal ProfessionalTax { get; set; }
    /// <summary>Whether days without attendance, leave or holiday are deducted. Unpaid leave is always deducted.</summary>
    public bool DeductAbsence { get; set; } = true;
}

/// <summary>The salary of an employee from a month on. Older rows are the salary history.</summary>
public sealed class EmployeeSalary
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly FromMonth { get; set; }
    [Precision(12, 2)] public decimal Monthly { get; set; }
    [Precision(12, 2)] public decimal IncomeTax { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
}

/// <summary>A one-time amount for one employee in one month.</summary>
public sealed class SalaryAdjustment
{
    public const string Reimbursement = "Reimbursement", Bonus = "Bonus or incentive", Deduction = "Deduction";
    public static readonly string[] Kinds = [Reimbursement, Bonus, Deduction];
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly Month { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = Reimbursement;
    [Precision(12, 2)] public decimal Amount { get; set; }
    [MaxLength(300)] public string Reason { get; set; } = "";
    [MaxLength(255)] public string Actor { get; set; } = "";
    public DateTime AtUtc { get; set; }
}

/// <summary>Money an employee received before pay day. It is taken back from the salary month by month until nothing is left.</summary>
public sealed class SalaryAdvance
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly GivenOn { get; set; }
    [Precision(12, 2)] public decimal Amount { get; set; }
    /// <summary>What is recovered each month, at most.</summary>
    [Precision(12, 2)] public decimal Instalment { get; set; }
    public DateOnly FromMonth { get; set; }
    [MaxLength(300)] public string Reason { get; set; } = "";
    [MaxLength(255)] public string Actor { get; set; } = "";
    public DateTime AtUtc { get; set; }
}

/// <summary>The part of an advance that one payslip takes back.</summary>
public sealed class SalaryRecovery
{
    public int Id { get; set; }
    public int AdvanceId { get; set; }
    public int PayslipId { get; set; }
    [Precision(12, 2)] public decimal Amount { get; set; }
}

public sealed record AdvanceBalance(int Id, int EmployeeId, string Employee, string Company, DateOnly GivenOn, decimal Amount, decimal Instalment,
    DateOnly FromMonth, decimal Recovered, decimal Left, string Reason);

/// <summary>The payroll of one company for one month. A final one no longer changes.</summary>
public sealed class SalaryRun
{
    public const string Draft = "Draft", Final = "Final";
    public int Id { get; set; }
    [MaxLength(100)] public string Company { get; set; } = "";
    public DateOnly Month { get; set; }
    [MaxLength(20)] public string Status { get; set; } = Draft;
    [MaxLength(255)] public string Actor { get; set; } = "";
    public DateTime AtUtc { get; set; }
}

/// <summary>What one employee is paid for one month, stored as calculated so later changes do not alter it.</summary>
public sealed class Payslip
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly Month { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(100)] public string Department { get; set; } = "";
    [MaxLength(100)] public string Designation { get; set; } = "";
    public int MonthDays { get; set; }
    [Precision(6, 1)] public decimal UnpaidDays { get; set; }
    /// <summary>Unpaid days entered by hand; they replace the calculated ones.</summary>
    [Precision(6, 1)] public decimal? UnpaidManual { get; set; }
    [Precision(12, 2)] public decimal Monthly { get; set; }
    [Precision(12, 2)] public decimal Basic { get; set; }
    [Precision(12, 2)] public decimal Hra { get; set; }
    [Precision(12, 2)] public decimal Special { get; set; }
    [Precision(12, 2)] public decimal Reimbursed { get; set; }
    [Precision(12, 2)] public decimal Bonus { get; set; }
    [Precision(12, 2)] public decimal Pf { get; set; }
    [Precision(12, 2)] public decimal Esi { get; set; }
    [Precision(12, 2)] public decimal ProfessionalTax { get; set; }
    [Precision(12, 2)] public decimal IncomeTax { get; set; }
    [Precision(12, 2)] public decimal Other { get; set; }
    [Precision(12, 2)] public decimal Advance { get; set; }
    [Precision(12, 2)] public decimal Net { get; set; }

    public decimal Earned => Basic + Hra + Special;
    public decimal Additions => Reimbursed + Bonus;
    public decimal Deductions => Pf + Esi + ProfessionalTax + IncomeTax + Other + Advance;
}

public sealed class SalaryService(Accounts db, TimeProvider clock)
{
    private static readonly TimeSpan Offset = TimeSpan.FromMinutes(330);
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(Offset).DateTime);
    private static void Require(bool valid, string message) { if (!valid) throw new AttendanceError(message); }
    private static bool Money(decimal value) => value is >= 0 and <= 99_999_999 && value == Math.Round(value, 2);
    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Reads the value of a month field, such as 2026-12.</summary>
    public static DateOnly Month(string? value) => DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.None, out var month) && month.Year is >= 2000 and <= 2100 ? month : throw new AttendanceError("Choose a month.");

    /// <summary>Salaries are generated on the last day of the month, or on the Saturday before when that is a Sunday.</summary>
    public static DateOnly PayDay(DateOnly month)
    {
        var last = new DateOnly(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
        return last.DayOfWeek == DayOfWeek.Sunday ? last.AddDays(-1) : last;
    }

    /// <summary>Generates the drafts of all companies once pay day has come. Runs again for a week, in case the site was not running on the day.
    /// Returns why a company could not be generated.</summary>
    public async Task<string[]> GenerateDue()
    {
        var month = new DateOnly(Today.Year, Today.Month, 1);
        if (Today < PayDay(month)) month = month.AddMonths(-1);
        if (Today > PayDay(month).AddDays(7)) return [];
        var companies = await db.Set<Office>().Where(o => o.Active && !db.Set<SalaryRun>().Any(r => r.Company == o.Name && r.Month == month) &&
            db.Set<Employee>().Any(e => e.OfficeId == o.Id && db.Set<EmployeeSalary>().Any(s => s.EmployeeId == e.Id && s.FromMonth <= month))).Select(o => o.Name).ToListAsync();
        var problems = new List<string>();
        foreach (var company in companies)
            try { await Start("system", company, month); }
            catch (AttendanceError e) { problems.Add($"{company}, {month:MMMM yyyy}: {e.Message}"); db.ChangeTracker.Clear(); }
            // The hourly check and an open page may do this at the same moment; one of them wins.
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                if (!await db.Set<SalaryRun>().AnyAsync(r => r.Company == company && r.Month == month)) throw;
            }
        return [..problems];
    }

    private async Task NotOwn(string actor, bool superAdmin, int employeeId)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId);
        Require(employee != null, "Choose an employee.");
        Require(superAdmin || employee!.UserId != actor, "Somebody else has to change your own salary.");
    }

    private Task<bool> Paid(int employeeId, DateOnly month, bool later = false) => (from s in db.Set<Payslip>() join r in db.Set<SalaryRun>() on s.RunId equals r.Id
        where r.Status == SalaryRun.Final && s.EmployeeId == employeeId && (s.Month == month || later && s.Month > month) select s.Id).AnyAsync();

    public async Task SaveRule(int id, SalaryRule input)
    {
        static bool Percent(decimal value) => value is >= 0 and <= 100;
        Require(input.BasicPercent is > 0 and <= 100 && Percent(input.HraPercent) && Percent(input.PfPercent) && Percent(input.EsiPercent), "Enter percentages between 0 and 100. Basic pay must be more than 0.");
        Require(input.BasicPercent * (100 + input.HraPercent) <= 10_000, "Basic pay and HRA together are more than the whole salary.");
        Require(Money(input.PfCeiling ?? 0) && Money(input.EsiLimit ?? 0) && Money(input.ProfessionalTax), "Enter amounts of 0 or more, with at most two decimals.");
        var rule = id == 0 ? new SalaryRule { Company = input.Company } : await db.Set<SalaryRule>().SingleOrDefaultAsync(r => r.Id == id) ?? throw new AttendanceError("These salary rules no longer exist.");
        Require(id != 0 || await db.Set<Office>().AnyAsync(o => o.Active && o.Name == input.Company), "Choose an active company.");
        Require(id != 0 || !await db.Set<SalaryRule>().AnyAsync(r => r.Company == input.Company), "This company already has salary rules. Edit them instead.");
        (rule.BasicPercent, rule.HraPercent, rule.PfPercent, rule.PfCeiling) = (input.BasicPercent, input.HraPercent, input.PfPercent, input.PfCeiling);
        (rule.EsiPercent, rule.EsiLimit, rule.ProfessionalTax, rule.DeductAbsence) = (input.EsiPercent, input.EsiLimit, input.ProfessionalTax, input.DeductAbsence);
        if (id == 0) db.Add(rule);
        await db.SaveChangesAsync();
    }

    public async Task SaveSalary(string actor, bool superAdmin, int employeeId, DateOnly from, decimal monthly, decimal incomeTax, string? note)
    {
        await NotOwn(actor, superAdmin, employeeId);
        Require(Money(monthly) && monthly > 0 && Money(incomeTax) && incomeTax < monthly, "Enter the monthly salary, and an income tax below it.");
        Require(!(note?.Length > 300), "Use at most 300 characters for the note.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        Require(!await Paid(employeeId, from, true), "The payroll of this month or a later one is already final. Choose a later month.");
        var salary = await db.Set<EmployeeSalary>().SingleOrDefaultAsync(s => s.EmployeeId == employeeId && s.FromMonth == from);
        if (salary == null) db.Add(salary = new EmployeeSalary { EmployeeId = employeeId, FromMonth = from });
        (salary.Monthly, salary.IncomeTax, salary.Note) = (monthly, incomeTax, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>Takes back the latest salary, so the one before it applies again.</summary>
    public async Task DeleteSalary(string actor, bool superAdmin, int employeeId)
    {
        await NotOwn(actor, superAdmin, employeeId);
        var salary = await db.Set<EmployeeSalary>().Where(s => s.EmployeeId == employeeId).OrderByDescending(s => s.FromMonth).FirstOrDefaultAsync();
        Require(salary != null, "This employee has no salary yet.");
        Require(!await Paid(employeeId, salary!.FromMonth, true), "A final payroll already used this salary.");
        db.Remove(salary);
        await db.SaveChangesAsync();
    }

    public async Task SaveAdjustment(string actor, bool superAdmin, int id, int employeeId, DateOnly month, string? kind, decimal amount, string? reason)
    {
        await NotOwn(actor, superAdmin, employeeId);
        Require(SalaryAdjustment.Kinds.Contains(kind), "Choose the type.");
        Require(Money(amount) && amount > 0, "Enter an amount above 0, with at most two decimals.");
        Require(!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 300, "Enter a reason of at most 300 characters.");
        var item = id == 0 ? new SalaryAdjustment() : await Adjustment(actor, superAdmin, id);
        Require(!await Paid(employeeId, month), "The payroll of this month is already final.");
        (item.EmployeeId, item.Month, item.Kind, item.Amount, item.Reason, item.Actor, item.AtUtc) = (employeeId, month, kind!, amount, reason!.Trim(), actor, clock.GetUtcNow().UtcDateTime);
        if (id == 0) db.Add(item);
        await db.SaveChangesAsync();
    }

    private async Task<SalaryAdjustment> Adjustment(string actor, bool superAdmin, int id)
    {
        var item = await db.Set<SalaryAdjustment>().SingleOrDefaultAsync(a => a.Id == id) ?? throw new AttendanceError("This entry no longer exists.");
        await NotOwn(actor, superAdmin, item.EmployeeId);
        Require(!await Paid(item.EmployeeId, item.Month), "The payroll of this month is already final.");
        return item;
    }

    public async Task DeleteAdjustment(string actor, bool superAdmin, int id)
    {
        db.Remove(await Adjustment(actor, superAdmin, id));
        await db.SaveChangesAsync();
    }

    public async Task<AdvanceBalance[]> Advances(int? employeeId = null)
    {
        var recovered = (await (from r in db.Set<SalaryRecovery>() join s in db.Set<Payslip>() on r.PayslipId equals s.Id join run in db.Set<SalaryRun>() on s.RunId equals run.Id
            where run.Status == SalaryRun.Final && (employeeId == null || s.EmployeeId == employeeId) select new { r.AdvanceId, r.Amount }).ToListAsync()).ToLookup(r => r.AdvanceId, r => r.Amount);
        var rows = await (from a in db.Set<SalaryAdvance>().AsNoTracking() join e in db.Set<Employee>() on a.EmployeeId equals e.Id join o in db.Set<Office>() on e.OfficeId equals o.Id
            where employeeId == null || a.EmployeeId == employeeId orderby a.GivenOn descending, a.Id descending select new { a, Employee = e.Name, Company = o.Name }).ToListAsync();
        return [..rows.Select(r => new AdvanceBalance(r.a.Id, r.a.EmployeeId, r.Employee, r.Company, r.a.GivenOn, r.a.Amount, r.a.Instalment, r.a.FromMonth,
            recovered[r.a.Id].Sum(), r.a.Amount - recovered[r.a.Id].Sum(), r.a.Reason))];
    }

    public async Task SaveAdvance(string actor, bool superAdmin, int id, SalaryAdvance input)
    {
        var item = id == 0 ? new SalaryAdvance { EmployeeId = input.EmployeeId } : await db.Set<SalaryAdvance>().SingleOrDefaultAsync(a => a.Id == id) ?? throw new AttendanceError("This advance no longer exists.");
        await NotOwn(actor, superAdmin, item.EmployeeId);
        Require(Money(input.Amount) && input.Amount > 0, "Enter an amount above 0, with at most two decimals.");
        Require(Money(input.Instalment) && input.Instalment > 0 && input.Instalment <= input.Amount, "The monthly instalment must be above 0 and not more than the advance.");
        Require(input.GivenOn.Year >= 2000 && input.GivenOn <= Today, "Choose the date the advance was given, today at the latest.");
        Require(input.FromMonth >= new DateOnly(input.GivenOn.Year, input.GivenOn.Month, 1), "Recovery cannot start before the advance was given.");
        Require(!string.IsNullOrWhiteSpace(input.Reason) && input.Reason.Trim().Length <= 300, "Enter a reason of at most 300 characters.");
        var recovered = id == 0 ? 0 : (await Advances(item.EmployeeId)).Single(a => a.Id == id).Recovered;
        Require(input.Amount >= recovered, $"{recovered:0.00} of this advance is already recovered, so the amount cannot be lower.");
        (item.GivenOn, item.Amount, item.Instalment, item.FromMonth, item.Reason) = (input.GivenOn, input.Amount, input.Instalment, input.FromMonth, input.Reason.Trim());
        (item.Actor, item.AtUtc) = (actor, clock.GetUtcNow().UtcDateTime);
        if (id == 0) db.Add(item);
        await db.SaveChangesAsync();
    }

    public async Task DeleteAdvance(string actor, bool superAdmin, int id)
    {
        var item = await db.Set<SalaryAdvance>().SingleOrDefaultAsync(a => a.Id == id) ?? throw new AttendanceError("This advance no longer exists.");
        await NotOwn(actor, superAdmin, item.EmployeeId);
        Require(!await db.Set<SalaryRecovery>().AnyAsync(r => r.AdvanceId == id), "A payroll already recovers this advance, so it cannot be deleted.");
        db.Remove(item);
        await db.SaveChangesAsync();
    }

    public async Task<SalaryRun> Start(string actor, string? company, DateOnly month)
    {
        Require(await db.Set<Office>().AnyAsync(o => o.Name == company), "Choose a company.");
        Require(PayDay(month) <= Today, $"The salary of this month is generated on {PayDay(month):dddd, dd MMMM yyyy}.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        Require(!await db.Set<SalaryRun>().AnyAsync(r => r.Company == company && r.Month == month), "The payroll of this company and month already exists.");
        await RuleOf(company!);
        var run = new SalaryRun { Company = company!, Month = month, Actor = actor, AtUtc = clock.GetUtcNow().UtcDateTime };
        db.Add(run);
        await db.SaveChangesAsync();
        await Calculate(run);
        await transaction.CommitAsync();
        return run;
    }

    private async Task<SalaryRun> Draft(int id)
    {
        var run = await db.Set<SalaryRun>().SingleOrDefaultAsync(r => r.Id == id) ?? throw new AttendanceError("This payroll no longer exists.");
        Require(run.Status == SalaryRun.Draft, "This payroll is final.");
        return run;
    }

    public async Task Recalculate(int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await Calculate(await Draft(id));
        await transaction.CommitAsync();
    }

    public async Task Finish(string actor, int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var run = await Draft(id);
        async Task<string> Figures() => string.Join("|", (await db.Set<Payslip>().AsNoTracking().Where(s => s.RunId == id).OrderBy(s => s.EmployeeId).ToListAsync())
            .Select(s => FormattableString.Invariant($"{s.EmployeeId}:{s.UnpaidDays:0.0}:{s.Earned:0.00}:{s.Additions:0.00}:{s.Deductions:0.00}")));
        // Attendance, leave or amounts may have changed since the figures were last looked at.
        var seen = await Figures();
        await Calculate(run);
        if (seen != await Figures())
        {
            await transaction.CommitAsync();
            throw new AttendanceError("The figures changed since the last calculation and were updated. Check them and finalise again.");
        }
        var slips = await db.Set<Payslip>().Where(s => s.RunId == id).ToListAsync();
        Require(slips.Count > 0, "There is nobody to pay. Enter the salaries first.");
        Require(slips.All(s => s.Net >= 0), "The deductions of " + slips.FirstOrDefault(s => s.Net < 0)?.Name + " are higher than the salary. Correct them first.");
        (run.Status, run.Actor, run.AtUtc) = (SalaryRun.Final, actor, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task Reopen(bool superAdmin, int id)
    {
        Require(superAdmin, "Only a Super Admin can reopen a final payroll.");
        var run = await db.Set<SalaryRun>().SingleOrDefaultAsync(r => r.Id == id);
        Require(run is { Status: SalaryRun.Final }, "This payroll is not final.");
        run!.Status = SalaryRun.Draft;
        await db.SaveChangesAsync();
    }

    public async Task Delete(int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var run = await Draft(id);
        db.RemoveRange(await Recoveries(id).ToListAsync());
        await db.SaveChangesAsync();
        db.RemoveRange(await db.Set<Payslip>().Where(s => s.RunId == id).ToListAsync());
        await db.SaveChangesAsync();
        db.Remove(run);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>Replaces the calculated unpaid days of one payslip; null returns to the calculated ones.</summary>
    public async Task SetUnpaid(string actor, bool superAdmin, int slipId, decimal? days)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var slip = await db.Set<Payslip>().SingleOrDefaultAsync(s => s.Id == slipId) ?? throw new AttendanceError("This payslip no longer exists.");
        var run = await Draft(slip.RunId);
        await NotOwn(actor, superAdmin, slip.EmployeeId);
        Require(days == null || days >= 0 && days <= slip.MonthDays && days * 2 == Math.Truncate(days.Value * 2), $"Enter days between 0 and {slip.MonthDays}, in steps of 0.5.");
        slip.UnpaidManual = days;
        await db.SaveChangesAsync();
        await Calculate(run);
        await transaction.CommitAsync();
    }

    private IQueryable<SalaryRecovery> Recoveries(int runId) => db.Set<SalaryRecovery>().Where(r => db.Set<Payslip>().Any(s => s.Id == r.PayslipId && s.RunId == runId));

    private IQueryable<Employee> Staff(string company) => db.Set<Employee>().AsNoTracking().Where(e => db.Set<Office>().Any(o => o.Id == e.OfficeId && o.Name == company) &&
        !db.UserClaims.Any(c => c.UserId == e.UserId && c.ClaimType == "whitehatone:removed-employee"));

    /// <summary>Employees of the company who are left out of a month because no salary was entered for them.</summary>
    public async Task<string[]> WithoutSalary(SalaryRun run) => await Staff(run.Company).Where(e => !db.Set<EmployeeSalary>().Any(s => s.EmployeeId == e.Id && s.FromMonth <= run.Month))
        .OrderBy(e => e.Name).Select(e => e.Name).ToArrayAsync();

    /// <summary>The rules of a company, once everything a payroll needs is entered.</summary>
    private async Task<SalaryRule> RuleOf(string company)
    {
        var rule = await db.Set<SalaryRule>().AsNoTracking().SingleOrDefaultAsync(r => r.Company == company);
        Require(rule != null, "Enter the salary rules of this company first, under Salary Structures.");
        Require(!rule!.DeductAbsence || await db.Set<Holiday>().AnyAsync(h => h.Kind == Holiday.Weekly && (h.Company == company || h.Company == LeaveService.Shared)),
            "Add the weekly off of this company in the Holiday Calendar first. Otherwise every Sunday would be deducted as absence.");
        return rule;
    }

    private async Task Calculate(SalaryRun run)
    {
        var rule = await RuleOf(run.Company);
        var last = run.Month.AddMonths(1).AddDays(-1);
        var staff = await (from e in Staff(run.Company)
                           join d in db.Set<EmployeeDetails>() on e.Id equals d.EmployeeId into details
                           from d in details.DefaultIfEmpty()
                           select new { e.Id, e.Name, e.Department, e.Designation, e.ShiftId, Joined = d == null ? null : d.Joined }).ToListAsync();
        var salaries = (await db.Set<EmployeeSalary>().AsNoTracking().Where(s => s.FromMonth <= run.Month).ToListAsync()).ToLookup(s => s.EmployeeId);
        var extras = (await db.Set<SalaryAdjustment>().AsNoTracking().Where(a => a.Month == run.Month).ToListAsync()).ToLookup(a => (a.EmployeeId, a.Kind), a => a.Amount);
        // Somebody who changed company during the month is paid once, in the payroll that was made first.
        var elsewhere = (await db.Set<Payslip>().Where(s => s.Month == run.Month && s.RunId != run.Id).Select(s => s.EmployeeId).ToListAsync()).ToHashSet();
        var slips = await db.Set<Payslip>().Where(s => s.RunId == run.Id).ToDictionaryAsync(s => s.EmployeeId);
        var unpaid = await UnpaidDays(run, rule, staff.ToDictionary(e => e.Id, e => (e.ShiftId, e.Joined)), last);
        foreach (var person in staff)
        {
            var salary = salaries[person.Id].MaxBy(s => s.FromMonth);
            if (salary == null || person.Joined > last || elsewhere.Contains(person.Id)) continue;
            if (!slips.Remove(person.Id, out var slip)) db.Add(slip = new Payslip { RunId = run.Id, EmployeeId = person.Id, Month = run.Month });
            (slip.Name, slip.Department, slip.Designation, slip.MonthDays, slip.Monthly) = (person.Name, person.Department, person.Designation, last.Day, salary.Monthly);
            slip.UnpaidDays = slip.UnpaidManual ?? unpaid(person.Id);
            decimal Extra(string kind) => extras[(person.Id, kind)].Sum();
            slip.Reimbursed = Extra(SalaryAdjustment.Reimbursement);
            slip.Bonus = Extra(SalaryAdjustment.Bonus);
            slip.Other = Extra(SalaryAdjustment.Deduction);
            Fill(slip, rule, salary.IncomeTax);
        }
        db.RemoveRange(await Recoveries(run.Id).ToListAsync());
        await db.SaveChangesAsync();
        db.RemoveRange(slips.Values);
        await db.SaveChangesAsync();
        await Recover(run);
    }

    /// <summary>Takes back the instalments that are due, oldest advance first. What the salary cannot cover stays for the next month.</summary>
    private async Task Recover(SalaryRun run)
    {
        var slips = await db.Set<Payslip>().Where(s => s.RunId == run.Id).ToListAsync();
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var advances = (await db.Set<SalaryAdvance>().AsNoTracking().Where(a => a.FromMonth <= run.Month && ids.Contains(a.EmployeeId)).ToListAsync()).ToLookup(a => a.EmployeeId);
        var recovered = (await (from r in db.Set<SalaryRecovery>() join a in db.Set<SalaryAdvance>() on r.AdvanceId equals a.Id where ids.Contains(a.EmployeeId)
            select new { r.AdvanceId, r.Amount }).ToListAsync()).ToLookup(r => r.AdvanceId, r => r.Amount);
        foreach (var slip in slips)
            foreach (var advance in advances[slip.EmployeeId].OrderBy(a => a.GivenOn).ThenBy(a => a.Id))
            {
                var amount = Math.Min(Math.Min(advance.Instalment, advance.Amount - recovered[advance.Id].Sum()), slip.Net);
                if (amount <= 0) continue;
                slip.Advance += amount;
                slip.Net -= amount;
                db.Add(new SalaryRecovery { AdvanceId = advance.Id, PayslipId = slip.Id, Amount = amount });
            }
        await db.SaveChangesAsync();
    }

    /// <summary>The amounts of a payslip. Basic pay, HRA and allowance follow the paid days; the fixed taxes do not.</summary>
    public static void Fill(Payslip slip, SalaryRule rule, decimal incomeTax)
    {
        var earned = Round(slip.Monthly * (slip.MonthDays - slip.UnpaidDays) / slip.MonthDays);
        slip.Basic = Round(earned * rule.BasicPercent / 100);
        slip.Hra = Math.Min(earned - slip.Basic, Round(slip.Basic * rule.HraPercent / 100));
        slip.Special = earned - slip.Basic - slip.Hra;
        // Provident fund is rounded to the nearest rupee and ESI up to the next one.
        slip.Pf = Math.Round(Math.Min(slip.Basic, rule.PfCeiling ?? slip.Basic) * rule.PfPercent / 100, 0, MidpointRounding.AwayFromZero);
        slip.Esi = slip.Monthly <= (rule.EsiLimit ?? slip.Monthly) ? Math.Ceiling(earned * rule.EsiPercent / 100) : 0;
        slip.ProfessionalTax = earned > 0 ? rule.ProfessionalTax : 0;
        slip.IncomeTax = earned > 0 ? incomeTax : 0;
        slip.Advance = 0;
        slip.Net = slip.Earned + slip.Additions - slip.Deductions;
    }

    private async Task<Func<int, decimal>> UnpaidDays(SalaryRun run, SalaryRule rule, Dictionary<int, (int Shift, DateOnly? Joined)> staff, DateOnly last)
    {
        var (first, today, now) = (run.Month, Today, clock.GetUtcNow());
        var shifts = await db.Set<Shift>().AsNoTracking().ToDictionaryAsync(s => s.Id);
        // Selecting the columns keeps the stored punch photos out of memory.
        // A punch that waits for HR is paid only once it is approved.
        var logs = PunchReviews.ByDay((await db.Set<Punch>().AsNoTracking().Where(p => p.Day >= first && p.Day <= last).OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.EmployeeId, p.Day, p.CheckIn, p.At, p.DistanceMeters, p.OfficeId, p.ShiftId }).ToListAsync())
            .Where(p => staff.ContainsKey(p.EmployeeId))
            .Select(p => new Punch(p.EmployeeId, p.Day, p.CheckIn, p.At, p.DistanceMeters, Guid.Empty, p.OfficeId, p.ShiftId) { Id = p.Id }),
            await PunchReviews.Load(db, first, last), approvedOnly: true);
        var open = logs.Select(p => p.Key.Day).ToHashSet();
        var leave = (await (from r in db.Set<LeaveRequest>().AsNoTracking() join p in db.Set<LeavePolicy>() on r.PolicyId equals p.Id
                            where r.Status == "Approved" && r.StartDate <= last && r.EndDate >= first
                            select new { r.EmployeeId, r.StartDate, r.EndDate, r.HalfDay, p.Paid }).ToListAsync()).ToLookup(r => r.EmployeeId);
        // An approved request for a missed punch or work from home counts as a worked day.
        var excused = (await db.Set<AttendanceRequest>().AsNoTracking().Where(r => r.Status == "Approved" && r.RequestDate >= first && r.RequestDate <= last)
            .Select(r => new { r.EmployeeId, r.RequestDate }).ToListAsync()).Select(r => (r.EmployeeId, r.RequestDate)).ToHashSet();
        var off = await LeaveService.DaysOff(db, first, last);
        return employee =>
        {
            var (shift, joined) = staff[employee];
            decimal total = 0;
            for (var day = first; day <= last; day = day.AddDays(1))
            {
                if (day < joined) { total++; continue; }
                if (off(employee, day) is "Holiday" or Holiday.Weekly) continue;
                var taken = leave[employee].FirstOrDefault(r => r.StartDate <= day && r.EndDate >= day);
                var part = taken == null ? 0 : taken.HalfDay ? 0.5m : 1;
                // Not over yet, attendance is not used, or nobody of the company was at work: only unpaid leave counts.
                if (day >= today || !rule.DeductAbsence || !open.Contains(day)) { if (taken is { Paid: false }) total += part; continue; }
                var punches = logs[(employee, day)].ToArray();
                var worked = excused.Contains((employee, day)) ? 1 : punches.Length == 0 ? 0 :
                    Attendance.Calculate(employee, day, shifts[punches[0].ShiftId], punches, now).Status switch { "Half day" => 0.5m, "Short day" => 0, _ => 1 };
                total += 1 - Math.Min(1, worked + (taken is { Paid: true } ? part : 0));
            }
            return total;
        };
    }
}
