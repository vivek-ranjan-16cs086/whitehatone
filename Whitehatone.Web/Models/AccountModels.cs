using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed class EditProfile
{
    [Required, StringLength(80), Display(Name = "Display name")]
    public string DisplayName { get; set; } = "";
    [Phone, StringLength(25), Display(Name = "Phone number")]
    public string? Phone { get; set; }
}

public sealed class PasswordChange
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = "";
    [Required, StringLength(128, MinimumLength = 12), DataType(DataType.Password), Display(Name = "New password")]
    public string NewPassword { get; set; } = "";
    [Required, Compare(nameof(NewPassword)), DataType(DataType.Password), Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = "";
}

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
}

public static class WebSession
{
    public static async Task Validate(Microsoft.AspNetCore.Authentication.Cookies.CookieValidatePrincipalContext context)
    {
        var users = context.HttpContext.RequestServices.GetService<UserManager<IdentityUser>>();
        var stamp = context.Principal?.FindFirst("web_stamp")?.Value;
        if (stamp == null || users == null || (await users.GetUserAsync(context.Principal!))?.SecurityStamp != stamp)
            context.RejectPrincipal();
    }
}
