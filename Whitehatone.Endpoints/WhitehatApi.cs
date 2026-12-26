using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MySql.Data.MySqlClient;

namespace Whitehatone.Endpoints;

public sealed class Accounts(DbContextOptions<Accounts> options)
    : IdentityDbContext<IdentityUser>(options)
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<EmploymentEvent>().ToTable("hr_employment_events")
            .HasOne<Employee>().WithMany().HasForeignKey(r=>r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<StaffDocument>().ToTable("hr_staff_documents")
            .HasOne<AccessRecord>().WithOne().HasForeignKey<StaffDocument>(r=>r.RecordId).OnDelete(DeleteBehavior.Restrict);
        var access = model.Entity<AccessRecord>().ToTable("hr_access_records");
        access.HasIndex(r => new { r.Page, r.Company, r.Code }).IsUnique();
        foreach (var key in new[] { "RoleId", "PermissionId", "ResponsibilityId" })
            access.HasOne<AccessRecord>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);
        foreach (var key in new[] { "EmployeeId", "ManagerId" })
            access.HasOne<Employee>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);
        model.Entity<AccessAudit>().ToTable("hr_access_audit");
        model.Entity<EmployeeCompany>().ToTable("hr_employee_companies")
            .HasOne<Employee>().WithOne().HasForeignKey<EmployeeCompany>(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<FaceAudit>().ToTable("hr_face_audit");
        model.Entity<Office>().ToTable("hr_offices");
        model.Entity<OrganizationCatalog>().ToTable("hr_organization_catalog");
        model.Entity<WorkProject>().ToTable("hr_work_projects");
        model.Entity<WorkProjectMember>().ToTable("hr_work_project_members");
        model.Entity<WorkTaskCategory>().ToTable("hr_work_task_categories");
        model.Entity<WorkTask>().ToTable("hr_work_tasks");
        model.Entity<WorkTaskHistory>().ToTable("hr_work_task_history");
        model.Entity<WorkTaskComment>().ToTable("hr_work_task_comments");
        model.Entity<WorkTaskAttachment>().ToTable("hr_work_task_attachments");
        model.Entity<WorkApproval>().ToTable("hr_work_approvals");
        model.Entity<Candidate>().ToTable("hr_candidates");
        model.Entity<RecruitmentOpening>().ToTable("hr_recruitment_openings");
        model.Entity<CandidateApplication>().ToTable("hr_candidate_applications");
        model.Entity<OnboardingChecklist>().ToTable("hr_onboarding_checklists");
        model.Entity<HrRequest>().ToTable("hr_requests");
        model.Entity<HrRequestComment>().ToTable("hr_request_comments");
        model.Entity<SecurityAuditRecord>().ToTable("hr_security_audit");
        model.Entity<NotificationItem>().ToTable("hr_notifications");
        model.Entity<KraCategory>().ToTable("hr_kra_categories");
        model.Entity<PerformanceKpi>().ToTable("hr_performance_kpis");
        model.Entity<PerformanceAssignment>().ToTable("hr_performance_assignments");
        model.Entity<PerformanceRecord>().ToTable("hr_performance_records");
        model.Entity<PerformanceCycle>().ToTable("hr_performance_cycles");
        model.Entity<PerformanceImprovementPlan>().ToTable("hr_performance_pips");
        model.Entity<PerformanceAssignment>().Property(x => x.EffectiveFrom).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PerformanceAssignment>().Property(x => x.EffectiveTo).HasConversion(
            d => d.HasValue ? d.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
            d => d.HasValue ? DateOnly.FromDateTime(d.Value) : (DateOnly?)null);
        model.Entity<PerformanceRecord>().Property(x => x.PeriodStart).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PerformanceRecord>().Property(x => x.PeriodEnd).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PerformanceCycle>().Property(x => x.StartDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PerformanceCycle>().Property(x => x.EndDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PerformanceImprovementPlan>().Property(x => x.StartDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PerformanceImprovementPlan>().Property(x => x.EndDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PayrollComponent>().ToTable("hr_payroll_components");
        model.Entity<PayrollStructure>().ToTable("hr_payroll_structures");
        model.Entity<PayrollStructureLine>().ToTable("hr_payroll_structure_lines");
        model.Entity<EmployeeSalary>().ToTable("hr_employee_salaries");
        model.Entity<PayrollPeriod>().ToTable("hr_payroll_periods");
        model.Entity<PayrollRun>().ToTable("hr_payroll_runs");
        model.Entity<PayrollRunLine>().ToTable("hr_payroll_run_lines");
        model.Entity<PayrollAudit>().ToTable("hr_payroll_audit");
        model.Entity<StatutoryRule>().ToTable("hr_statutory_rules");
        model.Entity<EmployeeSalary>().Property(x => x.EffectiveFrom).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<EmployeeSalary>().Property(x => x.EffectiveTo).HasConversion(
            d => d.HasValue ? d.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
            d => d.HasValue ? DateOnly.FromDateTime(d.Value) : (DateOnly?)null);
        model.Entity<PayrollPeriod>().Property(x => x.StartDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<PayrollPeriod>().Property(x => x.EndDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<StatutoryRule>().Property(x => x.EffectiveFrom).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<StatutoryRule>().Property(x => x.EffectiveTo).HasConversion(
            d => d.HasValue ? d.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
            d => d.HasValue ? DateOnly.FromDateTime(d.Value) : (DateOnly?)null);
        model.Entity<LeaveType>().ToTable("hr_leave_types");
        model.Entity<LeavePolicy>().ToTable("hr_leave_policies");
        model.Entity<LeaveEntitlement>().ToTable("hr_leave_entitlements");
        model.Entity<LeaveLedger>().ToTable("hr_leave_ledger");
        model.Entity<LeaveApplication>().ToTable("hr_leave_applications");
        model.Entity<LeaveApproval>().ToTable("hr_leave_approvals");
        model.Entity<Holiday>().ToTable("hr_holidays");
        model.Entity<LeaveLedger>().Property(x => x.EntryDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<LeaveApplication>().Property(x => x.StartDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<LeaveApplication>().Property(x => x.EndDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<LeaveApplication>().Property(x => x.SubmittedUtc).HasConversion(
            t => t.UtcDateTime, t => new DateTimeOffset(t, TimeSpan.Zero));
        model.Entity<LeavePolicy>().Property(x => x.EffectiveFrom).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<LeavePolicy>().Property(x => x.EffectiveTo).HasConversion(
            d => d.HasValue ? d.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
            d => d.HasValue ? DateOnly.FromDateTime(d.Value) : (DateOnly?)null);
        model.Entity<Holiday>().Property(x => x.HolidayDate).HasConversion(
            d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));
        model.Entity<AttendanceCorrection>().ToTable("hr_attendance_corrections");
        model.Entity<AttendanceRequest>().ToTable("hr_attendance_requests");
        model.Entity<AttendanceStatus>().ToTable("hr_attendance_statuses");
        model.Entity<AttendanceCorrection>()
            .Property(x => x.OriginalAt).HasConversion(t => t.UtcDateTime, t => new DateTimeOffset(t, TimeSpan.Zero));
        model.Entity<AttendanceCorrection>()
            .Property(x => x.CorrectedAt).HasConversion(t => t.UtcDateTime, t => new DateTimeOffset(t, TimeSpan.Zero));
        model.Entity<AttendanceCorrection>()
            .Property(x => x.RequestedUtc).HasConversion(t => t.UtcDateTime, t => new DateTimeOffset(t, TimeSpan.Zero));
        model.Entity<AttendanceCorrection>()
            .Property(x => x.ApprovedUtc).HasConversion(t => t.HasValue ? t.Value.UtcDateTime : (DateTime?)null,
                t => t.HasValue ? new DateTimeOffset(t.Value, TimeSpan.Zero) : (DateTimeOffset?)null);
        model.Entity<AttendanceRequest>()
            .Property(x => x.RequestDate).HasConversion(
                d => d.ToDateTime(TimeOnly.MinValue),
                d => DateOnly.FromDateTime(d));
        model.Entity<AttendanceRequest>()
            .Property(x => x.RequestedPunchAt).HasConversion(t => t.HasValue ? t.Value.UtcDateTime : (DateTime?)null,
                t => t.HasValue ? new DateTimeOffset(t.Value, TimeSpan.Zero) : (DateTimeOffset?)null);
        model.Entity<AttendanceRequest>()
            .Property(x => x.SubmittedUtc).HasConversion(t => t.UtcDateTime, t => new DateTimeOffset(t, TimeSpan.Zero));
        model.Entity<AttendanceRequest>()
            .Property(x => x.ReviewedUtc).HasConversion(t => t.HasValue ? t.Value.UtcDateTime : (DateTime?)null,
                t => t.HasValue ? new DateTimeOffset(t.Value, TimeSpan.Zero) : (DateTimeOffset?)null);
        model.Entity<Shift>().ToTable("hr_shifts").Property(s => s.Start)
            .HasConversion(value => value.ToTimeSpan(), value => TimeOnly.FromTimeSpan(value))
            .HasColumnType("time");
        var roles = model.Entity<JobRole>().ToTable("hr_job_roles");
        roles.HasIndex(r => r.Name).IsUnique();
        roles.HasData(new JobRole { Id = 1, Name = "HR" }, new JobRole { Id = 2, Name = "Sales" },
            new JobRole { Id = 3, Name = "Developer" });
        var details = model.Entity<EmployeeDetails>().ToTable("hr_employee_details");
        var date = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateOnly, DateTime>(
            value => value.ToDateTime(TimeOnly.MinValue), value => DateOnly.FromDateTime(value));
        details.Property(d => d.Joined).HasConversion(date).HasColumnType("date");
        details.Property(d => d.BirthDate).HasConversion(date).HasColumnType("date");
        model.Entity<Punch>().Property(p => p.Day).HasConversion(date).HasColumnType("date");
        details.HasIndex(d => d.Code).IsUnique();
        details.Property(d => d.ProtectedFace).HasColumnType("longblob");
        details.HasOne(d => d.Employee).WithOne().HasForeignKey<EmployeeDetails>(d => d.EmployeeId);
        var staff = model.Entity<Employee>().ToTable("hr_employees");
        staff.Property(e => e.UserId).HasMaxLength(255);
        staff.HasIndex(e => e.UserId).IsUnique();
        staff.HasOne<JobRole>().WithMany().HasForeignKey(e => e.JobRoleId).OnDelete(DeleteBehavior.Restrict);
        staff.HasOne<Office>().WithMany().HasForeignKey(e => e.OfficeId).OnDelete(DeleteBehavior.Restrict);
        staff.HasOne<Shift>().WithMany().HasForeignKey(e => e.ShiftId).OnDelete(DeleteBehavior.Restrict);
        var logs = model.Entity<Punch>().ToTable("hr_punches");
        logs.Property(p => p.Photo).HasColumnType("longblob");
        model.Entity<ManualEntry>().ToTable("hr_manual_entries").HasIndex(entry => entry.PunchId).IsUnique();
        logs.HasOne<Employee>().WithMany().HasForeignKey(p => p.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        logs.HasIndex(p => new { p.EmployeeId, p.RequestId }).IsUnique();
        logs.HasIndex(p => new { p.Day, p.EmployeeId });
        logs.Property(p => p.At).HasConversion(t => t.UtcDateTime, t => new DateTimeOffset(t, TimeSpan.Zero));
        logs.Property(p => p.RequestId).HasConversion<string>().HasMaxLength(36);
    }
}

public static class WhitehatApi
{
    private const string Issuer = "Whitehatone";
    private const string Audience = "Whitehatone.Api";
    private const int Lifetime = 900;
    private record LoginCredentials(string Email, string Password)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Valid => Email is { Length: > 0 and <= 254 } && new EmailAddressAttribute().IsValid(Email)
            && Password is { Length: >= 12 and <= 128 };
    }
    private sealed record RegistrationCredentials(string Email, string Password, string? Invite = null)
        : LoginCredentials(Email, Password);

    public static void AddWhitehatApi(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddScoped<AccessPolicy>();
        services.AddScoped<AccessChanges>();
        services.AddAttendanceDocs();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.RespectRequiredConstructorParameters = true);
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddFixedWindowLimiter("auth", limit =>
            {
                limit.PermitLimit = 30;
                limit.Window = TimeSpan.FromMinutes(1);
            });
        });
        var config = builder.Configuration;
        var connection = config.GetConnectionString("Default");
        if (builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(connection)
            && config["Database:Password"] is { Length: > 0 } password)
        {
            connection = new MySqlConnectionStringBuilder
            {
                Server = "db89632.databaseasp.net", Port = 3306, Database = "db89632",
                UserID = "db89632", Password = password, MaximumPoolSize = 10,
                SslMode = MySqlSslMode.Required
            }.ConnectionString;
        }

        var secret = config["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(secret))
        {
            // Keep the MVC site available until production secrets are provisioned.
            services.AddAuthentication();
            services.AddAuthorization();
            return;
        }

        var bytes = Convert.FromBase64String(secret);
        if (bytes.Length < 32) throw new InvalidOperationException("JWT signing key is too short.");
        var key = new SymmetricSecurityKey(bytes);
        services.AddSingleton(key);
        services.AddScoped<AccountLogin>();
        services.AddSingleton(TimeProvider.System);
        var protection = services.AddDataProtection()
            .SetApplicationName(config["DataProtection:ApplicationName"] ?? "Whitehatone")
            .SetDefaultKeyLifetime(TimeSpan.FromDays(
                config.GetValue("DataProtection:DefaultKeyLifetimeDays", 90)));
        if (config["DataProtection:SharedDirectory"] is { Length: > 0 } directory)
        {
            var keysPath = Path.IsPathFullyQualified(directory)
                ? Path.GetFullPath(directory)
                : Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, directory));
            var contentRoot = Path.GetFullPath(builder.Environment.ContentRootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (keysPath.StartsWith(contentRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The Data Protection key directory must be outside the application content root.");
            Directory.CreateDirectory(keysPath);

            protection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

            X509Certificate2? keyCertificate = null;
            if (!string.IsNullOrWhiteSpace(config["DataProtection:CertificatePfxPath"]))
            {
                var pfxPath = config["DataProtection:CertificatePfxPath"]!;
                pfxPath = Path.IsPathFullyQualified(pfxPath)
                    ? pfxPath
                    : Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, pfxPath));
                if (!File.Exists(pfxPath))
                    throw new InvalidOperationException("The configured Data Protection PFX certificate was not found.");
                keyCertificate = X509CertificateLoader.LoadPkcs12FromFile(
                    pfxPath,
                    config["DataProtection:CertificatePassword"],
                    X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);
            }
            else if (!string.IsNullOrWhiteSpace(config["DataProtection:CertificateThumbprint"]))
            {
                var thumbprint = config["DataProtection:CertificateThumbprint"]!;
                foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
                {
                    using var store = new X509Store(StoreName.My, location);
                    store.Open(OpenFlags.ReadOnly);
                    keyCertificate = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint.Replace(" ", ""), false)
                        .OfType<X509Certificate2>().FirstOrDefault();
                    store.Close();
                    if (keyCertificate != null) break;
                }
                if (keyCertificate == null)
                    throw new InvalidOperationException("The configured Data Protection certificate thumbprint was not found.");
            }
            if (keyCertificate != null)
                protection.ProtectKeysWithCertificate(keyCertificate);
        }
        services.AddHostedService<DataProtectionDiagnostics>();
        if (string.Equals(config["Face:Provider"], "AWS", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IFaceVerifier, FaceVerifier>();
        else if (string.Equals(config["Face:Provider"], "DeepFace", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<IFaceVerifier, DeepFaceVerifier>(c => {
                c.Timeout = TimeSpan.FromSeconds(30);
                c.MaxResponseContentBufferSize = 4096;
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        else
            services.AddSingleton<IFaceVerifier, LocalFaceVerifier>();
        services.AddMemoryCache();
        services.AddSingleton<PunchCaptureChallenge>();
        services.AddScoped<FaceRetryTracker>();
        services.AddScoped<Attendance>();
        services.AddScoped<LeaveService>();
        services.AddScoped<DashboardService>();
        services.AddDbContext<Accounts>(o => o.UseMySQL(connection));
        services.AddIdentityCore<IdentityUser>(o =>
        {
            o.Password.RequiredLength = 12;
            o.Stores.MaxLengthForKeys = 128;
            o.User.RequireUniqueEmail = true;
        }).AddRoles<IdentityRole>().AddEntityFrameworkStores<Accounts>().AddSignInManager();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.Events.OnTokenValidated=async context=>
            {
                var userId=context.Principal?.FindFirstValue("sub");
                if(userId==null || await Workforce.Disabled(context.HttpContext.RequestServices.GetRequiredService<Accounts>(),userId))
                    context.Fail("Account is unavailable.");
            };
            o.TokenValidationParameters = new TokenValidationParameters
            {
                RoleClaimType = "role",
                ValidateIssuerSigningKey = true, IssuerSigningKey = key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuer = true, ValidIssuer = Issuer,
                ValidateAudience = true, ValidAudience = Audience,
                ValidateLifetime = true, RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromSeconds(15)
            };
        });
        services.AddAuthorization();
    }

    public static void UseWhitehatApi(this WebApplication app)
    {
        app.UseAttendanceDocs();
        var api = app.MapGroup("/api/v1").RequireAuthorization();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api/v1") && !ctx.Request.IsHttps
                && !app.Environment.IsDevelopment())
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            await next();
        });
        if (app.Services.GetService<SymmetricSecurityKey>() is null)
        {
            app.Use(async (ctx, next) =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api/v1")) ctx.Response.StatusCode = 503;
                else await next();
            });
        }

        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        api.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            id = user.FindFirstValue("sub"), email = user.FindFirstValue("email"),
            roles = user.FindAll("role").Select(claim => claim.Value)
        }));
        var auth = api.MapGroup("/auth").AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/register", Register).Produces(204).Produces(400).Produces(403);
        auth.MapPost("/login", Login).Produces<TokenResponse>().Produces(401);
        api.MapAttendance();
    }

    private static async Task<IResult> Register(RegistrationCredentials input, IConfiguration config,
        [Microsoft.AspNetCore.Mvc.FromServices] Accounts db, [Microsoft.AspNetCore.Mvc.FromServices] UserManager<IdentityUser> users, IHostEnvironment environment)
    {
        if (config["Registration:Invite"] is not { Length: >= 32 } expected || input.Invite is null
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(input.Invite)))
            return Results.StatusCode(403);
        if (!input.Valid) return Results.BadRequest();
        if (environment.IsDevelopment()) await db.Database.EnsureCreatedAsync();
        var user = new IdentityUser { UserName = input.Email, Email = input.Email };
        var result = await users.CreateAsync(user, input.Password);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(result.Errors.Select(e => e.Code));
    }

    private record TokenResponse(string AccessToken, string TokenType, int ExpiresIn);

    private static async Task<IResult> Login(LoginCredentials input, [Microsoft.AspNetCore.Mvc.FromServices] AccountLogin login,
        [Microsoft.AspNetCore.Mvc.FromServices] SymmetricSecurityKey key, HttpResponse response)
    {
        if (!input.Valid) return Results.Unauthorized();
        var user = await login.VerifyAsync(input.Email, input.Password);
        if (user is null) return Results.Unauthorized();

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, Expires = DateTime.UtcNow.AddSeconds(Lifetime),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = user.Id, ["email"] = user.Email!, ["role"] = await login.RolesAsync(user)
            },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        });
        response.Headers.CacheControl = "no-store";
        return Results.Ok(new TokenResponse(token, "Bearer", Lifetime));
    }
}

public sealed class AccountLogin(SignInManager<IdentityUser> signIn,Accounts db)
{
    public Task<IList<string>> RolesAsync(IdentityUser user) => signIn.UserManager.GetRolesAsync(user);

    public async Task<IdentityUser?> VerifyAsync(string email, string password)
    {
        var user = await signIn.UserManager.FindByNameAsync(email);
        if (user is null) return null;
        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        return result.Succeeded && !await Workforce.Disabled(db,user.Id) ? user : null;
    }
}
