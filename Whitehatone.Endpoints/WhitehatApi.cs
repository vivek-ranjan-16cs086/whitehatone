using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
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

internal sealed class Accounts(DbContextOptions<Accounts> options)
    : IdentityDbContext<IdentityUser>(options);

public static class WhitehatApi
{
    private const string Issuer = "Whitehatone";
    private const string Audience = "Whitehatone.Api";
    private const int Lifetime = 900;
    private sealed record Credentials(string Email, string Password, string? Invite = null)
    {
        public bool Valid => Email is { Length: > 0 and <= 254 } && new EmailAddressAttribute().IsValid(Email)
            && Password is { Length: >= 12 and <= 128 };
    }

    public static void AddWhitehatApi(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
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
            app.Map("/api/v1/{**path}", () => Results.StatusCode(503));
            app.UseRateLimiter();
            app.UseAuthentication();
            app.UseAuthorization();
            return;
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
        auth.MapPost("/register", Register);
        auth.MapPost("/login", Login);
    }

    private static async Task<IResult> Register(Credentials input, IConfiguration config,
        Accounts db, UserManager<IdentityUser> users)
    {
        if (config["Registration:Invite"] is not { Length: >= 32 } expected || input.Invite is null
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(input.Invite)))
            return Results.StatusCode(403);
        if (!input.Valid) return Results.BadRequest();
        await db.Database.EnsureCreatedAsync();
        var user = new IdentityUser { UserName = input.Email, Email = input.Email };
        var result = await users.CreateAsync(user, input.Password);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(result.Errors.Select(e => e.Code));
    }

    private static async Task<IResult> Login(Credentials input, AccountLogin login,
        SymmetricSecurityKey key, HttpResponse response)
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
        return Results.Ok(new { accessToken = token, tokenType = "Bearer", expiresIn = Lifetime });
    }
}

public sealed class AccountLogin(IServiceProvider services, SignInManager<IdentityUser> signIn)
{
    public Task<IList<string>> RolesAsync(IdentityUser user) => signIn.UserManager.GetRolesAsync(user);

    public async Task<IdentityUser?> VerifyAsync(string email, string password)
    {
        await services.GetRequiredService<Accounts>().Database.EnsureCreatedAsync();
        var user = await signIn.UserManager.FindByNameAsync(email);
        if (user is null) return null;
        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        return result.Succeeded ? user : null;
    }
}
