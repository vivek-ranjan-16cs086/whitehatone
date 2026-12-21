using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Whitehatone.Endpoints;

public static class SuperAdminSeeder
{
    public static async Task SeedSuperAdminAsync(this WebApplication app)
    {
        const string role = "SuperAdmin";
        var email = app.Configuration["SuperAdmin:Email"]?.Trim();
        var password = app.Configuration["SuperAdmin:Password"];
        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(password)) return;
        if (email is not { Length: > 0 and <= 254 } || !new EmailAddressAttribute().IsValid(email)
            || password is not { Length: >= 12 and <= 128 })
            throw new InvalidOperationException("Configure a valid SuperAdmin email and 12–128 character password.");

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Accounts>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        await db.Database.EnsureCreatedAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var existing = await users.FindByEmailAsync(email);
        if (existing != null)
        {
            if (!await users.IsInRoleAsync(existing, role))
                app.Logger.LogWarning("SuperAdmin seed skipped because the email is already registered without that role.");
            return;
        }

        if (!await roles.RoleExistsAsync(role))
            Check(await roles.CreateAsync(new IdentityRole(role)));
        var admin = new IdentityUser { Email = email, UserName = email };
        Check(await users.CreateAsync(admin, password));
        Check(await users.AddToRoleAsync(admin, role));
        await transaction.CommitAsync();
        app.Logger.LogInformation("SuperAdmin account created.");
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException("SuperAdmin seed failed: " +
                string.Join(", ", result.Errors.Select(e => e.Code)));
    }
}
