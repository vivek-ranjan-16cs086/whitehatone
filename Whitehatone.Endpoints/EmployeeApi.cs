using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;

namespace Whitehatone.Endpoints;

public sealed record LeaveApplication(int PolicyId, DateOnly StartDate, DateOnly EndDate, string Reason, bool HalfDay = false);
public sealed record ProfileUpdate(string DisplayName, string? Phone = null);
/// <summary>A 256 × 256 PNG as base64.</summary>
public sealed record PhotoUpdate(string Photo);

/// <summary>The name and photo an account shows. Both are stored as claims.</summary>
public sealed record AccountDisplay(string? Name, string? Photo)
{
    public const string NameKey = "whitehat:display-name";
    public const string PhotoKey = "whitehat:avatar";

    public static async Task<AccountDisplay> Load(Accounts db, string userId)
    {
        var claims = await db.UserClaims.AsNoTracking().Where(c => c.UserId == userId &&
            (c.ClaimType == NameKey || c.ClaimType == PhotoKey)).ToListAsync();
        return new(claims.FirstOrDefault(c => c.ClaimType == NameKey)?.ClaimValue,
            claims.FirstOrDefault(c => c.ClaimType == PhotoKey)?.ClaimValue);
    }

    /// <summary>Replaces one value, or removes it, and saves the account with it. False when somebody else saved the account first.</summary>
    public static async Task<bool> Save(Accounts db, UserManager<IdentityUser> users, IdentityUser user, string key, string? value)
    {
        db.UserClaims.RemoveRange(await db.UserClaims.Where(c => c.UserId == user.Id && c.ClaimType == key).ToListAsync());
        if (value != null) db.UserClaims.Add(new IdentityUserClaim<string> { UserId = user.Id, ClaimType = key, ClaimValue = value });
        return (await users.UpdateAsync(user)).Succeeded;
    }

    /// <summary>Only the 256 × 256 PNG made by the photo page and the app is accepted.</summary>
    public static bool ValidPhoto(ReadOnlySpan<byte> bytes) => bytes.Length is > 32 and <= 300000 &&
        bytes[..16].SequenceEqual(Convert.FromHexString("89504E470D0A1A0A0000000D49484452")) &&
        BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]) == 256 && BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]) == 256 &&
        bytes[^12..].SequenceEqual(Convert.FromHexString("0000000049454E44AE426082"));
}

/// <summary>The employee's own pages for the mobile app: leave, payslips, profile and photo. Attendance is in <see cref="AttendanceApi"/>.
/// The employee always comes from the token, never from the request.</summary>
internal static class EmployeeApi
{
    /// <summary>Refuses a page that is switched off for the role of the employee. The role is read on every request, so a change works at once.</summary>
    internal static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Own(string page) => async (context, next) =>
        (await context.HttpContext.RequestServices.GetRequiredService<AccessPolicy>().HiddenOwnPages(Id(context.HttpContext.User))).Contains(page)
            ? Results.Problem("This page is switched off for your role. Ask HR.", statusCode: 403) : await next(context);

    private static string Id(ClaimsPrincipal user) => user.FindFirstValue("sub")!;
    private static AttendanceError NoEmployee => new("No employee record is linked to this account.");
    private static async Task<int> EmployeeId(LeaveService leave, ClaimsPrincipal user) => (await leave.Own(Id(user)) ?? throw NoEmployee).Id;

    private static async ValueTask<object?> Errors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        try { return await next(context); }
        catch (AttendanceError e) { return Results.Problem(e.Message, statusCode: 400); }
        catch (Exception e) when ((e as MySqlException ?? e.InnerException as MySqlException)?.Number is 1146 or 1205 or 1213)
        {
            return (e as MySqlException ?? (MySqlException)e.InnerException!).Number == 1146
                ? Results.Problem("This page is not set up yet. Ask HR.", statusCode: 503) : Results.Problem("Somebody else changed the same records. Try again.", statusCode: 409);
        }
    }

    internal static void MapEmployee(this RouteGroupBuilder api)
    {
        api.MapGet("/me/pages", async ([FromServices] AccessPolicy policy, ClaimsPrincipal user) =>
        {
            var hidden = await policy.HiddenOwnPages(Id(user));
            return PermissionCatalog.OwnPages.ToDictionary(p => p.Key, p => !hidden.Contains(p.Key));
        }).AddEndpointFilter(Errors).WithTags("Employee account").WithSummary("Which of the own pages are switched on for the role of this employee");

        var leaves = api.MapGroup("/leave/me").WithTags("Employee leave").AddEndpointFilter(Errors).AddEndpointFilter(Own("own-leave"));
        leaves.MapGet("", async ([FromServices] LeaveService leave, [FromServices] Accounts db, ClaimsPrincipal user) =>
        {
            var me = await EmployeeId(leave, user);
            var today = leave.Today;
            var balances = (await leave.Balances(today.Year, me)).ToDictionary(b => b.PolicyId);
            var types = (await leave.PoliciesOf(me)).GetValueOrDefault(me, []).Where(p => p.Active)
                .Select(p => { var b = balances.GetValueOrDefault(p.Id); return new { policyId = p.Id, p.Name, p.Paid, p.HalfDay, p.MaxDays, b?.Entitled, b?.Used, b?.Pending, b?.Left }; }).ToArray();
            var companies = await leave.CompaniesOf(me);
            var holidays = await db.Set<Holiday>().AsNoTracking().Where(h => companies.Contains(h.Company) && h.Day >= today).OrderBy(h => h.Day).Take(6)
                .Select(h => new { h.Name, h.Kind, h.Day }).ToArrayAsync();
            var requests = await (from r in db.Set<LeaveRequest>()
                                  join p in db.Set<LeavePolicy>() on r.PolicyId equals p.Id
                                  where r.EmployeeId == me
                                  orderby r.Id descending
                                  select new { r.Id, Type = p.Name, r.StartDate, r.EndDate, r.HalfDay, r.Days, r.Reason, r.Status }).ToArrayAsync();
            return Results.Ok(new { today.Year, types, holidays, requests });
        }).WithSummary("Leave types with their balance, own requests and the next holidays").Produces(200).ProducesProblem(403);
        leaves.MapPost("", async ([FromServices] LeaveService leave, ClaimsPrincipal user, LeaveApplication input) =>
        {
            var saved = await leave.Save(Id(user), 0, new(await EmployeeId(leave, user), input.PolicyId, input.StartDate, input.EndDate, input.HalfDay, input.Reason));
            return Results.Ok(new { saved.Id, saved.Days, saved.Status });
        }).WithSummary("Apply for leave").Produces(200).ProducesProblem(400).ProducesProblem(403);
        leaves.MapPost("/{id:int}/cancel", async (int id, [FromServices] LeaveService leave, ClaimsPrincipal user) =>
        {
            await leave.Withdraw(Id(user), id);
            return Results.NoContent();
        }).WithSummary("Cancel an own request that is still pending").Produces(204).ProducesProblem(400).ProducesProblem(403);

        var salary = api.MapGroup("/salary/me").WithTags("Employee payslips").AddEndpointFilter(Errors).AddEndpointFilter(Own("own-payslips"));
        salary.MapGet("", async ([FromServices] SalaryService service, [FromServices] LeaveService leave, [FromServices] Accounts db, ClaimsPrincipal user) =>
        {
            var me = await EmployeeId(leave, user);
            var slips = (await Slips(db, me).OrderByDescending(s => s.Month).ToListAsync())
                .Select(s => new { s.Id, Month = s.Month.ToString("yyyy-MM"), Earned = s.Earned + s.Additions, s.Deductions, s.Net }).ToArray();
            var advances = (await service.Advances(me)).Where(a => a.Left > 0).Select(a => new { a.GivenOn, a.Amount, a.Instalment, a.Recovered, a.Left }).ToArray();
            return Results.Ok(new { slips, advances });
        }).WithSummary("Own final payslips and the advances still to be recovered").Produces(200).ProducesProblem(403);
        salary.MapGet("/{id:int}", async (int id, [FromServices] LeaveService leave, [FromServices] Accounts db, ClaimsPrincipal user) =>
        {
            var me = await EmployeeId(leave, user);
            if (await Slips(db, me).SingleOrDefaultAsync(s => s.Id == id) is not { } s) return Results.Problem("This payslip does not exist.", statusCode: 404);
            return Results.Ok(new
            {
                s.Id, Month = s.Month.ToString("yyyy-MM"), s.Name, s.Department, s.Designation, PayDay = SalaryService.PayDay(s.Month), s.MonthDays, PaidDays = s.MonthDays - s.UnpaidDays,
                s.Basic, s.Hra, s.Special, s.Bonus, s.Reimbursed, Earned = s.Earned + s.Additions,
                s.Pf, s.Esi, s.ProfessionalTax, s.IncomeTax, s.Advance, s.Other, s.Deductions, s.Net
            });
        }).WithSummary("One own payslip").Produces(200).ProducesProblem(403).ProducesProblem(404);

        var account = api.MapGroup("/account/me").WithTags("Employee account").AddEndpointFilter(Errors).AddEndpointFilter(Own("own-profile"));
        account.MapGet("", async ([FromServices] Accounts db, [FromServices] UserManager<IdentityUser> users, ClaimsPrincipal user) =>
        {
            var me = await Find(users, user);
            var display = await AccountDisplay.Load(db, me.Id);
            var faceEnrolled = await (from employee in db.Set<Employee>()
                                      join details in db.Set<EmployeeDetails>() on employee.Id equals details.EmployeeId
                                      where employee.UserId == me.Id && details.ProtectedFace != null
                                      select details.EmployeeId).AnyAsync();
            return Results.Ok(new { me.Email, DisplayName = display.Name, Phone = me.PhoneNumber, display.Photo, faceEnrolled });
        }).WithSummary("Display name, phone number and photo (base64 PNG)").Produces(200).ProducesProblem(403);
        account.MapPut("", async ([FromServices] Accounts db, [FromServices] UserManager<IdentityUser> users, ClaimsPrincipal user, ProfileUpdate input) =>
        {
            var (name, phone) = (input.DisplayName.Trim(), string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim());
            if (name.Length is 0 or > 80) throw new AttendanceError("Enter a display name of at most 80 characters.");
            if (phone != null && (phone.Length > 25 || !new PhoneAttribute().IsValid(phone))) throw new AttendanceError("Enter a valid phone number.");
            var me = await Find(users, user);
            if (me.PhoneNumber != phone) (me.PhoneNumber, me.PhoneNumberConfirmed) = (phone, false);
            return Saved(await AccountDisplay.Save(db, users, me, AccountDisplay.NameKey, name));
        }).WithSummary("Change the display name and phone number").Produces(204).ProducesProblem(400).ProducesProblem(403);
        account.MapPut("/photo", async ([FromServices] Accounts db, [FromServices] UserManager<IdentityUser> users, ClaimsPrincipal user, PhotoUpdate input) =>
        {
            var bytes = new byte[300000];
            if (input.Photo.Length > 400000 || !Convert.TryFromBase64String(input.Photo, bytes, out var length) || !AccountDisplay.ValidPhoto(bytes.AsSpan(0, length)))
                throw new AttendanceError("Send a 256 × 256 PNG photo of at most 300 KB.");
            return Saved(await AccountDisplay.Save(db, users, await Find(users, user), AccountDisplay.PhotoKey, Convert.ToBase64String(bytes, 0, length)));
        }).WithSummary("Change the profile photo").Produces(204).ProducesProblem(400).ProducesProblem(403);
        account.MapDelete("/photo", async ([FromServices] Accounts db, [FromServices] UserManager<IdentityUser> users, ClaimsPrincipal user) =>
            Saved(await AccountDisplay.Save(db, users, await Find(users, user), AccountDisplay.PhotoKey, null)))
            .WithSummary("Remove the profile photo").Produces(204).ProducesProblem(403);
    }

    // Drafts are never shown to employees.
    private static IQueryable<Payslip> Slips(Accounts db, int employeeId) => from s in db.Set<Payslip>().AsNoTracking()
        join r in db.Set<SalaryRun>() on s.RunId equals r.Id where s.EmployeeId == employeeId && r.Status == SalaryRun.Final select s;
    private static async Task<IdentityUser> Find(UserManager<IdentityUser> users, ClaimsPrincipal user) =>
        await users.FindByIdAsync(Id(user)) ?? throw new AttendanceError("This account no longer exists.");
    private static IResult Saved(bool saved) => saved ? Results.NoContent() : Results.Problem("Could not save changes. Try again.", statusCode: 409);
}
