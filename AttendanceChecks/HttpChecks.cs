using Microsoft.AspNetCore.DataProtection;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Whitehatone.Endpoints;
using Whitehatone.Web.Controllers;
using Whitehatone.Web.Models;

static class HttpChecks
{
    private sealed class TestKeys : Microsoft.AspNetCore.DataProtection.Repositories.IXmlRepository
    {
        private readonly List<System.Xml.Linq.XElement> keys = [];
        public IReadOnlyCollection<System.Xml.Linq.XElement> GetAllElements() => keys.ToArray();
        public void StoreElement(System.Xml.Linq.XElement element, string name) => keys.Add(element);
    }

    // Temporary preview records only: enough people for the dashboard panels to show something.
    private static async Task SampleDashboard(Accounts db, UserManager<IdentityUser> users, Attendance attendance, string hr)
    {
        await attendance.AddOffice(new("Sample office, Pune", 18.5, 73.8, 100));
        // This shift has always begun, so the sample does not depend on the time of day.
        await attendance.AddShift(new("Early", new TimeOnly(0, 0), 0, 240, 480, true));
        var today = attendance.Today;
        string[] names = ["Asha Rao","Vikram Shah","Neha Gupta","Imran Khan","Priya Nair","Rahul Das","Sara Thomas","Kabir Mehta","Leela Iyer","Dev Patel","Mina Roy","Omar Sheikh"];
        string[] departments = ["Operations","Sales","Technology"];
        db.Add(new LeaveType { Id=900, Company="WhitehatOne", Name="Casual leave", Code="CL" });
        for (var i = 0; i < names.Length; i++)
        {
            var email = $"sample{i}@example.org";
            await users.CreateAsync(new IdentityUser { Email=email, UserName=email });
            await attendance.SaveEmployee(null, new(email, names[i], departments[i % 3], "Associate", i % 4 == 0 ? 2 : 1, 2),
                new EmployeeInput { Joined=today.AddYears(-2).AddDays(i * 4), BirthDate=today.AddYears(-30).AddDays(i * 5 - 3) });
            var employee = await db.Set<Employee>().SingleAsync(e => e.Email == email);
            if (i == 11) { db.Add(new EmployeeCompany { EmployeeId=employee.Id, Company="Sample Two" }); }
            if (i == 10)
            {
                foreach (var type in new[] { "whitehatone:removed-employee", "whitehatone:inactive-employee" })
                    db.Add(new IdentityUserClaim<string> { UserId=employee.UserId, ClaimType=type, ClaimValue=hr });
                continue;
            }
            for (var offset = 29; offset >= 0; offset--)
            {
                var day = today.AddDays(-offset);
                if (day.DayOfWeek == DayOfWeek.Sunday && offset > 0 || (i + offset) % 9 == 0) continue;
                var midnight = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromMinutes(330));
                var now = DateTimeOffset.UtcNow;
                var start = offset == 0 ? now.AddMinutes(-Math.Min(200 - i * 9, (now - midnight).TotalMinutes / 2)) : midnight.AddMinutes((i + offset) % 5 == 0 ? 30 : 0);
                db.Add(new Punch(employee.Id, day, true, start, 5, Guid.NewGuid(), employee.OfficeId, employee.ShiftId));
                if (offset > 0 || i % 3 == 0)
                    db.Add(new Punch(employee.Id, day, false, offset == 0 ? now.AddMinutes(-3) : start.AddHours(8), 5, Guid.NewGuid(), employee.OfficeId, employee.ShiftId));
            }
            if (i is 0 or 9) db.Add(new LeaveApplication { EmployeeId=employee.Id, LeaveTypeId=900, StartDate=today, EndDate=today.AddDays(1), RequestedDays=2, Status="Approved", SubmittedUtc=DateTimeOffset.UtcNow.AddDays(-3) });
            if (i is 2 or 4)
            {
                db.Add(new LeaveApplication { EmployeeId=employee.Id, LeaveTypeId=900, StartDate=today.AddDays(6), EndDate=today.AddDays(7), RequestedDays=2, Reason="Family function", SubmittedUtc=DateTimeOffset.UtcNow.AddHours(-i) });
                if (i == 2) db.Add(new LeaveLedger { EmployeeId=employee.Id, LeaveTypeId=900, EntryDate=today, EntryType="Credit", Days=10, BalanceAfter=10, ReferenceType="Sample", Actor=hr });
            }
            if (i is 1 or 5) db.Add(new AttendanceRequest { EmployeeId=employee.Id, Type="MissedPunch", RequestDate=today.AddDays(-1), Reason="Forgot to clock out", SubmittedBy=employee.UserId, SubmittedUtc=DateTimeOffset.UtcNow.AddHours(-5) });
        }
        db.Add(new Holiday { Company="WhitehatOne", Name="Sample holiday", HolidayDate=today.AddDays(8) });
        db.Add(new Holiday { Company="WhitehatOne", Name="Sample optional holiday", HolidayDate=today.AddDays(20), Restricted=true });
    }

    public static async Task Run(bool preview = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
            EnvironmentName = "Development", ApplicationName = typeof(HomeController).Assembly.GetName().Name,
            WebRootPath = preview ? Path.GetFullPath("Whitehatone.Web/wwwroot") : null
        });
        builder.Services.AddDataProtection().AddKeyManagementOptions(o =>
            o.XmlRepository = new TestKeys());
        builder.Logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Error);
        builder.Configuration["ConnectionStrings:Default"] = "Server=localhost;Database=unused";
        builder.Configuration["Jwt:Key"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        if (preview) builder.Configuration["Face:LivenessValidated"] = "true";
        builder.Services.AddControllersWithViews();
        builder.Services.AddSingleton<ActivityHistory>();
        builder.AddWhitehatApi();
        builder.Services.AddSingleton<IFaceVerifier, TestFaces>();
        builder.Services.AddAuthentication().AddCookie("Web", o => {
            o.LoginPath = "/";
            o.Events.OnValidatePrincipal = WebSession.Validate;
        });
        builder.Services.RemoveAll<Accounts>();
        var options = new DbContextOptionsBuilder<Accounts>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options;
        builder.Services.AddScoped(_ => new Accounts(options));
        await using var app = builder.Build();
        if (preview) app.UseStaticFiles();
        app.UseRouting();
        app.UseWhitehatApi();
        app.MapDefaultControllerRoute();
        const string email = "test@example.org", password = "ExampleOnly!230";
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Accounts>().Database.EnsureCreatedAsync();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            await roles.CreateAsync(new("SuperAdmin"));
            await roles.CreateAsync(new("HR"));
            var admin = new IdentityUser { Email = email, UserName = email };
            await users.CreateAsync(admin, password);
            await users.AddToRoleAsync(admin, "SuperAdmin");
            await users.CreateAsync(new() { Email="employee@example.org", UserName="employee@example.org" }, password);
            var hr = new IdentityUser { Email="hr@example.org", UserName="hr@example.org" };
            await users.CreateAsync(hr, password);
            await users.AddToRoleAsync(hr, "HR");
            if (preview)
            {
                var attendance = scope.ServiceProvider.GetRequiredService<Attendance>();
                await attendance.AddOffice(new("Sample office, Noida", 28.5, 77.4, 100));
                await attendance.AddShift(new("Day", new TimeOnly(10, 0), 10, 240, 480, true));
                await attendance.AddEmployee(new("employee@example.org", "Demo Employee", "Operations", "Associate", 1, 1));
                var employee = await users.FindByEmailAsync("employee@example.org");
                await attendance.EnrollSelf(employee!.Id, [1], true);
                var db = scope.ServiceProvider.GetRequiredService<Accounts>();
                var profile = await attendance.Profile(employee.Id);
                for (var offset = 10; offset >= 1; offset--)
                {
                    if (offset is 3 or 6) continue;
                    var date = attendance.Today.AddDays(-offset);
                    var start = new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromMinutes(330));
                    var end = start.AddHours(offset == 4 ? 4 : offset == 2 ? 6 : 8);
                    db.Add(new Punch(profile.Employee.Id, date, true, start, 12, Guid.NewGuid(), profile.Office.Id, profile.Shift.Id));
                    var checkout = new Punch(profile.Employee.Id, date, false, end, offset == 2 ? -1 : 18, Guid.NewGuid(), profile.Office.Id, profile.Shift.Id);
                    db.Add(checkout);
                    if (offset == 2) db.Add(new ManualEntry { Punch = checkout, ApprovedBy = hr.Id, Reason = "Sample manual checkout approved by HR." });
                }
                await SampleDashboard(db, users, attendance, hr.Id);
                await db.SaveChangesAsync();
            }
        }
        var previewUrl = "http://127.0.0.1:" + (Environment.GetEnvironmentVariable("PREVIEW_PORT") ?? "5120");
        app.Urls.Add(preview ? previewUrl : "http://127.0.0.1:0");
        await app.StartAsync();
        if (preview)
        {
            Console.WriteLine($"Local attendance preview: {previewUrl}/ (admin: test@example.org; employee: employee@example.org; password: ExampleOnly!230; temporary sample data)");
            await app.WaitForShutdownAsync();
            return;
        }
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        async Task Post(string path, Dictionary<string,string> fields)
        {
            var page = await http.GetStringAsync(path == "/login" ? "/" : "/attendance/manage");
            fields["__RequestVerificationToken"] = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"").Groups[1].Value;
            var result = await http.PostAsync(path, new FormUrlEncodedContent(fields));
            var body = await result.Content.ReadAsStringAsync();
            if (!result.IsSuccessStatusCode || body.Contains("notice error")) throw new Exception(path + body[^Math.Min(body.Length,3000)..]);
        }
        await Post("/login", new() { ["Email"]=email, ["Password"]=password });
        foreach (var module in AccessCatalog.Pages.Keys)
        {
            var html = await http.GetStringAsync("/access/" + module);
            if (!html.Contains("id=\"access-grid\"")) throw new Exception("Missing management grid on " + module);
            if (html.Contains("id=\"access-dialog\"") || !html.Contains($"href=\"/access/{module}/add\""))
                throw new Exception("Management list must link to a separate Add page: " + module);
            var add = await http.GetStringAsync("/access/" + module + "/add");
            if (!add.Contains("id=\"access-form\"") || add.Contains("id=\"access-grid\""))
                throw new Exception("Add page must contain only the editor: " + module);
        }
        var moduleList = await http.GetFromJsonAsync<JsonElement>("/access/modules/list?length=100");
        if (moduleList.GetProperty("recordsTotal").GetInt32() != PermissionCatalog.Modules.Length ||
            moduleList.GetProperty("actions").GetProperty("Delete").GetArrayLength() != PermissionCatalog.Modules.Length)
            throw new Exception("The module list must offer every built-in module for editing and deleting.");
        var rail = await http.GetStringAsync("/dashboard");
        int[] order = [.. new[] { "title=\"Dashboard\"", "href=\"/access/modules\"", "href=\"/access/roles\"", "href=\"/access/role-permissions\"", "title=\"Employees\"" }.Select(text => rail.IndexOf(text, StringComparison.Ordinal))];
        if (order[0] < 0 || !order.SequenceEqual(order.Order())) throw new Exception("Access Management must follow the dashboard.");
        var accessEditor = await http.GetStringAsync("/access/roles");
        var accessToken = Regex.Match(accessEditor, "name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"").Groups[1].Value;
        async Task<HttpResponseMessage> ChangeAccess(string path, object payload, bool csrf = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,"/access/"+path) { Content=JsonContent.Create(payload) };
            if (csrf) request.Headers.Add("RequestVerificationToken",accessToken);
            return await http.SendAsync(request);
        }
        var model = new { name="Operations lead",code="OPS",company="WhitehatOne" };
        if ((await ChangeAccess("roles/save/0",model,false)).StatusCode != System.Net.HttpStatusCode.BadRequest)
            throw new Exception("Access mutation requires CSRF token.");
        var created = await ChangeAccess("roles/save/0",model);
        created.EnsureSuccessStatusCode();
        var accessRole = await created.Content.ReadFromJsonAsync<AccessRecord>() ?? throw new Exception("Missing role.");
        var roleEditor = await http.GetStringAsync($"/access/roles/{accessRole.Id}/edit");
        if (!roleEditor.Contains("id=\"access-form\"") || roleEditor.Contains("id=\"access-grid\""))
            throw new Exception("Dedicated role edit page is missing.");
        if ((await ChangeAccess($"roles/status/{accessRole.Id}",new { revision=0,active=false })).StatusCode != System.Net.HttpStatusCode.Conflict)
            throw new Exception("Expected stale revision conflict.");
        var accessList = await http.GetFromJsonAsync<JsonElement>("/access/roles/list?search=Operations");
        if (accessList.GetProperty("recordsFiltered").GetInt32()!=1) throw new Exception("Access grid search.");
        var accessCsv = await http.GetStringAsync("/access/roles/output/csv?columns=name&search=Operations");
        if (!accessCsv.Contains("Operations lead") || accessCsv.Contains("OPS")) throw new Exception("Access CSV column selection.");
        using(var workbook = new System.IO.Compression.ZipArchive(new MemoryStream(await http.GetByteArrayAsync("/access/roles/output/xlsx"))))
        {
            using var worksheet=workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            if (!System.Xml.Linq.XDocument.Load(worksheet).ToString().Contains("Operations lead")) throw new Exception("Excel output.");
        }
        using (var auditScope = app.Services.CreateScope())
        {
            var data = auditScope.ServiceProvider.GetRequiredService<Accounts>();
            if (!await data.Set<AccessAudit>().AnyAsync(a=>a.RecordId==accessRole.Id && a.Operation=="save"))
                throw new Exception("Access audit missing.");
        }
        var activity = await http.GetStringAsync("/dashboard/activity");
        if (!activity.Contains("<tbody></tbody>") || !activity.Contains("/js/activity.js"))
            throw new Exception("Expected an AJAX activity table");
        var history = app.Services.GetRequiredService<ActivityHistory>();
        using (var scope = app.Services.CreateScope())
        {
            var admin = await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync(email);
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            for (var i = 0; i < 112; i++) history.Record(admin!.Id, $"Event {i:D3}", context);
            history.Record("other-account", "Event 999", context);
        }
        const string list = "/dashboard/activity/list?";
        const string filter = "search=Event&sort=action&direction=asc";
        var page = await http.GetFromJsonAsync<JsonElement>(list + filter + "&draw=3&start=100&size=10");
        if (page.GetProperty("draw").GetInt32() != 3 || page.GetProperty("recordsFiltered").GetInt32() != 112 ||
            page.GetProperty("data").GetArrayLength() != 10 ||
            page.GetProperty("data")[0].GetProperty("action").GetString() != "Event 100")
            throw new Exception("Activity pagination or user isolation");
        var past = await http.GetFromJsonAsync<JsonElement>(list + "to=2000-01-01T00:00:00Z");
        if (past.GetProperty("recordsFiltered").GetInt32() != 0) throw new Exception("Activity dates");
        foreach (var invalid in new[] { "size=99999", "start=-1", "sort=invalid", "from=2026-01-02&to=2026-01-01" })
            if ((int)(await http.GetAsync(list + invalid)).StatusCode != 400) throw new Exception(invalid);
        var csv = await http.GetStringAsync("/dashboard/activity/export?" + filter + "&columns=0");
        if (!csv.Contains("Event 111") || csv.Contains("Event 999") || csv.Contains("Signed in") ||
            csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length != 113) throw new Exception("Activity export");
        var dashboard = await http.GetStringAsync("/dashboard");
        if (dashboard.Contains("id=\"activity\"") || !dashboard.Contains("class=\"stats\"") ||
            !activity.Contains("id=\"activity\"")) throw new Exception("Activity table placement");
        if (!activity.Contains("<h1>Activity log</h1>") || activity.Contains("/dashboard#") ||
            activity.Contains("/attendance/manage#")) throw new Exception("Dashboard navigation");
        if (!(await http.GetStringAsync("/attendance/shifts")).Contains("id=\"shifts\""))
            throw new Exception("Shift navigation");
        await Post("/attendance/office", new() { ["Name"]="HQ", ["Latitude"]="20", ["Longitude"]="80", ["RadiusMeters"]="100" });
        await Post("/attendance/shift", new() { ["Name"]="Day", ["Start"]="10:30", ["GraceMinutes"]="10", ["HalfDayMinutes"]="240", ["FullDayMinutes"]="480", ["MultiplePunches"]="true" });
        const string directory = "/attendance/employees", rolesPath = "/attendance/roles";
        var defaults = await http.GetStringAsync(rolesPath);
        if (!defaults.Contains("Developer") || !defaults.Contains("Sales") || !defaults.Contains("HR"))
            throw new Exception("Initial roles");
        await http.GetStringAsync(rolesPath + "/add");
        await Post(rolesPath + "/add", new() { ["Name"] = "Operations" });
        await http.GetStringAsync(rolesPath + "/4/edit");
        if (!(await http.GetStringAsync(directory + "/add")).Contains("Operations")) throw new Exception("Role choices");
        var input = new Dictionary<string,string> { ["Email"]="employee@example.org", ["Name"]="Tester", ["Code"]="EMP-19", ["Joined"]="2025-01-01",
            ["Department"]="IT", ["Designation"]="Dev", ["OfficeId"]="1", ["ShiftId"]="1", ["JobRoleId"]="3" };
        await Post(directory + "/add", input);
        var editor = await http.GetStringAsync(directory + "/1/edit");
        if (!editor.Contains("Tester") || !editor.Contains("EMP-19") || !editor.Contains("2025-01-01")) throw new Exception("Edit form");
        using (var scope = app.Services.CreateScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<Accounts>();
            data.Add(new OrganizationCatalog { Id=701, Kind="companies", Name="Page check company" });
            data.Add(new LeaveType { Id=701, Company="WhitehatOne", Name="Page check leave", Code="PAGE" });
            data.Add(new LeavePolicy { LeaveTypeId=701 });
            data.Add(new PayrollComponent { Id=701, Name="Page check component", Code="PAGE" });
            data.Add(new PerformanceKpi { Id=701, Title="Page check KPI", Unit="Count" });
            data.Add(new Candidate { Id=701, Name="Page check candidate", Email="candidate@example.org" });
            data.Add(new HrRequest { Id=701, EmployeeId=1, Category="Support", Subject="Page check request" });
            data.Add(new AttendanceRequest { Id=701, EmployeeId=1, Type="MissedPunch", Reason="Page check", SubmittedBy="test" });
            data.Add(new WorkTask { Id=701, AssignedEmployeeId=1, AssignedBy="test", Title="Page check task", RevisionToken="page-check" });
            await data.SaveChangesAsync();
        }
        foreach(var route in new[]{"/organization/companies", "/leave/types", "/payroll", "/performance", "/enterprise/recruitment", "/enterprise/hr", "/attendance/admin/management", "/work"})
        {
            var listingHtml = await http.GetStringAsync(route);
            if(!listingHtml.Contains($"href=\"{route}/add\"") || listingHtml.Contains("class=\"modal fade\""))
                throw new Exception("Expected a separate Add link and no modal editor: " + route);
            foreach(var suffix in new[]{"/add", "/701/edit"})
            {
                var pageHtml = await http.GetStringAsync(route + suffix);
                if(!pageHtml.Contains("data-admin-form") || !pageHtml.Contains("Back to List"))
                    throw new Exception("Missing standalone form: " + route + suffix);
            }
        }
        foreach(var route in new[]{"/attendance/offices", "/attendance/shifts"})
            foreach(var suffix in new[]{"/add", "/1/edit"})
                (await http.GetAsync(route+suffix)).EnsureSuccessStatusCode();
        async Task<HttpResponseMessage> AdminAction(string route, bool active, bool csrf=true)
        {
            var fields = new Dictionary<string,string> { ["originalActive"]=active.ToString() };
            if(csrf)fields["__RequestVerificationToken"]=accessToken;
            return await http.PostAsync(route, new FormUrlEncodedContent(fields));
        }
        if((await AdminAction("/admin-records/components/701/status",true,false)).StatusCode != System.Net.HttpStatusCode.BadRequest)
            throw new Exception("Admin status requires antiforgery.");
        (await AdminAction("/admin-records/components/701/status",true)).EnsureSuccessStatusCode();
        if((await AdminAction("/admin-records/components/701/status",true)).StatusCode != System.Net.HttpStatusCode.Conflict)
            throw new Exception("Stale status must be rejected.");
        if((await AdminAction("/admin-records/leave-types/701/delete",true)).StatusCode != System.Net.HttpStatusCode.Conflict)
            throw new Exception("Leave history must prevent deletion.");
        (await AdminAction("/admin-records/components/701/delete",false)).EnsureSuccessStatusCode();
        (await http.PostAsync("/work/save/701", new FormUrlEncodedContent(new Dictionary<string,string> {
            ["__RequestVerificationToken"]=accessToken, ["Title"]="Edited task", ["AssignedEmployeeId"]="1",
            ["Priority"]="High", ["RevisionToken"]="page-check"
        }))).EnsureSuccessStatusCode();
        async Task ExpectDelete(string route, System.Net.HttpStatusCode expected, bool csrf = true)
        {
            var result = await AdminAction("/admin-records/" + route + "/delete", true, csrf);
            if (result.StatusCode != expected) throw new Exception($"Delete {route}: expected {expected}, got {result.StatusCode}.");
        }
        const System.Net.HttpStatusCode ok = System.Net.HttpStatusCode.OK, conflict = System.Net.HttpStatusCode.Conflict;
        using (var scope = app.Services.CreateScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<Accounts>();
            data.Add(new Office("Unused office", 1, 1, 10) { Id=801 });
            data.Add(new Shift("Unused shift", new TimeOnly(9, 0), 0, 1, 2, true) { Id=801 });
            data.Add(new JobRole { Id=801, Name="Unused role" });
            data.Add(new Candidate { Id=801, Name="Applied candidate", Email="applied@example.org" });
            data.Add(new CandidateApplication { CandidateId=801, OpeningId=1 });
            data.Add(new HrRequest { Id=801, EmployeeId=1, Category="Support", Subject="Closed", Status="Closed" });
            data.Add(new AttendanceRequest { Id=801, EmployeeId=1, Type="MissedPunch", Reason="Reviewed", SubmittedBy="test", Status="Approved" });
            data.Add(new WorkTask { Id=801, AssignedEmployeeId=1, AssignedBy="test", Title="Discussed task", RevisionToken="x" });
            data.Add(new WorkTaskComment { TaskId=801, Actor="test", Comment="History" });
            await data.SaveChangesAsync();
        }
        await ExpectDelete("candidates/701", System.Net.HttpStatusCode.BadRequest, false);
        foreach (var used in new[] { "offices/1", "shifts/1", "job-roles/3", "candidates/801", "hr-requests/801", "attendance-requests/801", "tasks/801" })
            await ExpectDelete(used, conflict);
        foreach (var unused in new[] { "offices/801", "shifts/801", "job-roles/801", "candidates/701", "hr-requests/701", "attendance-requests/701", "tasks/701" })
        {
            await ExpectDelete(unused, ok);
            await ExpectDelete(unused, System.Net.HttpStatusCode.NotFound);
        }
        using (var scope = app.Services.CreateScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<Accounts>();
            if (await data.Set<WorkTaskHistory>().CountAsync(x => x.TaskId == 701) != 2 ||
                !await data.Set<SecurityAuditRecord>().AnyAsync(x => x.EntityType == "Office" && x.EntityId == "801" && x.Action == "Deleted"))
                throw new Exception("Deletes must retain task history and be audited.");
        }
        var catalog = await http.GetStringAsync("/organization/teams");
        if (!catalog.Contains("id=\"organization-kind\"") || !catalog.Contains("value=\"employee-grades\""))
            throw new Exception("Every organisation catalog must be reachable from its list.");
        foreach (var path in new[] { directory, rolesPath, directory + "/add", rolesPath + "/add" })
        {
            var html = await http.GetStringAsync(path);
            if (!html.Contains("admin-page") || !html.Contains(path.EndsWith("/add") ? "Back to List" : "Add New"))
                throw new Exception("Staff page does not follow the module layout: " + path);
        }
        input["Name"] = "Updated employee";
        input["JobRoleId"] = "4";
        input["Revision"] = "0";
        await Post(directory + "/1/edit", input);
        await Post(rolesPath + "/4/edit", new() { ["Name"] = "Customer support" });
        var listing = await http.GetStringAsync(directory);
        if (!listing.Contains("Updated employee") || !listing.Contains("Customer support"))
            throw new Exception("Employee and role edits");
        var employeePage = await http.GetFromJsonAsync<JsonElement>("/attendance/employees/data?draw=7&start=0&length=1&search=Updated");
        if(employeePage.GetProperty("draw").GetInt32()!=7 || employeePage.GetProperty("recordsFiltered").GetInt32()!=1 ||
            employeePage.GetProperty("data")[0].GetProperty("name").GetString()!="Updated employee")
            throw new Exception("Employee AJAX paging or search failed.");
        var emptyPage=await http.GetFromJsonAsync<JsonElement>("/attendance/employees/data?start=100&length=1");
        if(emptyPage.GetProperty("data").GetArrayLength()!=0)throw new Exception("Employee pagination ignored its offset.");
        using(var editorRequest=new HttpRequestMessage(HttpMethod.Get,directory+"/1/edit"))
        {
            editorRequest.Headers.Add("X-Requested-With","XMLHttpRequest");
            var partial=await (await http.SendAsync(editorRequest)).Content.ReadAsStringAsync();
            if(!partial.Contains("<html") || !partial.Contains("Updated employee"))throw new Exception("Employee editor must return a complete populated page.");
        }
        async Task<HttpResponseMessage> SaveEmployeeAjax(bool withToken)
        {
            var fields=new Dictionary<string,string>(input);
            fields["Revision"]="0";
            if(withToken)fields["__RequestVerificationToken"]=await Token(http,directory);
            else fields.Remove("__RequestVerificationToken");
            using var request=new HttpRequestMessage(HttpMethod.Post,directory+"/1/edit"){Content=new FormUrlEncodedContent(fields)};
            request.Headers.Add("X-Requested-With","XMLHttpRequest");
            request.Headers.Accept.ParseAdd("application/json");
            return await http.SendAsync(request);
        }
        if((await SaveEmployeeAjax(false)).StatusCode!=System.Net.HttpStatusCode.BadRequest)
            throw new Exception("Staff AJAX save accepted a missing antiforgery token.");
        var staleEmployee=await SaveEmployeeAjax(true);
        if(staleEmployee.StatusCode!=System.Net.HttpStatusCode.BadRequest ||
            staleEmployee.Content.Headers.ContentType?.MediaType!="application/json" ||
            !(await staleEmployee.Content.ReadAsStringAsync()).Contains("changed"))
            throw new Exception("Stale staff edit must return a JSON validation error.");
        await http.GetStringAsync("/attendance/reports");
        await Post("/attendance/employee", new() { ["Email"]=email, ["Name"]="HR", ["Department"]="HR", ["Designation"]="Admin", ["OfficeId"]="1", ["ShiftId"]="1" });
        if (!(await http.GetStringAsync("/attendance")).Contains("Register your face")) throw new Exception("Attendance page");
        await http.GetStringAsync("/swagger/v1/swagger.json");
        const string root = "/api/v1/attendance/";
        if ((int)(await http.GetAsync(root+"me")).StatusCode != 401) throw new Exception("Cookie isolation");
        var login = await http.PostAsJsonAsync("/api/v1/auth/login", new { email="employee@example.org", password });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        if ((int)(await http.GetAsync(root+"admin/directory")).StatusCode != 403) throw new Exception("HR authorization");
        await http.GetStringAsync(root+"me");
        using (var scope = app.Services.CreateScope())
        {
            var employee = await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("employee@example.org");
            await scope.ServiceProvider.GetRequiredService<Attendance>().EnrollSelf(employee!.Id, [1], true);
        }
        var response = await http.PostAsJsonAsync(root+"me/punches", new PunchRequest(true,20,80,Guid.NewGuid(), [1]));
        response.EnsureSuccessStatusCode();
        if (!(await http.GetStringAsync("/attendance/reports")).Contains("Checked in")) throw new Exception("Report");
        var calendarPath = "/attendance/calendar?employeeId=1";
        var calendar = await http.GetStringAsync(calendarPath);
        if (!calendar.Contains("admin-calendar-grid") || !calendar.Contains("Updated employee") || !calendar.Contains("/attendance/timecard?"))
            throw new Exception("Admin employee calendar unavailable.");
        if (!(await http.GetStringAsync(calendarPath + "&layout=list")).Contains("admin-calendar-list-row"))
            throw new Exception("Admin list view unavailable.");
        var timecardPath = "/attendance/timecard?employeeId=1";
        var timecard = await http.GetStringAsync(timecardPath);
        if (!timecard.Contains("Checked in") || !timecard.Contains("Punch log") || !timecard.Contains("Updated employee"))
            throw new Exception("Admin employee timecard unavailable.");
        using var other = new HttpClient { BaseAddress = http.BaseAddress };
        await other.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string,string> {
            ["Email"]=email, ["Password"]=password, ["__RequestVerificationToken"]=await Token(other,"/")
        }));
        using (var member = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = http.BaseAddress })
        {
            var signedIn = await member.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string,string> {
                ["Email"]="employee@example.org", ["Password"]=password, ["__RequestVerificationToken"]=await Token(member,"/")
            }));
            // Ticks saved for a role decide what an ordinary employee can open and change.
            async Task Expect(string path, System.Net.HttpStatusCode status, Dictionary<string,string>? form = null)
            {
                if (form != null) form["__RequestVerificationToken"] = await Token(member, "/leave/add");
                using var reply = form == null ? await member.GetAsync(path) : await member.PostAsync(path, new FormUrlEncodedContent(form));
                if (reply.StatusCode != status) throw new Exception($"{path}: expected {status}, got {reply.StatusCode}");
            }
            const System.Net.HttpStatusCode denied = System.Net.HttpStatusCode.Redirect, allowed = System.Net.HttpStatusCode.OK;
            string[] modulePages = ["/attendance/employees","/attendance/roles","/attendance/reports","/attendance/calendar","/attendance/manual","/attendance/shifts",
                "/attendance/manage","/attendance/admin/management","/leave/types","/payroll","/performance","/enterprise/recruitment","/enterprise/hr","/organization/companies","/work/add"];
            foreach (var path in modulePages) await Expect(path, denied);
            var clerkReply = await ChangeAccess("roles/save/0", new { name="Clerk", code="CLERK", company="WhitehatOne" });
            clerkReply.EnsureSuccessStatusCode();
            var clerk = (await clerkReply.Content.ReadFromJsonAsync<AccessRecord>())!.Id;
            async Task Tick(params string[] cells)
            {
                var before = await http.GetFromJsonAsync<RoleAccess>("/access/role-access/" + clerk);
                (await ChangeAccess("role-access/" + clerk, new { version = before!.Version, cells })).EnsureSuccessStatusCode();
            }
            if ((await ChangeAccess("role-access/" + clerk, new { version="x", cells=Array.Empty<string>() }, false)).StatusCode != System.Net.HttpStatusCode.BadRequest ||
                (await ChangeAccess("role-access/" + clerk, new { version="x", cells=Array.Empty<string>() })).StatusCode != System.Net.HttpStatusCode.Conflict)
                throw new Exception("Role ticks need an antiforgery token and the current version.");
            (await ChangeAccess("employee-role/1", new { roleId=clerk, current=Array.Empty<int>() })).EnsureSuccessStatusCode();
            await Tick("payroll/Create", "leave/Edit");
            await Expect("/payroll", allowed);
            await Expect("/payroll/add", allowed);
            await Expect("/payroll/701/edit", denied);
            await Expect("/leave/types", allowed);
            await Expect("/leave/types/add", denied);
            await Expect("/leave/types", denied, new() { ["Company"]="WhitehatOne", ["Name"]="Sneaky", ["Code"]="SNEAKY" });
            await Expect("/payroll/components", denied, new() { ["Id"]="701", ["Name"]="Changed", ["Code"]="PAGE" });
            await Expect("/payroll/components", denied, new() { ["input.Id"]="701", ["input.Name"]="Changed", ["input.Code"]="PAGE" });
            await Expect("/admin-records/components/701/status", denied, new() { ["originalActive"]="true", ["operation"]="delete" });
            await Expect("/admin-records/leave-types/701/status", denied, new() { ["originalActive"]="true", ["operation"]="delete" });
            await Expect("/access/role-permissions", System.Net.HttpStatusCode.Forbidden);
            foreach (var path in modulePages.Except(["/payroll", "/leave/types"])) await Expect(path, denied);
            var clerkPage = await member.GetStringAsync("/payroll");
            if (!clerkPage.Contains("data-module-can=\"View Create\"") || clerkPage.Contains("href=\"/attendance/employees\""))
                throw new Exception("The page must show only the ticked actions and modules.");
            await Tick();
            await Expect("/payroll", denied);
            (await ChangeAccess("employee-role/1", new { roleId=(int?)null, current=new[]{clerk} })).EnsureSuccessStatusCode();
            // The dashboard returns only the sections of the ticked modules.
            await Expect("/dashboard", denied);
            await Expect("/dashboard/data", denied);
            (await ChangeAccess("employee-role/1", new { roleId=clerk, current=Array.Empty<int>() })).EnsureSuccessStatusCode();
            await Tick("leave/View");
            var leaveOnly = await member.GetFromJsonAsync<JsonElement>("/dashboard/data");
            foreach (var section in new[] { "headcount", "today", "trend", "departments", "branches" })
                if (leaveOnly.GetProperty(section).ValueKind != JsonValueKind.Null) throw new Exception("Dashboard leaked " + section);
            var leaveOnlyPage = await member.GetStringAsync("/dashboard");
            if (leaveOnlyPage.Contains("id=\"dash-live\"") || leaveOnlyPage.Contains("id=\"dash-departments\"") || !leaveOnlyPage.Contains("id=\"dash-approvals\""))
                throw new Exception("Dashboard panels must follow the role.");
            await Tick();
            (await ChangeAccess("employee-role/1", new { roleId=(int?)null, current=new[]{clerk} })).EnsureSuccessStatusCode();
            var full = await http.GetFromJsonAsync<JsonElement>("/dashboard/data");
            if (full.GetProperty("trend").GetArrayLength() != 30 || full.GetProperty("headcount").GetProperty("active").GetInt32() < 1)
                throw new Exception("Dashboard figures for the administrator.");
            var none = await http.GetFromJsonAsync<JsonElement>("/dashboard/data?company=Nobody&trend=false");
            if (none.GetProperty("headcount").GetProperty("total").GetInt32() != 0 || none.GetProperty("activity").GetArrayLength() != 0 || none.GetProperty("trend").ValueKind != JsonValueKind.Null)
                throw new Exception("Dashboard company filter.");
            foreach (var controller in new[] { typeof(StaffController), typeof(SetupController), typeof(AdminActionsController), typeof(AttendanceManagementController), typeof(OrganizationController) })
                foreach (var action in controller.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                    if (!action.IsDefined(typeof(PermitAttribute), false)) throw new Exception($"{controller.Name}.{action.Name} has no permission check.");
            var sidebar = Regex.Match(await http.GetStringAsync("/attendance/calendar"), "<nav aria-label=\"Main navigation\">.*?</nav>", RegexOptions.Singleline).Value;
            foreach (Match menu in Regex.Matches(sidebar, "<details.*?</details>", RegexOptions.Singleline))
                if (Regex.Matches(menu.Value, "<a ").Count < 2) throw new Exception("A sidebar menu with one page must be a direct link.");
            if (Regex.Matches(sidebar, "aria-current").Count != 1) throw new Exception("Exactly one sidebar entry must be selected.");

            if ((int)signedIn.StatusCode != 302 || signedIn.Headers.Location?.OriginalString != "/attendance")
                throw new Exception("Employee login must open attendance.");
            var personal = await member.GetStringAsync("/attendance");
            var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(330));
            var month = new DateOnly(today.Year, today.Month, 1);
            if (personal.Contains("href=\"/dashboard\"") || personal.Contains("href=\"/dashboard/activity\"") ||
                !personal.Contains("href=\"/attendance/punch\"") || !personal.Contains("href=\"/attendance/history\"") ||
                personal.Contains("Employee dashboard") || personal.Contains("data-attendance-day=") ||
                !personal.Contains("class=\"attendance-today-card my-attendance-punch\"") ||
                !personal.Contains("My Job Schedule") || !personal.Contains("Punch Log") || !personal.Contains("id=\"punch-button\""))
                throw new Exception("Employee landing page must open Record attendance.");
            var capture = await member.GetStringAsync("/attendance/punch");
            if (!capture.Contains("Record attendance") || !(await member.GetStringAsync("/attendance/my-shift")).Contains("Assigned office"))
                throw new Exception("Employee capture or shift module.");
            var punchToken = await Token(member, "/attendance/punch");
            var punchId = Guid.NewGuid().ToString();
            Task<HttpResponseMessage> Preflight(string path, Dictionary<string, string> fields)
            {
                fields["__RequestVerificationToken"] = punchToken;
                return member.PostAsync(path, new FormUrlEncodedContent(fields));
            }
            var wrongOrder = await Preflight("/attendance/punch-time", new() { ["RequestId"]=punchId, ["CheckIn"]="true" });
            var correctOrder = await Preflight("/attendance/punch-time", new() { ["RequestId"]=punchId, ["CheckIn"]="false" });
            var wrongLocation = await Preflight("/attendance/punch-location", new() { ["Latitude"]="0", ["Longitude"]="0" });
            var correctLocation = await Preflight("/attendance/punch-location", new() { ["Latitude"]="20", ["Longitude"]="80" });
            if ((int)wrongOrder.StatusCode != 400 || !correctOrder.IsSuccessStatusCode ||
                (int)wrongLocation.StatusCode != 400 || !correctLocation.IsSuccessStatusCode)
                throw new Exception("Attendance time and location preflight checks failed.");
            var monthly = await member.GetStringAsync("/attendance/history");
            if (Regex.Matches(monthly, "data-attendance-day=").Count != DateTime.DaysInMonth(today.Year, today.Month) ||
                !monthly.Contains(month.ToString("MMMM yyyy")) || !monthly.Contains("aria-label=\"Previous month\""))
                throw new Exception("Employee monthly history.");
            var previousMonth = month.AddMonths(-1);
            var previous = await member.GetStringAsync("/attendance/history?month=" + previousMonth.ToString("yyyy-MM"));
            if (Regex.Matches(previous, "data-attendance-day=").Count != DateTime.DaysInMonth(previousMonth.Year, previousMonth.Month) ||
                !previous.Contains(previousMonth.ToString("MMMM yyyy")) || !previous.Contains("aria-label=\"Next month\""))
                throw new Exception("Previous month navigation failed.");
            var redirected = await member.GetAsync("/dashboard");
            var activityRedirect = await member.GetAsync("/dashboard/activity");
            if (redirected.Headers.Location?.OriginalString != "/attendance" || activityRedirect.Headers.Location?.OriginalString != "/attendance" ||
                (await member.GetAsync("/dashboard/activity/list")).IsSuccessStatusCode)
                throw new Exception("Employee activity access was not restricted.");
            var leavePage = await member.GetStringAsync("/leave");
            if (!leavePage.Contains("href=\"/leave/add\"") || leavePage.Contains("modal")) throw new Exception("Leave list must link to a separate Add page.");
            var leaveToken = await Token(member, "/leave/add");
            async Task<HttpResponseMessage> Leave(HttpClient client, string path, string token, string days = "1") => await client.PostAsync("/leave/applications" + path,
                new FormUrlEncodedContent(new Dictionary<string,string> { ["LeaveTypeId"]="701", ["StartDate"]="2027-01-04", ["EndDate"]="2027-01-05",
                    ["RequestedDays"]=days, ["HalfDay"]="false", ["Reason"]="Family", ["__RequestVerificationToken"]=token }));
            if ((int)(await Leave(member, "", leaveToken, "0")).StatusCode != 400) throw new Exception("Leave days must be positive.");
            var applied = await Leave(member, "", leaveToken);
            applied.EnsureSuccessStatusCode();
            var leaveId = (await applied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
            if (!(await member.GetStringAsync($"/leave/{leaveId}/edit")).Contains("Back to List")) throw new Exception("Leave edit page.");
            (await Leave(member, $"/{leaveId}/edit", leaveToken, "2")).EnsureSuccessStatusCode();
            // The administrator is a different employee, so this personal application must stay hidden.
            if ((int)(await other.GetAsync($"/leave/{leaveId}/edit")).StatusCode != 404 ||
                (int)(await Leave(other, $"/{leaveId}/edit", await Token(other, "/leave/add"))).StatusCode != 404)
                throw new Exception("Leave applications must be isolated by employee.");
            (await Leave(member, $"/{leaveId}/cancel", leaveToken)).EnsureSuccessStatusCode();
            var leaveRows = await member.GetFromJsonAsync<JsonElement>("/leave/applications");
            if (leaveRows.GetArrayLength() != 1 || leaveRows[0].GetProperty("status").GetString() != "Cancelled" || leaveRows[0].GetProperty("requestedDays").GetDecimal() != 2)
                throw new Exception("Cancelled leave must remain in history.");
            if ((int)(await Leave(member, $"/{leaveId}/edit", leaveToken)).StatusCode != 409) throw new Exception("Cancelled leave cannot be edited.");
            if ((await member.PostAsync("/admin-records/offices/1/delete", new FormUrlEncodedContent(new Dictionary<string,string> { ["__RequestVerificationToken"]=leaveToken }))).IsSuccessStatusCode)
                throw new Exception("Employee accessed admin deletes.");
            if ((await member.GetAsync("/attendance/manual")).IsSuccessStatusCode)
                throw new Exception("Employee accessed manual attendance.");
            if ((await member.GetAsync(calendarPath)).IsSuccessStatusCode || (await member.GetAsync(timecardPath)).IsSuccessStatusCode)
                throw new Exception("Employee accessed admin attendance views.");
        }
        using (var hr = new HttpClient { BaseAddress = http.BaseAddress })
        {
            var hrLogin = await hr.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string,string> {
                ["Email"]="hr@example.org", ["Password"]=password, ["__RequestVerificationToken"]=await Token(hr,"/")
            }));
            hrLogin.EnsureSuccessStatusCode();
            var hrDashboard = await hr.GetStringAsync("/dashboard");
            if (hrDashboard.Contains("id=\"dashboard-modules\"") || !hrDashboard.Contains("href=\"/leave/types\"") || hrDashboard.Contains("/dashboard/activity"))
                throw new Exception("HR dashboard must offer only permitted modules, in the sidebar alone.");
            const string manualPage = "/attendance/manual?employeeId=1";
            var manual = await hr.GetStringAsync(manualPage);
            if (!manual.Contains("Record clock-out") || !manual.Contains("href=\"/attendance/manual\""))
                throw new Exception("HR manual attendance page unavailable.");
            var recorded = await hr.PostAsync("/attendance/manual", new FormUrlEncodedContent(new Dictionary<string,string> {
                ["employeeId"]="1", ["checkIn"]="false", ["requestId"]=Guid.NewGuid().ToString(),
                ["reason"]="Witnessed employee departure", ["__RequestVerificationToken"]=await Token(hr,manualPage)
            }));
            var confirmation = await recorded.Content.ReadAsStringAsync();
            if (!recorded.IsSuccessStatusCode || !confirmation.Contains("Manual clock-out recorded successfully") ||
                !confirmation.Contains("Record clock-in")) throw new Exception("HR manual punch was not recorded.");
            using var scope = app.Services.CreateScope();
            var data = scope.ServiceProvider.GetRequiredService<Accounts>();
            var audit = await data.Set<ManualEntry>().Include(m => m.Punch).SingleAsync();
            var hrUser = await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("hr@example.org");
            if (audit.ApprovedBy != hrUser!.Id || audit.Reason != "Witnessed employee departure" || audit.Punch.CheckIn)
                throw new Exception("Manual punch audit was not linked to HR.");
            var approvedTimecard = await hr.GetStringAsync(timecardPath);
            if (!approvedTimecard.Contains("Witnessed employee departure") || !approvedTimecard.Contains("hr@example.org"))
                throw new Exception("Timecard did not show the manual attendance approval.");
        }
        static async Task<string> Token(HttpClient client, string path)
        {
            var page = await client.GetStringAsync(path);
            return Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"").Groups[1].Value;
        }
        await Post("/account/profile", new() { ["DisplayName"]="Example User", ["Phone"]="9876543210" });
        if (!(await http.GetStringAsync("/dashboard")).Contains("Example User") ||
            !(await http.GetStringAsync("/account/profile")).Contains("9876543210")) throw new Exception("Profile");
        using var photo = new MultipartFormDataContent();
        photo.Add(new StringContent(await Token(http, "/account/photo")), "__RequestVerificationToken");
        photo.Add(new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAQAAAAEACAYAAABccqhmAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAEVSURBVHhe7cExAQAAAMKg9U/tawigAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB4AwE8AAFBxdM7AAAAAElFTkSuQmCC")), "image", "avatar.png");
        var saved = await http.PostAsync("/account/photo", photo);
        if (!(await saved.Content.ReadAsStringAsync()).Contains("data:image/png;base64,")) throw new Exception("Photo");
        await Post("/account/photo", new() { ["remove"]="true" });
        if ((await http.GetStringAsync("/dashboard")).Contains("data:image/png;base64,")) throw new Exception("Remove photo");
        if (!(await other.GetStringAsync("/dashboard")).Contains("Example User")) throw new Exception("Other session");
        const string next = "OnlyForTesting!123";
        foreach(var (module,title,code) in new[]{("companies","WhitehatOne","WHO"),("departments","Service","SERVICE"),("designations","Coordinator","COORD")})
            (await ChangeAccess(module+"/save/0",new {name=title,code,company="WhitehatOne"})).EnsureSuccessStatusCode();
        var newOffice=await ChangeAccess("locations/save/0",new {name="Service centre",code="SC",company="WhitehatOne",latitude=12,longitude=77,radiusMeters=100});
        newOffice.EnsureSuccessStatusCode();
        var officeKey=(await newOffice.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("officeId").GetInt32();
        var imported=await ChangeAccess("workforce/import",new {csv=$"Name,Email,Company,Department,Designation,OfficeId,ShiftId\nStaff Import,import@example.org,WhitehatOne,Service,Coordinator,{officeKey},1\nInvalid row"});
        imported.EnsureSuccessStatusCode();
        var summary=await imported.Content.ReadFromJsonAsync<JsonElement>();
        if(summary.GetProperty("inserted").GetInt32()!=1 || summary.GetProperty("errors").GetArrayLength()!=1)
            throw new Exception("Import validation: "+summary);
        var staffGrid=await http.GetFromJsonAsync<JsonElement>("/access/workforce/list?search=Staff%20Import");
        var hired=staffGrid.GetProperty("data")[0];var hiredId=hired.GetProperty("id").GetInt32();
        foreach(var tab in new[]{"overview","employment","attendance","leaves","salary","documents","responsibilities","performance","assets","activity-history"})
            (await http.GetAsync($"/access/workforce/profile/{hiredId}/{tab}")).EnsureSuccessStatusCode();
        (await ChangeAccess($"workforce/profile/{hiredId}/personal",new{revision=hired.GetProperty("revision").GetInt32(),mobile="9876543210"})).EnsureSuccessStatusCode();
        async Task<string> Change(string current)
        {
            var result = await http.PostAsync("/account/password", new FormUrlEncodedContent(new Dictionary<string,string> {
                ["CurrentPassword"]=current, ["NewPassword"]=next, ["ConfirmPassword"]=next,
                ["__RequestVerificationToken"]=await Token(http,"/account/password")
            }));
            return await result.Content.ReadAsStringAsync();
        }
        if (!(await Change("incorrect")).Contains("validation-summary-errors")) throw new Exception("Current password");
        if (!(await Change(password)).Contains("Password changed.")) throw new Exception("Password update");
        using var expired = await other.GetAsync("/dashboard");
        if (expired.RequestMessage?.RequestUri?.AbsolutePath != "/" ||
            !(await expired.Content.ReadAsStringAsync()).Contains("action=\"/login\"")) throw new Exception("Session invalidation");
        await Post("/login", new() { ["Email"]=email, ["Password"]=next });
        if (!(await http.GetStringAsync("/dashboard")).Contains("Example User")) throw new Exception("New login");
    }
}
