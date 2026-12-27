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
