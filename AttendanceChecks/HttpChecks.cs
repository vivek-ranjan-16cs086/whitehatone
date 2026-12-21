using Microsoft.AspNetCore.DataProtection;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

    public static async Task Run()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
            EnvironmentName = "Development", ApplicationName = typeof(HomeController).Assembly.GetName().Name
        });
        builder.Services.AddDataProtection().AddKeyManagementOptions(o =>
            o.XmlRepository = new TestKeys());
        builder.Logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Error);
        builder.Configuration["ConnectionStrings:Default"] = "Server=localhost;Database=unused";
        builder.Configuration["Jwt:Key"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        builder.Services.AddControllersWithViews();
        builder.Services.AddSingleton<ActivityHistory>();
        builder.AddWhitehatApi();
        builder.Services.AddAuthentication().AddCookie("Web");
        builder.Services.RemoveAll<Accounts>();
        var options = new DbContextOptionsBuilder<Accounts>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        builder.Services.AddScoped(_ => new Accounts(options));
        await using var app = builder.Build();
        app.UseRouting();
        app.UseWhitehatApi();
        app.MapDefaultControllerRoute();
        const string email = "test@example.org", password = "ExampleOnly!230";
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            await roles.CreateAsync(new("HR"));
            var admin = new IdentityUser { Email = email, UserName = email };
            await users.CreateAsync(admin, password);
            await users.AddToRoleAsync(admin, "HR");
            await users.CreateAsync(new() { Email="employee@example.org", UserName="employee@example.org" }, password);
        }
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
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
        await Post("/attendance/office", new() { ["Name"]="HQ", ["Latitude"]="20", ["Longitude"]="80", ["RadiusMeters"]="100" });
        await Post("/attendance/shift", new() { ["Name"]="Day", ["Start"]="10:30", ["GraceMinutes"]="10", ["HalfDayMinutes"]="240", ["FullDayMinutes"]="480", ["MultiplePunches"]="true" });
        await Post("/attendance/employee", new() { ["Email"]="employee@example.org", ["Name"]="Tester", ["Department"]="IT", ["Designation"]="Dev", ["OfficeId"]="1", ["ShiftId"]="1" });
        await http.GetStringAsync("/attendance/reports");
        await Post("/attendance/employee", new() { ["Email"]=email, ["Name"]="HR", ["Department"]="HR", ["Designation"]="Admin", ["OfficeId"]="1", ["ShiftId"]="1" });
        if (!(await http.GetStringAsync("/attendance")).Contains("Check in")) throw new Exception("Attendance page");
        await http.GetStringAsync("/swagger/v1/swagger.json");
        const string root = "/api/v1/attendance/";
        if ((int)(await http.GetAsync(root+"me")).StatusCode != 401) throw new Exception("Cookie isolation");
        var login = await http.PostAsJsonAsync("/api/v1/auth/login", new { email="employee@example.org", password });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        if ((int)(await http.GetAsync(root+"admin/directory")).StatusCode != 403) throw new Exception("HR authorization");
        await http.GetStringAsync(root+"me");
        var response = await http.PostAsJsonAsync(root+"me/punches", new PunchRequest(true,20,80,Guid.NewGuid()));
        response.EnsureSuccessStatusCode();
        if (!(await http.GetStringAsync("/attendance/reports")).Contains("Checked in")) throw new Exception("Report");
    }
}
