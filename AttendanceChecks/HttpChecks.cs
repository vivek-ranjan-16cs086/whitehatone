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
        await attendance.AddShift(new("Early", new TimeOnly(0, 0), 0, 240, 480, true) { ClockInFrom = new(0, 0), ClockInUntil = new(23, 59) });
        var today = attendance.Today;
        string[] names = ["Asha Rao","Vikram Shah","Neha Gupta","Imran Khan","Priya Nair","Rahul Das","Sara Thomas","Kabir Mehta","Leela Iyer","Dev Patel","Mina Roy","Omar Sheikh"];
        string[] departments = ["Operations","Sales","Technology"];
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
            if (i is 1 or 5) db.Add(new AttendanceRequest { EmployeeId=employee.Id, Type="MissedPunch", RequestDate=today.AddDays(-1), Reason="Forgot to clock out", SubmittedBy=employee.UserId, SubmittedUtc=DateTimeOffset.UtcNow.AddHours(-5) });
        }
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
                await attendance.AddShift(new("Day", new TimeOnly(10, 0), 10, 240, 480, true) { ClockInFrom = new(0, 0), ClockInUntil = new(23, 59) });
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
        if (!(await http.GetStringAsync("/dashboard")).Contains("class=\"stats\"")) throw new Exception("Dashboard figures");
        // Modules that were removed must not answer at all, even for the administrator.
        foreach (var path in new[] { "/leave", "/leave/types", "/payroll", "/performance", "/work", "/enterprise/recruitment", "/enterprise/hr", "/organization/companies", "/dashboard/activity",
            "/access/locations", "/access/branches", "/access/salary-records", "/access/leave-records", "/access/performance-records", "/access/grades/list" })
            if ((await http.GetAsync(path)).StatusCode != System.Net.HttpStatusCode.NotFound) throw new Exception("Removed module still answers: " + path);
        if (Regex.IsMatch(rail, "href=\"/(payroll|performance|work|enterprise|organization|dashboard/activity)")) throw new Exception("Removed module in the sidebar.");
        if (!Regex.Matches(rail, "data-nav-group=\"([^\"]+)\"").Select(m => m.Groups[1].Value).SequenceEqual(["Company Management", "Access Management", "Employees", "Attendance", "Leave &amp; Holidays", "Payroll", "My account"]))
            throw new Exception("Sidebar modules: " + string.Join(", ", Regex.Matches(rail, "data-nav-group=\"([^\"]+)\"").Select(m => m.Groups[1].Value)));
        // The modules that the SQL file adds by default complete the agreed menu.
        var setup = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "WhitehatOne.complete.sql"));
        var defaults10 = Regex.Matches(setup, @"SELECT '([a-z-]+)'(?: AS Code)?,'([^']+)'(?: AS Name)?,'([^']+)'(?: AS Category)?,(\d+)")
            .Select(m => new AccessRecord { Page = "modules", Code = m.Groups[1].Value, Name = m.Groups[2].Value, Category = m.Groups[3].Value, Priority = int.Parse(m.Groups[4].Value), Revision = 1 }).ToArray();
        foreach (var module in PermissionCatalog.Modules)
            if (!defaults10.Any(d => d.Code == module.Key && d.Name == module.Title && d.Category == module.Group)) throw new Exception("The SQL file lacks the built-in module " + module.Key);
        using (var scope = app.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<Accounts>();
            var pending = defaults10.Where(d => !PermissionCatalog.BuiltIn(d.Code!)).ToArray();
            store.AddRange(pending);
            await store.SaveChangesAsync();
            var full = await http.GetStringAsync("/dashboard");
            string[] agreed = ["Company Management: Companies, Departments, Company Policies", "Access Management: Modules, Roles, Permissions",
                "Employees: Employee Directory, Job Responsibilities, Asset Inventory, Onboarding, Offboarding", "Attendance: Attendance Records, Shifts & Rosters, Attendance Requests, Attendance Settings",
                "Leave & Holidays: Leave Management, Leave Policies, Holiday Calendar", "Payroll: Salary Structures, Payroll Processing, Salary Advances, Reimbursements & Adjustments",
                "Performance Management: Goals & KPIs, Performance Reviews, Appraisals",
                "Reports: HR Reports, Attendance & Leave Reports, Payroll Reports", "My account: My attendance, Profile, Photo, Password"];
            var menu = Regex.Matches(full, "data-nav-group=\"([^\"]+)\".*?</details>", RegexOptions.Singleline).Select(g => System.Net.WebUtility.HtmlDecode(g.Groups[1].Value + ": " +
                string.Join(", ", Regex.Matches(g.Value, "<a href=\"[^\"]+\" title=\"([^\"]+)\"").Select(m => m.Groups[1].Value)))).ToArray();
            if (!menu.SequenceEqual(agreed)) throw new Exception("Default modules: " + string.Join(" | ", menu));
            foreach (var name in new[] { "Employee Management", "Attendance Management", "Payroll Management", "Performance Management", "Pay Adjustments" })
                if (!full.Contains("-label\">" + name + "</span>")) throw new Exception("Sidebar name: " + name);
            foreach (var module in pending) await http.GetStringAsync("/modules/" + module.Code);
            store.RemoveRange(pending);
            await store.SaveChangesAsync();
        }
        // The final menu: titles per group, with related pages as tabs of one entry.
        string[] Titles(string group) => [..Regex.Matches(Regex.Match(rail, "data-nav-group=\"" + group + "\".*?</details>", RegexOptions.Singleline).Value, "<a href=\"[^\"]+\" title=\"([^\"]+)\"").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))];
        foreach (var (group, titles) in new (string, string[])[] { ("Company Management", ["Companies", "Departments", "Company Policies"]), ("Access Management", ["Modules", "Roles", "Permissions"]),
            ("Employees", ["Employee Directory", "Job Responsibilities", "Asset Inventory"]), ("Attendance", ["Attendance Records", "Shifts & Rosters", "Attendance Requests"]), ("My account", ["My attendance", "Profile", "Photo", "Password"]) })
            if (!Titles(group).SequenceEqual(titles)) throw new Exception(group + " menu: " + string.Join(", ", Titles(group)));
        foreach (var (page, tabs) in new (string, string[])[] { ("/attendance/calendar", ["/attendance/reports", "/attendance/calendar", "/attendance/manual"]), ("/assets/allocations", ["/assets/inventory", "/assets/allocations"]) })
        {
            var bar = Regex.Match(await http.GetStringAsync(page), "<nav class=\"module-tabs\".*?</nav>", RegexOptions.Singleline).Value;
            if (!Regex.Matches(bar, "href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).SequenceEqual(tabs) || !Regex.IsMatch(bar, "href=\"" + page + "\" aria-current=\"page\"")) throw new Exception("Tabs of " + page + ": " + bar);
        }
        if (!(await http.GetStringAsync("/attendance/shifts")).Contains("id=\"shifts\""))
            throw new Exception("Shift navigation");
        var branch = new Dictionary<string,string> { ["Name"]="HQ", ["Address"]="12 Park Street", ["City"]="Kolkata", ["State"]="West Bengal", ["Latitude"]="20", ["Longitude"]="80", ["RadiusMeters"]="100", ["Active"]="true" };
        await Post("/attendance/office", branch);
        await Post("/attendance/shift", new() { ["Name"]="Day", ["Start"]="10:30", ["ClockInFrom"]="00:00", ["ClockInUntil"]="23:59", ["GraceMinutes"]="10", ["HalfDayMinutes"]="240", ["FullDayMinutes"]="480", ["MultiplePunches"]="true" });
        const string directory = "/attendance/employees", rolesPath = "/attendance/roles";
        var defaults = await http.GetStringAsync(rolesPath);
        if (!defaults.Contains("Developer") || !defaults.Contains("Sales") || !defaults.Contains("HR"))
            throw new Exception("Initial roles");
        // The Employees menu stays short; the other records are sections of the employee page.
        var employeesMenu = Regex.Match(rail, "data-nav-group=\"Employees\".*?</details>", RegexOptions.Singleline).Value;
        if (!Regex.Matches(employeesMenu, "<a href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).SequenceEqual([directory, rolesPath, "/assets/inventory"])) throw new Exception("Employees menu: " + employeesMenu);
        await http.GetStringAsync(rolesPath + "/add");
        await Post(rolesPath + "/add", new() { ["Name"] = "Operations" });
        await http.GetStringAsync(rolesPath + "/4/edit");
        if (!(await http.GetStringAsync(directory + "/add")).Contains("Operations")) throw new Exception("Role choices");
        var input = new Dictionary<string,string> { ["Email"]="employee@example.org", ["Name"]="Tester", ["Code"]="TYPED-19", ["Joined"]="2025-01-01",
            ["Department"]="IT", ["Designation"]="Dev", ["OfficeId"]="1", ["ShiftId"]="1", ["JobRoleId"]="3" };
        await Post(directory + "/add", input);
        var editor = await http.GetStringAsync(directory + "/1/edit");
        if (!editor.Contains("Tester") || !editor.Contains("EMP-00001") || editor.Contains("TYPED-19") || !editor.Contains("2025-01-01")) throw new Exception("Edit form");
        using (var scope = app.Services.CreateScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<Accounts>();
            data.Add(new AttendanceRequest { Id=701, EmployeeId=1, Type="MissedPunch", Reason="Page check", SubmittedBy="test" });
            await data.SaveChangesAsync();
        }
        foreach(var route in new[]{"/attendance/admin/management"})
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
        // A branch is stored as active true or false; an inactive one keeps its people but takes nobody new.
        async Task<Office> SavedBranch()
        {
            using var scope = app.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<Accounts>().Set<Office>().AsNoTracking().SingleAsync(o => o.Id == 1);
        }
        if (await SavedBranch() is not { Active: true, City: "Kolkata" }) throw new Exception("Branch details were not saved.");
        branch["Active"] = "false";
        await Post("/attendance/offices/1/edit", branch);
        if ((await SavedBranch()).Active) throw new Exception("The branch is still active.");
        if ((await http.GetStringAsync(directory + "/add")).Contains(">HQ</option>")) throw new Exception("An inactive branch is offered for a new employee.");
        if (!(await http.GetStringAsync(directory + "/1/edit")).Contains(">HQ</option>")) throw new Exception("An employee lost the inactive branch.");
        branch["Active"] = "true";
        await Post("/attendance/offices/1/edit", branch);
        // The former companies page leads to the list; departments follow a renamed company, which then cannot be deleted.
        if (!(await http.GetStringAsync("/access/companies")).Contains("Company name")) throw new Exception("Companies page.");
        await http.GetStringAsync("/access/departments");
        async Task<bool> Department(string company) => (await http.GetStringAsync("/access/departments/list?length=100")).Contains("\"company\":\"" + company + "\"");
        if (!await Department("HQ")) throw new Exception("Departments in use are not listed under their company.");
        branch["Name"] = "Head office";
        await Post("/attendance/offices/1/edit", branch);
        if (await Department("HQ") || !await Department("Head office")) throw new Exception("Departments did not follow the renamed company.");
        branch["Name"] = "HQ";
        await Post("/attendance/offices/1/edit", branch);
        foreach(var route in new[]{"/attendance/offices", "/attendance/shifts"})
            foreach(var suffix in new[]{"/add", "/1/edit"})
                (await http.GetAsync(route+suffix)).EnsureSuccessStatusCode();
        async Task<HttpResponseMessage> AdminAction(string route, bool active, bool csrf=true)
        {
            var fields = new Dictionary<string,string> { ["originalActive"]=active.ToString() };
            if(csrf)fields["__RequestVerificationToken"]=accessToken;
            return await http.PostAsync(route, new FormUrlEncodedContent(fields));
        }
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
            data.Add(new AttendanceRequest { Id=801, EmployeeId=1, Type="MissedPunch", Reason="Reviewed", SubmittedBy="test", Status="Approved" });
            // The former office location list linked one row to every office.
            data.Add(new AccessRecord { Id=8801, Page="locations", Name="Unused office", Code="OFF-801", OfficeId=801 });
            data.Add(new AccessRecord { Id=8802, Page="modules", Name="Payroll", Code="payroll", Category="Payroll" });
            await data.SaveChangesAsync();
        }
        await ExpectDelete("attendance-requests/701", System.Net.HttpStatusCode.BadRequest, false);
        foreach (var used in new[] { "offices/1", "shifts/1", "job-roles/3", "attendance-requests/801" })
            await ExpectDelete(used, conflict);
        foreach (var unused in new[] { "offices/801", "shifts/801", "job-roles/801", "attendance-requests/701" })
        {
            await ExpectDelete(unused, ok);
            await ExpectDelete(unused, System.Net.HttpStatusCode.NotFound);
        }
        using (var scope = app.Services.CreateScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<Accounts>();
            if (!await data.Set<SecurityAuditRecord>().AnyAsync(x => x.EntityType == "Office" && x.EntityId == "801" && x.Action == "Deleted"))
                throw new Exception("Deletes must be audited.");
        }
        if ((await http.GetStringAsync("/access/modules/list?length=100")).Contains("\"payroll\"") || (await http.GetStringAsync("/access/role-permissions")).Contains("\"payroll\""))
            throw new Exception("A stored row of a removed module must stay hidden.");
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
        var dashboard = await http.GetFromJsonAsync<System.Text.Json.JsonElement>(root+"me/dashboard");
        var punched = dashboard.GetProperty("profile").GetProperty("today").GetProperty("punches")[0];
        var photoUrl = punched.GetProperty("photoUrl").GetString();
        if (photoUrl == null || !photoUrl.EndsWith($"/api/v1/attendance/punches/{punched.GetProperty("id").GetInt32()}/photo") || punched.TryGetProperty("photo", out _))
            throw new Exception("Dashboard photo address: " + punched);
        using (var image = await http.GetAsync(photoUrl))
            if (image.Content.Headers.ContentType?.MediaType != "image/jpeg" || !(await image.Content.ReadAsByteArrayAsync()).SequenceEqual(new byte[] { 1 }))
                throw new Exception("Punch photo: " + image.StatusCode);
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
                if (form != null) form["__RequestVerificationToken"] = await Token(member, "/account/profile");
                using var reply = form == null ? await member.GetAsync(path) : await member.PostAsync(path, new FormUrlEncodedContent(form));
                if (reply.StatusCode != status) throw new Exception($"{path}: expected {status}, got {reply.StatusCode}");
            }
            const System.Net.HttpStatusCode denied = System.Net.HttpStatusCode.Redirect, allowed = System.Net.HttpStatusCode.OK;
            string[] modulePages = ["/attendance/employees","/attendance/roles","/attendance/reports","/attendance/calendar","/attendance/manual","/attendance/shifts",
                "/attendance/manage","/attendance/admin/management"];
            foreach (var path in modulePages) await Expect(path, denied);
            var clerkReply = await ChangeAccess("roles/save/0", new { name="Clerk", code="CLERK", company="WhitehatOne" });
            clerkReply.EnsureSuccessStatusCode();
            var clerk = (await clerkReply.Content.ReadFromJsonAsync<AccessRecord>())!.Id;
            string[] ownCells = [..PermissionCatalog.OwnPages.Select(p => p.Key + "/View")];
            Task Tick(params string[] cells) => TickAll([..cells, ..ownCells]);
            async Task TickAll(params string[] cells)
            {
                var before = await http.GetFromJsonAsync<RoleAccess>("/access/role-access/" + clerk);
                (await ChangeAccess("role-access/" + clerk, new { version = before!.Version, cells })).EnsureSuccessStatusCode();
            }
            if ((await ChangeAccess("role-access/" + clerk, new { version="x", cells=Array.Empty<string>() }, false)).StatusCode != System.Net.HttpStatusCode.BadRequest ||
                (await ChangeAccess("role-access/" + clerk, new { version="x", cells=Array.Empty<string>() })).StatusCode != System.Net.HttpStatusCode.Conflict)
                throw new Exception("Role ticks need an antiforgery token and the current version.");
            // The employee form offers the same roles and saves the choice with the employee.
            async Task SaveRoleOnForm(int? role, params int[] current)
            {
                var page = await http.GetStringAsync(directory + "/1/edit");
                if (!page.Contains("name=\"roleId\"")) throw new Exception("The employee form has no role.");
                var form = new List<KeyValuePair<string,string>>(input.Where(f => f.Key != "Revision" && f.Key != "__RequestVerificationToken"));
                form.AddRange([new("Revision", Regex.Match(page, "name=\"Revision\"[^>]*value=\"(\\d+)\"").Groups[1].Value), new("__RequestVerificationToken", await Token(http, directory + "/1/edit")), new("roleId", role?.ToString() ?? "")]);
                form.AddRange(current.Select(c => new KeyValuePair<string,string>("currentRoles", c.ToString())));
                using var post = new HttpRequestMessage(HttpMethod.Post, directory + "/1/edit") { Content = new FormUrlEncodedContent(form) };
                post.Headers.Add("X-Requested-With", "XMLHttpRequest");
                var reply = await http.SendAsync(post);
                if (!reply.IsSuccessStatusCode) throw new Exception("Role on the employee form: " + await reply.Content.ReadAsStringAsync());
            }
            async Task<string?> ListedRole() => (await http.GetFromJsonAsync<JsonElement>("/attendance/employees/data?search=Updated")).GetProperty("data")[0].GetProperty("role").GetString();
            await SaveRoleOnForm(clerk);
            if (await ListedRole() is not { Length: > 0 }) throw new Exception("The role is missing in the employee list.");
            await SaveRoleOnForm(null, clerk);
            if (await ListedRole() != null) throw new Exception("The role was not removed.");
            (await ChangeAccess("employee-role/1", new { roleId=clerk, current=Array.Empty<int>() })).EnsureSuccessStatusCode();
            await Tick("attendance/Create", "employees/Edit");
            await Expect("/attendance/admin/management", allowed);
            await Expect("/attendance/admin/management/add", allowed);
            await Expect("/attendance/admin/management/801/edit", denied);
            await Expect("/attendance/employees", allowed);
            await Expect("/attendance/employees/add", denied);
            await Expect("/attendance/employees/add", denied, new() { ["Name"]="Sneaky", ["Email"]="sneaky@example.org" });
            await Expect("/attendance/admin/requests/801/decision", denied, new() { ["decision"]="Approved" });
            await Expect("/admin-records/attendance-requests/801/delete", denied, new());
            await Expect("/admin-records/job-roles/3/delete", denied, new());
            await Expect("/access/choices/offices", System.Net.HttpStatusCode.Forbidden);
            await Expect("/access/role-permissions", System.Net.HttpStatusCode.Forbidden);
            foreach (var path in new[] { "/attendance/shifts", "/attendance/manage" }) await Expect(path, denied);
            var clerkPage = await member.GetStringAsync("/attendance/admin/management");
            if (!clerkPage.Contains("data-module-can=\"View Create\"") || clerkPage.Contains("href=\"/attendance/shifts\""))
                throw new Exception("The page must show only the ticked actions and modules.");
            var matrix = await http.GetStringAsync("/access/role-permissions");
            if (Regex.IsMatch(matrix, "value=\"[a-z-]+/(Approve|Export)\"") || Regex.IsMatch(matrix, "<option value=\"\\d+\">Super Admin") || !matrix.Contains(">Clerk"))
                throw new Exception("Permission screen columns or roles.");
            // The employee page shows a section only to people who may see those records.
            await Tick("employees/View");
            var limited = await member.GetStringAsync("/attendance/employees/2/view");
            if (limited.Contains("Mobile number") || limited.Contains("/access/") && limited.Contains("?employee=") || limited.Contains("Recent attendance") || limited.Contains("Edit employee") || limited.Contains("data-switch"))
                throw new Exception("Employee page shows more than the role allows.");
            await Tick("employees/View", "documents/View");
            limited = await member.GetStringAsync("/attendance/employees/2/view");
            if (!limited.Contains("<h2>Documents</h2>") || limited.Contains("<h2>Assets</h2>") || limited.Contains("href=\"/access/documents\"")) throw new Exception("Employee page sections.");
            // Without the Employees list there is no employee page, so the records keep their own link.
            await Tick("documents/View");
            await Expect("/attendance/employees/2/view", denied);
            if (!(await member.GetStringAsync("/attendance")).Contains("href=\"/access/documents\"")) throw new Exception("Documents link missing for a documents-only role.");
            // An added module appears in its sidebar group, only for people whose role may view it.
            async Task<AccessRecord> SaveModule(int id, object body)
            { var reply = await ChangeAccess("modules/save/" + id, body); reply.EnsureSuccessStatusCode(); return (await reply.Content.ReadFromJsonAsync<AccessRecord>())!; }
            static string Menu(string html, string group) => Regex.Match(html, "<details[^>]*data-nav-group=\"" + group + "\".*?</details>", RegexOptions.Singleline).Value;
            const string visitorLink = "href=\"/modules/visitor-desk\"";
            var visitor = await SaveModule(0, new { name="Visitor desk", category="attendance", description="Front desk visitors", active=true });
            if (visitor.Category != "Attendance" || !Menu(await http.GetStringAsync("/dashboard"), "Attendance").Contains(visitorLink)) throw new Exception("Added module missing from its sidebar group.");
            if ((await member.GetStringAsync("/attendance")).Contains(visitorLink)) throw new Exception("Added module shown without permission.");
            await Expect("/modules/visitor-desk", denied);
            await Tick("attendance/View", "visitor-desk/View");
            await Expect("/modules/visitor-desk", allowed);
            if (!Menu(await member.GetStringAsync("/modules/visitor-desk"), "Attendance").Contains(visitorLink)) throw new Exception("Permitted module missing from the sidebar group.");
            visitor = await SaveModule(visitor.Id, new { name="Visitor desk", category="Front office", active=true, revision=visitor.Revision });
            if (Menu(await member.GetStringAsync("/attendance"), "Attendance").Contains(visitorLink) || !(await member.GetStringAsync("/attendance")).Contains(visitorLink)) throw new Exception("Moving a module must move its sidebar link.");
            visitor = await SaveModule(visitor.Id, new { name="Visitor desk", category="Front office", active=false, revision=visitor.Revision });
            if ((await member.GetStringAsync("/attendance")).Contains(visitorLink) || (await http.GetStringAsync("/dashboard")).Contains(visitorLink)) throw new Exception("Inactive module still in the sidebar.");
            await Expect("/modules/visitor-desk", System.Net.HttpStatusCode.NotFound);
            await Expect("/modules/payroll", System.Net.HttpStatusCode.NotFound);
            await Tick();
            await Expect("/attendance/reports", denied);
            // The employee's own pages can be switched off one by one, on the website and in the mobile app.
            (string Key, string Url)[] ownUrls = [("own-attendance", "/attendance/punch"), ("own-history", "/attendance/history"), ("own-shift", "/attendance/my-shift"),
                ("own-leave", "/leave/my"), ("own-payslips", "/salary/my"), ("own-profile", "/account/profile")];
            foreach (var (_, url) in ownUrls) await Expect(url, allowed);
            foreach (var (key, url) in ownUrls)
            {
                await TickAll([..ownCells.Where(c => c != key + "/View")]);
                using (var reply = await member.GetAsync(url))
                    if (reply.StatusCode != System.Net.HttpStatusCode.Redirect || reply.Headers.Location?.OriginalString != "/attendance") throw new Exception(key + " is still open.");
                foreach (var (kept, otherUrl) in ownUrls.Where(o => o.Key != key))
                {
                    var page = await member.GetStringAsync(otherUrl);
                    if (page.Contains("href=\"" + url + "\"")) throw new Exception($"{otherUrl} still links to {url}.");
                    if (!page.Contains("href=\"" + ownUrls.First(o => o.Key != key && o.Key != kept).Url + "\"")) throw new Exception(otherUrl + " lost another own page.");
                }
                var mobileTime = await http.PostAsJsonAsync(root + "me/punch-time", new PunchTimeRequest(Guid.NewGuid(), false));
                if (mobileTime.StatusCode == System.Net.HttpStatusCode.Forbidden != (key == "own-attendance")) throw new Exception("Mobile attendance with " + key + " off: " + mobileTime.StatusCode);
                if ((await http.GetAsync(root + "me/dashboard")).StatusCode == System.Net.HttpStatusCode.Forbidden != (key == "own-history")) throw new Exception("Mobile history with " + key + " off.");
            }
            await TickAll("own-leave/View");
            using (var landing = await member.GetAsync("/attendance"))
                if (landing.Headers.Location?.OriginalString != "/leave/my") throw new Exception("The first remaining page must open.");
            await TickAll();
            using (var landing = await member.GetAsync("/attendance"))
                if (landing.Headers.Location?.OriginalString != "/account/password") throw new Exception("Only the password page is left.");
            await Expect("/account/password", allowed);
            foreach (var path in new[] { "/attendance/punch-camera", "/account/profile", "/leave/my" })
            {
                using var refused = await member.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string,string> { ["CheckIn"]="true", ["__RequestVerificationToken"]=await Token(member, "/account/password") }));
                if (refused.StatusCode != System.Net.HttpStatusCode.Forbidden) throw new Exception(path + " still accepts data: " + refused.StatusCode);
            }
            await Tick();
            foreach (var (_, url) in ownUrls) await Expect(url, allowed);
            (await ChangeAccess("employee-role/1", new { roleId=(int?)null, current=new[]{clerk} })).EnsureSuccessStatusCode();
            // The dashboard returns only the sections of the ticked modules.
            await Expect("/dashboard", denied);
            await Expect("/dashboard/data", denied);
            (await ChangeAccess("employee-role/1", new { roleId=clerk, current=Array.Empty<int>() })).EnsureSuccessStatusCode();
            await Tick("attendance/View");
            var attendanceOnly = await member.GetFromJsonAsync<JsonElement>("/dashboard/data");
            foreach (var section in new[] { "headcount", "departments", "branches" })
                if (attendanceOnly.GetProperty(section).ValueKind != JsonValueKind.Null) throw new Exception("Dashboard leaked " + section);
            var attendancePage = await member.GetStringAsync("/dashboard");
            if (!attendancePage.Contains("id=\"dash-live\"") || attendancePage.Contains("id=\"dash-departments\"") || attendancePage.Contains("id=\"dash-upcoming\"") || !attendancePage.Contains("id=\"dash-approvals\""))
                throw new Exception("Dashboard panels must follow the role.");
            await Tick();
            (await ChangeAccess("employee-role/1", new { roleId=(int?)null, current=new[]{clerk} })).EnsureSuccessStatusCode();
            var full = await http.GetFromJsonAsync<JsonElement>("/dashboard/data");
            if (full.GetProperty("trend").GetArrayLength() != 30 || full.GetProperty("headcount").GetProperty("active").GetInt32() < 1)
                throw new Exception("Dashboard figures for the administrator.");
            var none = await http.GetFromJsonAsync<JsonElement>("/dashboard/data?company=Nobody&trend=false");
            if (none.GetProperty("headcount").GetProperty("total").GetInt32() != 0 || none.GetProperty("activity").GetArrayLength() != 0 || none.GetProperty("trend").ValueKind != JsonValueKind.Null)
                throw new Exception("Dashboard company filter.");
            foreach (var controller in new[] { typeof(StaffController), typeof(SetupController), typeof(AdminActionsController), typeof(AttendanceManagementController) })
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
            if (personal.Contains("href=\"/dashboard\"") || personal.Contains("href=\"/leave/requests") ||
                !personal.Contains("href=\"/attendance/punch\"") || !personal.Contains("href=\"/attendance/history\"") ||
                personal.Contains("Employee dashboard") || personal.Contains("data-attendance-day=") ||
                !personal.Contains("class=\"attendance-today-card my-attendance-punch\"") ||
                !personal.Contains("My Job Schedule") || !personal.Contains("Punch Log") || !personal.Contains("id=\"punch-button\""))
                throw new Exception("Employee landing page must open Record attendance.");
            var capture = await member.GetStringAsync("/attendance/punch");
            // Every employee has their own leave page; the management pages need ticks.
            if (!capture.Contains("href=\"/leave/my\"") || capture.Contains("href=\"/leave/requests\"")) throw new Exception("Employee leave links.");
            foreach (var path in new[] { "/leave/requests", "/leave/requests/data", "/leave/balances/data?year=2026", "/leave/policies", "/leave/holidays/data" })
                if ((await member.GetAsync(path)).IsSuccessStatusCode) throw new Exception("Leave management open to every employee: " + path);
            var ownLeave = await Token(member, "/leave/my");
            Task<HttpResponseMessage> Send(HttpClient client, string token, string path, params (string Key, string Value)[] fields) =>
                client.PostAsync(path, new FormUrlEncodedContent(fields.Append(("__RequestVerificationToken", token)).ToDictionary(f => f.Item1, f => f.Item2)));
            var adminLeave = await Token(http, "/leave/policies");
            var added = await Send(http, adminLeave, "/leave/policies/0", ("Name", "Casual leave"), ("Company", "WhitehatOne"), ("Paid", "true"), ("DaysPerYear", "12"), ("CarryForward", "0"), ("Prorate", "false"), ("HalfDay", "true"), ("Active", "true"), ("MaxDays", ""));
            if (!added.IsSuccessStatusCode) throw new Exception("Leave policy: " + await added.Content.ReadAsStringAsync());
            var kind = (await http.GetFromJsonAsync<JsonElement>("/leave/policies/data"))[0].GetProperty("id").GetInt32().ToString();
            var leaveDay = DateTime.UtcNow.AddMinutes(330).ToString("yyyy-MM-dd");
            (string, string)[] ask = [("PolicyId", kind), ("StartDate", leaveDay), ("EndDate", leaveDay), ("HalfDay", "false"), ("Reason", "Family"), ("EmployeeId", "999")];
            var sent = await Send(member, ownLeave, "/leave/my", ask);
            if (!sent.IsSuccessStatusCode) throw new Exception("Applying for leave: " + await sent.Content.ReadAsStringAsync());
            var requestId = (await sent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            if ((int)(await Send(member, ownLeave, "/leave/my", ask)).StatusCode != 400) throw new Exception("Duplicate leave accepted.");
            if ((await Send(member, ownLeave, $"/leave/requests/{requestId}/decision", ("decision", "Approved"))).IsSuccessStatusCode) throw new Exception("An employee approved leave.");
            if (!(await Send(http, adminLeave, $"/leave/requests/{requestId}/decision", ("decision", "Approved"))).IsSuccessStatusCode) throw new Exception("Approving leave.");
            if ((int)(await Send(http, adminLeave, $"/leave/requests/{requestId}/delete")).StatusCode != 409 || (int)(await Send(http, adminLeave, $"/leave/policies/{kind}/delete")).StatusCode != 409) throw new Exception("Leave in use was deleted.");
            foreach (var path in new[] { "/leave/requests", "/leave/requests/add", "/leave/balances", "/leave/policies/add", $"/leave/policies/{kind}/edit", "/leave/holidays", "/leave/holidays/add", "/leave/my" }) await http.GetStringAsync(path);
            foreach (var path in new[] { "/leave/my", "/leave/my/apply", "/leave/my/data", "/attendance/history" }) await member.GetStringAsync(path);
            if (!(await Send(http, adminLeave, $"/leave/requests/{requestId}/decision", ("decision", "Cancelled"))).IsSuccessStatusCode) throw new Exception("Cancelling leave.");
            // Payroll: managed with ticks only; employees see their own final payslips and nothing else.
            foreach (var path in new[] { "/salary/employees/data", "/salary/rules", "/salary/runs", "/salary/runs/data", "/salary/advances/data", "/salary/adjustments", "/salary/employees/1/edit" })
                if ((await member.GetAsync(path)).IsSuccessStatusCode) throw new Exception("Payroll open to every employee: " + path);
            if (!capture.Contains("href=\"/salary/my\"") || capture.Contains("href=\"/salary/runs\"")) throw new Exception("Employee payslip links.");
            async Task Pay(string path, params (string, string)[] fields)
            {
                var reply = await Send(http, adminLeave, path, fields);
                if (!reply.IsSuccessStatusCode) throw new Exception(path + ": " + await reply.Content.ReadAsStringAsync());
            }
            var paid = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330)).AddMonths(-2).ToString("yyyy-MM");
            await Pay("/salary/rules/0", ("Company", "HQ"), ("BasicPercent", "50"), ("HraPercent", "40"), ("PfPercent", "12"), ("EsiPercent", "0"), ("ProfessionalTax", "0"), ("DeductAbsence", "false"));
            await Pay("/salary/employees/1", ("Month", paid), ("Monthly", "30000"), ("IncomeTax", "0"));
            await Pay("/salary/advances/0", ("EmployeeId", "1"), ("GivenOn", paid + "-01"), ("Amount", "5000"), ("Instalment", "2000"), ("Month", paid), ("Reason", "Family"));
            await Pay("/salary/adjustments/0", ("EmployeeId", "1"), ("Month", paid), ("Kind", "Reimbursement"), ("Amount", "500"), ("Reason", "Travel"));
            await Pay("/salary/runs", ("Company", "HQ"), ("Month", paid));
            var payroll = (await http.GetFromJsonAsync<JsonElement>("/salary/runs/data")).EnumerateArray().Single(r => r.GetProperty("status").GetString() == "Draft" && r.GetProperty("employees").GetInt32() > 0).GetProperty("id").GetInt32();
            var slipRow = (await http.GetFromJsonAsync<JsonElement>($"/salary/runs/{payroll}/data"))[0];
            var slipId = slipRow.GetProperty("id").GetInt32();
            if (slipRow.GetProperty("net").GetDecimal() != 26700 || slipRow.GetProperty("advance").GetDecimal() != 2000) throw new Exception("Payslip amounts: " + slipRow);
            if ((int)(await member.GetAsync("/salary/slips/" + slipId)).StatusCode != 404) throw new Exception("A draft payslip is visible to the employee.");
            await Pay($"/salary/runs/{payroll}/finalise");
            if (!(await member.GetStringAsync("/salary/slips/" + slipId)).Contains("26,700.00")) throw new Exception("The employee cannot see the final payslip.");
            foreach (var path in new[] { "/salary/employees", "/salary/employees/1/edit", "/salary/rules/add", "/salary/rules/1/edit", "/salary/runs", "/salary/runs/add", "/salary/runs/" + payroll, "/salary/slips/" + slipId, "/salary/advances", "/salary/advances/add", "/salary/advances/1/edit", "/salary/adjustments", "/salary/adjustments/add", "/salary/adjustments/1/edit", "/salary/my" }) await http.GetStringAsync(path);
            foreach (var path in new[] { "/salary/my", "/salary/my/data" }) await member.GetStringAsync(path);
            // Assets: added, allocated once, returned, and kept as history.
            foreach (var path in new[] { "/assets/inventory", "/assets/inventory/data", "/assets/allocations", "/assets/allocations/data", "/assets/allocations/add" })
                if ((await member.GetAsync(path)).IsSuccessStatusCode) throw new Exception("Assets open to every employee: " + path);
            async Task Refuse(string path, params (string, string)[] fields)
            {
                var reply = await Send(http, adminLeave, path, fields);
                if ((int)reply.StatusCode != 400) throw new Exception(path + " was accepted: " + string.Join(", ", fields));
            }
            async Task<JsonElement> Only(string path) => (await http.GetFromJsonAsync<JsonElement>(path)).EnumerateArray().Single();
            (string, string)[] laptop = [("Name", "Dell Latitude"), ("Category", "Laptop"), ("SerialNumber", "SN-1"), ("Condition", "New"), ("Status", "Available"), ("Cost", "65000.50")];
            await Refuse("/assets/inventory/0", ("Name", "No category"), ("Condition", "Good"), ("Status", "Available"));
            await Refuse("/assets/inventory/0", ("Name", "Cheat"), ("Category", "Laptop"), ("Condition", "Good"), ("Status", "Allocated"));
            await Pay("/assets/inventory/0", laptop);
            await Refuse("/assets/inventory/0", laptop);
            var stock = await Only("/assets/inventory/data");
            var assetId = stock.GetProperty("id").GetInt32();
            if (stock.GetProperty("tag").GetString() != "AST-" + assetId.ToString("D5")) throw new Exception("Asset tag: " + stock);
            (string, string)[] give = [("AssetId", assetId.ToString()), ("EmployeeId", "1"), ("GivenOn", leaveDay), ("Note", "With charger")];
            if ((await Send(member, ownLeave, "/assets/allocations/0", give)).IsSuccessStatusCode) throw new Exception("An employee allocated an asset.");
            await Refuse("/assets/allocations/0", ("AssetId", assetId.ToString()), ("EmployeeId", "9999"), ("GivenOn", leaveDay));
            await Pay("/assets/allocations/0", give);
            await Refuse("/assets/allocations/0", give);
            var given = await Only("/assets/allocations/data");
            var allocation = "/assets/allocations/" + given.GetProperty("id").GetInt32();
            stock = await Only("/assets/inventory/data");
            if (given.GetProperty("status").GetString() != "Allocated" || stock.GetProperty("status").GetString() != "Allocated" || stock.GetProperty("employee").GetString() != given.GetProperty("employee").GetString())
                throw new Exception("Allocated asset: " + stock);
            await Refuse("/assets/inventory/" + assetId, [..laptop]);
            await Refuse($"/assets/inventory/{assetId}/delete");
            foreach (var path in new[] { "/assets/inventory", "/assets/inventory/add", $"/assets/inventory/{assetId}/edit", $"/assets/inventory/{assetId}/view", "/assets/allocations", "/assets/allocations/add", allocation + "/edit", allocation + "/return" }) await http.GetStringAsync(path);
            var holder = await http.GetStringAsync("/attendance/employees/1/view");
            if (!holder.Contains("<h2>Assets</h2>") || !holder.Contains("Dell Latitude") || !holder.Contains(allocation + "/return")) throw new Exception("Employee page assets.");
            await Pay(allocation, ("GivenOn", leaveDay), ("DueOn", leaveDay), ("Note", "Corrected"));
            await Refuse(allocation + "/return", ("ReturnedOn", "2000-01-01"), ("Condition", "Good"), ("Status", "Available"));
            await Pay(allocation + "/return", ("ReturnedOn", leaveDay), ("Condition", "Damaged"), ("Status", "UnderRepair"));
            await Refuse(allocation + "/return", ("ReturnedOn", leaveDay), ("Condition", "Good"), ("Status", "Available"));
            stock = await Only("/assets/inventory/data");
            if (stock.GetProperty("status").GetString() != "UnderRepair" || stock.GetProperty("condition").GetString() != "Damaged" || stock.GetProperty("employee").ValueKind != JsonValueKind.Null) throw new Exception("Returned asset: " + stock);
            await Refuse("/assets/allocations/0", give);
            await Refuse($"/assets/inventory/{assetId}/delete");
            await Pay("/assets/inventory/" + assetId, laptop);
            await Pay("/assets/allocations/0", give);
            var second = (await http.GetFromJsonAsync<JsonElement>("/assets/allocations/data"))[0].GetProperty("id").GetInt32();
            await Pay($"/assets/allocations/{second}/delete");
            if ((await Only("/assets/inventory/data")).GetProperty("status").GetString() != "Available") throw new Exception("Deleting an open allocation must free the asset.");
            await Pay(allocation + "/delete");
            await Pay($"/assets/inventory/{assetId}/delete");
            if (!capture.Contains("Record attendance") || !(await member.GetStringAsync("/attendance/my-shift")).Contains("<strong>Company</strong>"))
                throw new Exception("Employee capture or shift module.");
            var punchToken = await Token(member, "/attendance/punch");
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
            if (redirected.Headers.Location?.OriginalString != "/attendance") throw new Exception("Employee dashboard access was not restricted.");
            if ((await member.PostAsync("/admin-records/offices/1/delete", new FormUrlEncodedContent(new Dictionary<string,string> { ["__RequestVerificationToken"]=punchToken }))).IsSuccessStatusCode)
                throw new Exception("Employee accessed admin deletes.");
            var decided = await member.PostAsync("/attendance/admin/punches/1/decision", new FormUrlEncodedContent(new Dictionary<string,string> { ["decision"]="Approved", ["__RequestVerificationToken"]=punchToken }));
            if (decided.Headers.Location?.OriginalString.Contains("/Account/AccessDenied") != true) throw new Exception("Employee could decide on a punch: " + decided.StatusCode);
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
            if (hrDashboard.Contains("id=\"dashboard-modules\"") || !hrDashboard.Contains("href=\"/attendance/shifts\"") || hrDashboard.Contains("href=\"/access/roles\""))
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
            var reviewDay = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330)).AddDays(-45);
            var review = new PunchReview { Punch = new Punch(1, reviewDay, true, DateTimeOffset.UtcNow.AddDays(-45), 900, Guid.NewGuid(), 1, 1), Reason = "Outside the office (900 m away)" };
            data.Add(review);
            await data.SaveChangesAsync();
            var reviewCard = $"/attendance/timecard?employeeId=1&day={reviewDay:yyyy-MM-dd}";
            if (!(await hr.GetStringAsync("/dashboard/data")).Contains("900 m away") || !(await hr.GetStringAsync(reviewCard)).Contains("Waiting for HR approval"))
                throw new Exception("HR does not see the punch that waits for approval.");
            async Task<System.Net.HttpStatusCode> DecidePunch() => (await hr.PostAsync($"/attendance/admin/punches/{review.Id}/decision", new FormUrlEncodedContent(new Dictionary<string,string> {
                ["decision"]="Approved", ["__RequestVerificationToken"]=await Token(hr,manualPage) }))).StatusCode;
            if (await DecidePunch() != System.Net.HttpStatusCode.OK || await DecidePunch() != System.Net.HttpStatusCode.BadRequest) throw new Exception("HR approval of a punch.");
            if ((await hr.GetStringAsync("/dashboard/data")).Contains("900 m away") || !(await hr.GetStringAsync(reviewCard)).Contains("Approved by HR"))
                throw new Exception("The approved punch still waits.");
            data.ChangeTracker.Clear();
            data.Remove(await data.Set<PunchReview>().SingleAsync());
            await data.SaveChangesAsync();
            data.Remove(await data.Set<Punch>().SingleAsync(p => p.Id == review.PunchId));
            await data.SaveChangesAsync();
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
        var officeChoices = await http.GetFromJsonAsync<JsonElement>("/access/choices/offices?search=HQ");
        var officeKey = officeChoices[0].GetProperty("id").GetInt32();
        if (!(await http.GetStringAsync("/access/choices/employment-types")).Contains("Full-time") || (await http.GetAsync("/access/choices/passwords")).StatusCode != System.Net.HttpStatusCode.NotFound)
            throw new Exception("Employee form suggestions.");
        var imported=await ChangeAccess("workforce/import",new {csv=$"Name,Email,Company,Department,Designation,OfficeId,ShiftId\nStaff Import,import@example.org,WhitehatOne,Service,Coordinator,{officeKey},1\nWrong company,wrong@example.org,Typo Ltd,Service,Coordinator,{officeKey},1\nInvalid row"});
        imported.EnsureSuccessStatusCode();
        var summary=await imported.Content.ReadFromJsonAsync<JsonElement>();
        if(summary.GetProperty("inserted").GetInt32()!=1 || summary.GetProperty("errors").GetArrayLength()!=2)
            throw new Exception("Import validation: "+summary);
        var staffGrid=await http.GetFromJsonAsync<JsonElement>("/access/workforce/list?search=Staff%20Import");
        var hired=staffGrid.GetProperty("data")[0];var hiredId=hired.GetProperty("id").GetInt32();
        if (hired.GetProperty("code").GetString() != "EMP-" + hiredId.ToString("D5")) throw new Exception("Employee ID.");
        foreach(var tab in new[]{"overview","employment","attendance","documents","responsibilities","assets","activity-history"})
            (await http.GetAsync($"/access/workforce/profile/{hiredId}/{tab}")).EnsureSuccessStatusCode();
        var personPage=await http.GetStringAsync($"/attendance/employees/{hiredId}/view");
        foreach(var text in new[]{"Staff Import","Coordinator","import@example.org","/access/documents/add?employee="+hiredId,"/access/contacts/add?employee="+hiredId,"Recent attendance"})
            if(!personPage.Contains(text)) throw new Exception("Employee page misses "+text);
        if((await http.GetAsync("/attendance/employees/999999/view")).StatusCode!=System.Net.HttpStatusCode.NotFound) throw new Exception("Unknown employee page.");
        (await ChangeAccess("contacts/save/0",new{name="Asha Contact",employeeId=hiredId,category="Sister",description="9000000001"})).EnsureSuccessStatusCode();
        if(!(await http.GetStringAsync($"/attendance/employees/{hiredId}/view")).Contains("Asha Contact")) throw new Exception("Contact missing on the employee page.");
        // An inactive employee stays in the list, so the status can be switched back.
        async Task Switch(bool active){var row=await http.GetFromJsonAsync<JsonElement>("/access/workforce/record/"+hiredId);
            (await ChangeAccess("workforce/status/"+hiredId,new{active,revision=row.GetProperty("revision").GetInt32()})).EnsureSuccessStatusCode();}
        foreach(var state in new[]{false,true})
        {
            await Switch(state);
            var listed=(await http.GetFromJsonAsync<JsonElement>("/attendance/employees/data?search=Staff%20Import")).GetProperty("data");
            if(listed.GetArrayLength()!=1 || listed[0].GetProperty("active").GetBoolean()!=state) throw new Exception("Employee status in the list.");
            if((await http.GetStringAsync($"/attendance/employees/{hiredId}/view")).Contains("/edit\"")!=state) throw new Exception("Edit offered for an inactive employee.");
        }
        hired=await http.GetFromJsonAsync<JsonElement>("/access/workforce/record/"+hiredId);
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
        await OwnPageApi(app);
    }
    // Every API of the employee's own pages, with the token of every kind of role.
    private static async Task OwnPageApi(WebApplication app)
    {
        const string password = "ExampleOnly!230", api = "/api/v1/";
        string[] names = ["super", "hrmanager", "writer", "developer", "norole"];
        var ids = new Dictionary<string, int>();
        var clients = new Dictionary<string, HttpClient>();
        int writerRole = 0, policyId, slipOfWriter = 0, draftOfWriter = 0;
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(330)).DateTime);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Accounts>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var attendance = scope.ServiceProvider.GetRequiredService<Attendance>();
            var officeId = await db.Set<Office>().Where(o => o.Active).Select(o => o.Id).FirstAsync();
            var shiftId = await db.Set<Shift>().Select(s => s.Id).FirstAsync();
            foreach (var name in names)
            {
                var user = new IdentityUser { Email = name + "@roles.example.org", UserName = name + "@roles.example.org" };
                if (!(await users.CreateAsync(user, password)).Succeeded) throw new Exception("Test account " + name);
                if (name is "super" or "hrmanager") await users.AddToRoleAsync(user, name == "super" ? "SuperAdmin" : "HR");
                await attendance.AddEmployee(new(user.Email, name, "Roles", "Tester", officeId, shiftId));
                ids[name] = await db.Set<Employee>().Where(e => e.UserId == user.Id).Select(e => e.Id).SingleAsync();
            }
            var policy = new LeavePolicy { Name = "Role test leave", DaysPerYear = 12, Prorate = false, FromYear = today.Year };
            var run = new SalaryRun { Company = "Role test", Month = new(2026, 1, 1), Status = SalaryRun.Final };
            var draft = new SalaryRun { Company = "Role test", Month = new(2026, 2, 1), Status = SalaryRun.Draft };
            db.AddRange(policy, run, draft);
            await db.SaveChangesAsync();
            policyId = policy.Id;
            foreach (var name in names) db.Add(new Payslip { RunId = run.Id, EmployeeId = ids[name], Month = run.Month, Name = name, MonthDays = 31, Basic = 1000, Net = 1000 });
            var hiddenDraft = new Payslip { RunId = draft.Id, EmployeeId = ids["writer"], Month = draft.Month, Name = "writer", MonthDays = 28, Net = 5 };
            db.Add(hiddenDraft);
            await db.SaveChangesAsync();
            slipOfWriter = await db.Set<Payslip>().Where(s => s.EmployeeId == ids["writer"] && s.RunId == run.Id).Select(s => s.Id).SingleAsync();
            draftOfWriter = hiddenDraft.Id;
            foreach (var name in new[] { "writer", "developer" })
            {
                var role = new AccessRecord { Page = "roles", Name = "Api " + name, Code = "api-" + name, Revision = 1 };
                db.Add(role);
                await db.SaveChangesAsync();
                db.Add(new AccessRecord { Page = "employee-roles", Name = name, Code = "api-" + name, EmployeeId = ids[name], RoleId = role.Id, Revision = 1 });
                if (name == "writer") writerRole = role.Id;
            }
            await db.SaveChangesAsync();
        }
        foreach (var name in names)
        {
            clients[name] = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var login = await clients[name].PostAsJsonAsync(api + "auth/login", new { email = name + "@roles.example.org", password });
            clients[name].DefaultRequestHeaders.Authorization = new("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        }
        using var nobody = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var forged = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var genuine = clients["super"].DefaultRequestHeaders.Authorization!.Parameter!;
        forged.DefaultRequestHeaders.Authorization = new("Bearer", genuine[..genuine.LastIndexOf('.')] + ".AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");

        // The status when the page is on. Requests with deliberately wrong content answer 400, which shows that they were let through.
        var history = $"attendance/me/history?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}";
        (string Page, string Method, string Path, object? Body, int Status)[] routes =
        [
            ("", "GET", "me", null, 200), ("", "GET", "me/pages", null, 200), ("", "GET", "attendance/me", null, 200),
            ("own-attendance", "POST", "attendance/me/punch-time", new { requestId = Guid.NewGuid(), checkIn = false }, 400),
            ("own-attendance", "POST", "attendance/me/punch-location", new { latitude = 1.0, longitude = 1.0 }, 400),
            ("own-attendance", "POST", "attendance/me/punch-frames", new { requestId = Guid.NewGuid(), checkIn = true, frame = "AA==" }, 400),
            ("own-attendance", "POST", "attendance/me/punches", new { requestId = Guid.NewGuid(), checkIn = false, latitude = 1.0, longitude = 1.0 }, 400),
            ("own-history", "GET", history, null, 200), ("own-history", "GET", "attendance/me/dashboard", null, 200),
            ("own-shift", "GET", "attendance/me/shift", null, 200),
            ("own-leave", "GET", "leave/me", null, 200), ("own-leave", "POST", "leave/me", new { policyId = 999999, startDate = today, endDate = today, reason = "x" }, 400),
            ("own-leave", "POST", "leave/me/999999/cancel", null, 400),
            ("own-payslips", "GET", "salary/me", null, 200), ("own-payslips", "GET", "salary/me/999999", null, 404),
            ("own-profile", "GET", "account/me", null, 200), ("own-profile", "PUT", "account/me", new { displayName = " " }, 400),
            ("own-profile", "PUT", "account/me/photo", new { photo = "AA==" }, 400), ("own-profile", "DELETE", "account/me/photo", null, 204)
        ];
        // A new own route has to be added to this list.
        var mapped = app.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText!.Trim('/')).Where(p => Regex.IsMatch(p, "^api/v1/(me|[a-z]+/me)(/|$)") && !p.Contains("enrollment")).Distinct().Order().ToArray();
        var covered = routes.Select(r => "api/v1/" + Regex.Replace(r.Path.Split('?')[0], "999999", "{id:int}")).Distinct().Order().ToArray();
        if (!mapped.SequenceEqual(covered)) throw new Exception("API routes without a role check: " + string.Join(", ", mapped.Except(covered).Concat(covered.Except(mapped))));

        async Task<HttpResponseMessage> Send(HttpClient client, string method, string path, object? body)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), api + path);
            if (body != null) request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }
        async Task Verify(string who, HttpClient client, Func<string, int, int> expected)
        {
            foreach (var route in routes)
            {
                using var reply = await Send(client, route.Method, route.Path, route.Body);
                if ((int)reply.StatusCode != expected(route.Page, route.Status))
                    throw new Exception($"{who}: {route.Method} {route.Path} answered {(int)reply.StatusCode}, expected {expected(route.Page, route.Status)}. {await reply.Content.ReadAsStringAsync()}");
            }
        }
        async Task SwitchOff(params string[] pages)
        {
            using var scope = app.Services.CreateScope();
            var changes = scope.ServiceProvider.GetRequiredService<AccessChanges>();
            var root = (await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("super@roles.example.org"))!.Id;
            var now = (await changes.RoleAccess(root, writerRole))!;
            await changes.SaveRoleAccess(root, writerRole, new(now.Version, [..PermissionCatalog.OwnPages.Where(p => !pages.Contains(p.Key)).Select(p => p.Key + "/View")]));
        }
        await Verify("No token", nobody, (_, _) => 401);
        await Verify("Forged token", forged, (_, _) => 401);
        foreach (var name in names) await Verify(name, clients[name], (_, on) => on);
        foreach (var page in PermissionCatalog.OwnPages.Select(p => p.Key))
        {
            // The same token is used, so a change of the role works without signing in again.
            await SwitchOff(page);
            await Verify("Writer without " + page, clients["writer"], (p, on) => p == page ? 403 : on);
            var pages = await clients["writer"].GetFromJsonAsync<Dictionary<string, bool>>(api + "me/pages");
            if (pages!.Count != 6 || pages.Any(p => p.Value == (p.Key == page))) throw new Exception("Page list without " + page);
        }
        await SwitchOff([..PermissionCatalog.OwnPages.Select(p => p.Key)]);
        await Verify("Writer without any page", clients["writer"], (p, on) => p == "" ? on : 403);
        foreach (var name in names.Where(n => n != "writer")) await Verify(name + " beside a restricted role", clients[name], (_, on) => on);
        await SwitchOff();
        await Verify("Writer again", clients["writer"], (_, on) => on);

        // Real use, and nobody reaches the records of somebody else, whatever the role.
        var writer = clients["writer"];
        var date = today.AddDays(20) is var later && later.Year == today.Year ? later : today;
        var applied = await Send(writer, "POST", "leave/me", new { policyId, startDate = date, endDate = date, reason = "Family event" });
        if (!applied.IsSuccessStatusCode) throw new Exception("Leave application: " + await applied.Content.ReadAsStringAsync());
        var request = (await applied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        foreach (var name in names.Where(n => n != "writer"))
        {
            if ((int)(await Send(clients[name], "POST", $"leave/me/{request}/cancel", null)).StatusCode != 400) throw new Exception(name + " cancelled the leave of somebody else.");
            if ((await clients[name].GetStringAsync(api + "leave/me")).Contains("Family event")) throw new Exception(name + " sees the leave of somebody else.");
            if ((int)(await Send(clients[name], "GET", "salary/me/" + slipOfWriter, null)).StatusCode != 404) throw new Exception(name + " opened the payslip of somebody else.");
        }
        var mine = await writer.GetFromJsonAsync<JsonElement>(api + "leave/me");
        if (mine.GetProperty("requests")[0].GetProperty("status").GetString() != "Pending" || !mine.GetProperty("types").EnumerateArray().Any(t => t.GetProperty("policyId").GetInt32() == policyId && t.GetProperty("left").GetDecimal() <= 12)) throw new Exception("Own leave: " + mine);
        if ((int)(await Send(writer, "POST", $"leave/me/{request}/cancel", null)).StatusCode != 204) throw new Exception("Cancelling own leave.");
        var slips = (await writer.GetFromJsonAsync<JsonElement>(api + "salary/me")).GetProperty("slips");
        if (slips.GetArrayLength() != 1 || (await writer.GetFromJsonAsync<JsonElement>(api + "salary/me/" + slipOfWriter)).GetProperty("net").GetDecimal() != 1000) throw new Exception("Own payslips: " + slips);
        if ((int)(await Send(writer, "GET", "salary/me/" + draftOfWriter, null)).StatusCode != 404) throw new Exception("A draft payslip is visible.");
        var png = new byte[60];
        Convert.FromHexString("89504E470D0A1A0A0000000D494844520000010000000100").CopyTo(png, 0);
        Convert.FromHexString("0000000049454E44AE426082").CopyTo(png, 48);
        foreach (var (path, body) in new (string, object)[] { ("account/me", new { displayName = "Asha", phone = "9876543210" }), ("account/me/photo", new { photo = Convert.ToBase64String(png) }) })
            if ((int)(await Send(writer, "PUT", path, body)).StatusCode != 204) throw new Exception("Saving " + path);
        var profile = await writer.GetFromJsonAsync<JsonElement>(api + "account/me");
        if (profile.GetProperty("displayName").GetString() != "Asha" || profile.GetProperty("phone").GetString() != "9876543210" || profile.GetProperty("photo").GetString() != Convert.ToBase64String(png)) throw new Exception("Own profile: " + profile);
        if ((await clients["developer"].GetStringAsync(api + "account/me")).Contains("Asha")) throw new Exception("The profile of somebody else changed.");
        // The administration routes stay with Super Admin and HR.
        foreach (var name in names)
            if ((int)(await Send(clients[name], "GET", "attendance/admin/directory", null)).StatusCode != (name is "super" or "hrmanager" ? 200 : 403)) throw new Exception(name + " and the administration API.");
        // Waiting punches: Super Admin, HR and the Approve right decide them, never one's own.
        async Task<int> Waiting(string name)
        {
            using var scope = app.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<Accounts>();
            var person = await store.Set<Employee>().SingleAsync(e => e.Id == ids[name]);
            var review = new PunchReview { Punch = new(person.Id, today, true, DateTimeOffset.UtcNow, 350, Guid.NewGuid(), person.OfficeId, person.ShiftId), Reason = "Outside the office radius." };
            store.Add(review);
            await store.SaveChangesAsync();
            return review.Id;
        }
        const string waiting = "attendance/approvals";
        async Task<JsonElement?> Row(string name, int id) =>
            (await clients[name].GetFromJsonAsync<JsonElement>(api + waiting)).EnumerateArray().Where(r => r.GetProperty("id").GetInt32() == id).Select(r => (JsonElement?)r).SingleOrDefault();
        async Task Decide(HttpClient client, int id, string decision, int status)
        {
            using var reply = await Send(client, "POST", $"{waiting}/{id}", new { decision });
            if ((int)reply.StatusCode != status) throw new Exception($"Decision {decision} answered {(int)reply.StatusCode}, expected {status}. {await reply.Content.ReadAsStringAsync()}");
        }
        int ofWriter = await Waiting("writer"), ofHr = await Waiting("hrmanager"), another = await Waiting("writer");
        foreach (var (client, status) in new[] { (nobody, 401), (forged, 401), (clients["writer"], 403), (clients["developer"], 403) })
        {
            if ((int)(await Send(client, "GET", waiting, null)).StatusCode != status) throw new Exception("Waiting punches are open to everyone.");
            await Decide(client, ofWriter, "Approved", status);
        }
        if ((await Row("hrmanager", ofWriter))?.GetProperty("canDecide").GetBoolean() != true || (await Row("hrmanager", ofHr))?.GetProperty("canDecide").GetBoolean() != false ||
            (await Row("super", ofHr))?.GetProperty("canDecide").GetBoolean() != true) throw new Exception("Who may decide a waiting punch.");
        await Decide(clients["hrmanager"], ofHr, "Approved", 400);
        await Decide(clients["hrmanager"], ofWriter, "Maybe", 400);
        await Decide(clients["hrmanager"], ofWriter, "Approved", 204);
        await Decide(clients["hrmanager"], ofWriter, "Rejected", 400);
        await Decide(clients["super"], ofHr, "Rejected", 204);
        if (await Row("super", ofWriter) != null || await Row("super", ofHr) != null) throw new Exception("A decided punch is still waiting.");
        // A role with the Approve right works like HR, with the token it already has.
        using (var scope = app.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<Accounts>();
            var right = new AccessRecord { Page = "permissions", Name = "Attendance / Approve", Code = "api-attendance-approve", Module = "attendance", Action = "Approve", Revision = 1 };
            store.Add(right);
            await store.SaveChangesAsync();
            store.Add(new AccessRecord { Page = "role-permissions", Name = "Approve", RoleId = await store.Set<AccessRecord>().Where(r => r.Code == "api-developer" && r.Page == "roles").Select(r => r.Id).SingleAsync(),
                PermissionId = right.Id, Scope = "All Companies", Revision = 1 });
            await store.SaveChangesAsync();
        }
        await Decide(clients["developer"], another, "Approved", 204);
        await Decide(clients["writer"], another, "Approved", 403);
        using (var scope = app.Services.CreateScope())
            if (await scope.ServiceProvider.GetRequiredService<Accounts>().Set<PunchReview>().CountAsync(r => (r.Id == ofWriter || r.Id == another) && r.Status == "Approved" || r.Id == ofHr && r.Status == "Rejected") != 3) throw new Exception("Saved decisions.");
        foreach (var client in clients.Values) client.Dispose();
        Console.WriteLine($"Own-page API: {routes.Length} requests checked with {names.Length} role tokens, no token and a forged token.");
    }
}
