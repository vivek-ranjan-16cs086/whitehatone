using System.Security.Claims;
using System.Text.Json.Nodes;
using Swashbuckle.AspNetCore.SwaggerGen;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Endpoints;

internal static class AttendanceApi
{
    internal static void AddAttendanceDocs(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(o =>
        {
            o.SchemaFilter<AttendanceExamples>();
            o.OperationFilter<AnonymousAuth>();
            o.SwaggerDoc("v1", new OpenApiInfo {
                Title = "WhitehatOne HRMS", Version = "v1",
                Description = "Android and iOS • Sign in at /auth/login, then paste accessToken into Authorize. Attendance dates use India time. HR setup requires SuperAdmin or HR."
            });
            o.DocInclusionPredicate((_, d) => d.RelativePath?.StartsWith("api/v1/") == true);
            o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme {
                Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
            });
            o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement {
                [new OpenApiSecuritySchemeReference("Bearer", doc)] = []
            });
        });
    }

    internal static void UseAttendanceDocs(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("Swagger:Enabled")) return;
        app.UseSwagger();
        app.UseSwaggerUI(o => o.SwaggerEndpoint("./v1/swagger.json", "HRMS v1"));
    }

    internal static void MapAttendance(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/attendance");
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            try { return await next(context); }
            catch (FaceRetryCooldownError e)
            {
                context.HttpContext.Response.Headers["Retry-After"] = e.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Json(new { message = e.Message, e.RetryAfterSeconds }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            catch (AttendanceError e) { return Results.Problem(e.Message, statusCode: 400); }
        });
        var self = group.MapGroup("/me").WithTags("Employee attendance");
        self.MapGet("", async ([FromServices] Attendance service, ClaimsPrincipal user, HttpRequest request) =>
        {
            var me = await service.Profile(user.FindFirstValue("sub")!);
            LinkPhotos(request, me.Today);
            return me;
        })
            .WithSummary("Assigned office, policy and today's attendance");
        self.MapGet("/dashboard", async ([FromServices] Attendance service, ClaimsPrincipal user, HttpRequest request, DateOnly? from, DateOnly? to) =>
        {
            var dashboard = await service.Dashboard(user.FindFirstValue("sub")!, from, to);
            LinkPhotos(request, [dashboard.Profile.Today, .. dashboard.History]);
            return dashboard;
        })
            .AddEndpointFilter(EmployeeApi.Own("own-history"))
            .WithSummary("Attendance dashboard profile and calendar history")
            .WithDescription("Optional inclusive YYYY-MM-DD from/to dates. When omitted, the current month is returned. Each punch has a photoUrl (null without a photo); load it with the same Bearer token.");
        self.MapGet("/history", async ([FromServices] Attendance service, ClaimsPrincipal user, HttpRequest request, DateOnly from, DateOnly to) =>
        {
            var history = await service.History(user.FindFirstValue("sub")!, from, to);
            LinkPhotos(request, history);
            return history;
        })
            .AddEndpointFilter(EmployeeApi.Own("own-history"))
            .WithSummary("Personal history • inclusive YYYY-MM-DD dates, maximum 31 days");
        self.MapGet("/shift", async ([FromServices] Attendance service, ClaimsPrincipal user) =>
        {
            var me = await service.Profile(user.FindFirstValue("sub")!);
            return Results.Ok(new { me.Shift.Name, me.Shift.Start, me.Shift.ClockInFrom, me.Shift.ClockInUntil, me.Shift.GraceMinutes, me.Shift.HalfDayMinutes, me.Shift.FullDayMinutes,
                me.Shift.MultiplePunches, Company = me.Office.Name, me.Office.RadiusMeters });
        }).AddEndpointFilter(EmployeeApi.Own("own-shift")).WithSummary("Shift hours, clock-in time and company").Produces(200).ProducesProblem(403);
        self.MapPost("/punch-time", async ([FromServices] Attendance service, ClaimsPrincipal user, PunchTimeRequest input) =>
        {
            await service.CheckPunchTime(user.FindFirstValue("sub")!, input.RequestId, input.CheckIn);
            return Results.Ok(new { passed = true });
        }).AddEndpointFilter(EmployeeApi.Own("own-attendance")).WithSummary("Check the proposed punch order and time");
        self.MapPost("/punch-location", async ([FromServices] Attendance service, ClaimsPrincipal user, PunchLocationRequest input) =>
        {
            await service.CheckPunchLocation(user.FindFirstValue("sub")!, input.Latitude, input.Longitude);
            return Results.Ok(new { passed = true });
        }).AddEndpointFilter(EmployeeApi.Own("own-attendance")).WithSummary("Check the employee's assigned office radius");
        self.MapPost("/punch-frames", ([FromServices] Attendance service, ClaimsPrincipal user, PunchCameraFrame input) =>
            service.CheckPunchCamera(user.FindFirstValue("sub")!, input))
            .AddEndpointFilter(EmployeeApi.Own("own-attendance"))
            .WithSummary("Complete the live facial challenge for a punch")
            .ProducesProblem(400).Produces(401);
        self.MapPost("/punches", ([FromServices] Attendance service, ClaimsPrincipal user, PunchRequest input) =>
            service.Record(user.FindFirstValue("sub")!, input))
            .AddEndpointFilter(EmployeeApi.Own("own-attendance"))
            .WithSummary("Check in (true) or out (false) with current GPS")
            .WithDescription("Complete the punch-frames challenge for the request UUID and action, then submit its captureTicket and final faceImage with current GPS. A punch outside the office radius or the clock-in time is recorded with approval Pending until HR decides; the others need no approval. Reuse the UUID on retry. Server time is authoritative.")
            .ProducesProblem(400).Produces(401);

        // Own photos, and anybody's for those who may view attendance, as on the website.
        group.MapGet("/punches/{punchId:int}/photo", async (int punchId, [FromServices] Attendance service, ClaimsPrincipal user, HttpContext context) =>
        {
            var (photo, _, owner) = await service.PunchPhoto(punchId);
            if (photo == null) return Results.NotFound();
            var id = user.FindFirstValue("sub")!;
            var allowed = owner == id || user.IsInRole("SuperAdmin") || user.IsInRole("HR");
            if (!allowed)
                try { allowed = (await context.RequestServices.GetRequiredService<AccessPolicy>().ModuleGrants(id)).Contains("attendance/View"); }
                catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
            return allowed ? Results.File(photo, "image/jpeg") : Results.Problem("You may not view this photo.", statusCode: 403);
        }).WithTags("Employee attendance").WithSummary("Captured image of a clock-in or clock-out (JPEG)")
            .Produces(200, contentType: "image/jpeg").ProducesProblem(403).Produces(404);

        // Super Admin, HR, and every role with the attendance Approve right, as on the website.
        var approvals = group.MapGroup("/approvals").WithTags("Attendance approvals").AddEndpointFilter(async (context, next) =>
        {
            var user = context.HttpContext.User;
            var allowed = user.IsInRole("SuperAdmin") || user.IsInRole("HR");
            if (!allowed)
                try { allowed = (await context.HttpContext.RequestServices.GetRequiredService<AccessPolicy>().ModuleGrants(user.FindFirstValue("sub")!)).Contains("attendance/Approve"); }
                catch (MySql.Data.MySqlClient.MySqlException e) when (e.Number == 1146) { }
            return allowed ? await next(context) : Results.Problem("You may not approve attendance.", statusCode: 403);
        });
        approvals.MapGet("", ([FromServices] Attendance service, ClaimsPrincipal user) =>
            service.WaitingPunches(user.FindFirstValue("sub")!, user.IsInRole("SuperAdmin")))
            .WithSummary("Clock-ins and clock-outs that wait for approval").ProducesProblem(403);
        approvals.MapPost("/{id:int}", async (int id, [FromServices] Attendance service, ClaimsPrincipal user, PunchDecision input) =>
        {
            await service.DecidePunch(id, input.Decision, user.FindFirstValue("sub")!, user.IsInRole("SuperAdmin"));
            return TypedResults.NoContent();
        }).WithSummary("Approve or reject a waiting clock-in or clock-out")
            .WithDescription("Decision is Approved or Rejected. Your own attendance needs somebody else, unless you are Super Admin.")
            .ProducesProblem(400).ProducesProblem(403);

        var hr = group.MapGroup("/admin").WithTags("HR administration")
            .RequireAuthorization(policy => policy.RequireRole("SuperAdmin", "HR"));
        hr.MapPost("/employees/{id:int}/reset-face", async (int id, FaceReset input, Attendance service, ClaimsPrincipal user) =>
        { await service.ResetEnrollment(id, user.FindFirstValue("sub")!, input.Reason, input.Revision); return TypedResults.NoContent(); });
        hr.MapGet("/directory", ([FromServices] Attendance service) => service.Directory());
        hr.MapPost("/offices", async ([FromServices] Attendance service, Office input) =>
        { await service.AddOffice(input); return TypedResults.NoContent(); });
        hr.MapPost("/shifts", async ([FromServices] Attendance service, Shift input) =>
        { await service.AddShift(input); return TypedResults.NoContent(); });
        hr.MapPost("/employees", async ([FromServices] Attendance service, Employee input) =>
        { await service.AddEmployee(input); return TypedResults.NoContent(); })
            .WithSummary("Link a registered email to an office and shift");
        hr.MapGet("/reports", ([FromServices] Attendance service, DateOnly from, DateOnly to, int? employeeId) =>
            service.Reports(from, to, employeeId))
            .WithSummary("Daily attendance for one or all employees • up to 31 days");
    }

    /// <summary>Full addresses, because Android and iOS image views cannot resolve relative ones.</summary>
    private static void LinkPhotos(HttpRequest request, params DayReport[] days)
    {
        var root = $"{request.Scheme}://{request.Host}{request.PathBase}/api/v1/attendance/punches/";
        foreach (var punch in days.SelectMany(day => day.Punches))
            punch.PhotoUrl = punch.Photo == null ? null : $"{root}{punch.Id}/photo";
    }
}

public sealed record FaceReset([property: Required, MaxLength(300)] string Reason, int Revision);

internal sealed class AnonymousAuth : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.ApiDescription.RelativePath?.StartsWith("api/v1/auth/") == true)
            operation.Security = [];
    }
}

internal sealed class AttendanceExamples : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema definition) return;
        var type = context.Type;
        if (definition.Properties != null && type.Namespace == typeof(Attendance).Namespace)
            definition.Required = definition.Properties.Keys
                .Where(name => name is not ("id" or "invite" or "valid" or "faceImage" or "jobRoleId"
                    or "address" or "city" or "state" or "postalCode" or "active"
                    or "halfDay" or "phone" or "clockInFrom" or "clockInUntil" or "clockInNotice")).ToHashSet();
        if (type == typeof(PunchRequest))
            definition.Example = JsonNode.Parse("""{"checkIn":true,"latitude":22.5726,"longitude":88.3639,"requestId":"6b7117c7-4aa8-42b1-a901-c2418907e450"}""");
        else if (type == typeof(Office))
            definition.Example = JsonNode.Parse("""{"name":"Main office","latitude":22.5726,"longitude":88.3639,"radiusMeters":100,"address":"12 Park Street","city":"Kolkata","state":"West Bengal","postalCode":"700016","active":true}""");
        else if (type == typeof(Shift))
            definition.Example = JsonNode.Parse("""{"name":"IT","start":"10:30:00","graceMinutes":10,"halfDayMinutes":240,"fullDayMinutes":480,"multiplePunches":true,"clockInFrom":"09:30:00","clockInUntil":"11:30:00"}""");
        else if (type == typeof(Employee))
            definition.Example = JsonNode.Parse("""{"email":"employee@example.org","name":"Employee","department":"IT","designation":"Developer","officeId":1,"shiftId":1}""");
    }
}
