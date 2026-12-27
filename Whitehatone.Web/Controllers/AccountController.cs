using System.Buffers.Binary;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("account")]
public class AccountController(Accounts db, UserManager<IdentityUser> users) : Controller
{
    private async Task<bool> Save(IdentityUser user, string key, string? value)
    {
        var entries = await db.UserClaims.Where(c => c.UserId == user.Id && c.ClaimType == key).ToListAsync();
        db.UserClaims.RemoveRange(entries);
        if (value != null) db.UserClaims.Add(new IdentityUserClaim<string> {
            UserId = user.Id, ClaimType = key, ClaimValue = value
        });
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            ModelState.AddModelError("", "Could not save changes. Refresh the page and try again.");
            return false;
        }
        TempData["AccountMessage"] = "Changes saved.";
        return true;
    }

    [HttpGet("profile"), OwnPage("own-profile")]
    public async Task<IActionResult> Profile()
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Unauthorized();
        var profile = await AccountDisplay.Load(db, user.Id);
        return View(new EditProfile { DisplayName = profile.Name ?? "", Phone = user.PhoneNumber });
    }

    [HttpPost("profile"), OwnPage("own-profile")]
    public async Task<IActionResult> Profile(EditProfile model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await users.GetUserAsync(User);
        if (user == null) return Unauthorized();
        if (user.PhoneNumber != model.Phone?.Trim())
        {
            user.PhoneNumber = model.Phone?.Trim();
            user.PhoneNumberConfirmed = false;
        }
        if (!await Save(user, AccountDisplay.NameKey, model.DisplayName.Trim())) return View(model);
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet("photo"), OwnPage("own-profile")]
    public IActionResult Photo() => View();

    [HttpPost("photo"), RequestSizeLimit(350000), OwnPage("own-profile")]
    public async Task<IActionResult> Photo(IFormFile? image, bool remove)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Unauthorized();
        string? value = null;
        if (!remove)
        {
            if (image is { Length: > 32 and <= 300000 })
            {
                using var buffer = new MemoryStream();
                await image.CopyToAsync(buffer);
                var bytes = buffer.ToArray();
                if (bytes.AsSpan(0, 16).SequenceEqual(Convert.FromHexString("89504E470D0A1A0A0000000D49484452"))
                    && BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) == 256
                    && BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) == 256
                    && bytes.AsSpan(bytes.Length - 12).SequenceEqual(Convert.FromHexString("0000000049454E44AE426082")))
                    value = Convert.ToBase64String(bytes);
            }
            if (value == null)
            {
                ModelState.AddModelError("", "Choose a valid photo and try again.");
                return View();
            }
        }
        if (!await Save(user, AccountDisplay.PhotoKey, value)) return View();
        return RedirectToAction(nameof(Photo));
    }

    [HttpGet("password")]
    public IActionResult Password() => View(new PasswordChange());

    [HttpPost("password"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Password(PasswordChange model)
    {
        if (model.NewPassword == model.CurrentPassword)
            ModelState.AddModelError(nameof(model.NewPassword), "Choose a different password.");
        if (!ModelState.IsValid) return View(model);
        var user = await users.GetUserAsync(User);
        if (user == null) return Unauthorized();
        var result = await users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError("", error.Description);
            return View(model);
        }
        await HttpContext.SignOutAsync("Web");
        TempData["AccountMessage"] = "Password changed. Sign in with your new password.";
        return LocalRedirect("/");
    }
}
