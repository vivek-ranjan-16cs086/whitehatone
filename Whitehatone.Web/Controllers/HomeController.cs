using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Whitehatone.Endpoints;
using Microsoft.AspNetCore.Mvc;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class HomeController(IWebHostEnvironment environment, ILogger<HomeController> logger, ActivityHistory history) : Controller
{
    private bool Secure => Request.IsHttps || environment.IsDevelopment();

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if ((await HttpContext.AuthenticateAsync("Web")).Succeeded)
            return RedirectToAction(nameof(Dashboard));
        return LoginPage(new LoginModel());
    }

    private IActionResult LoginPage(LoginModel model)
    {
        ViewBag.Available = Secure && HttpContext.RequestServices.GetService<AccountLogin>() != null;
        return View("Index", model);
    }

    [HttpPost("/login"), ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginModel model)
    {
        if (!Secure) return StatusCode(403);
        var login = HttpContext.RequestServices.GetService<AccountLogin>();
        if (login is null || !ModelState.IsValid) return LoginPage(model);
        try
        {
            var user = await login.VerifyAsync(model.Email, model.Password);
            if (user != null)
            {
                var identity = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Id),
                    new Claim(ClaimTypes.Name, user.Email!),
                    new Claim("web_stamp", user.SecurityStamp!)
                }, "Web");
                foreach (var role in await login.RolesAsync(user))
                    identity.AddClaim(new Claim(ClaimTypes.Role, role));
                await HttpContext.SignInAsync("Web", new ClaimsPrincipal(identity));
                history.Record(user.Id, "Signed in", HttpContext);
                TempData["SignedIn"] = true;
                if (await HttpContext.RequestServices.GetRequiredService<Attendance>().PendingEnrollment(user.Id))
                    return RedirectToAction("Registration", "Attendance");
                return RedirectToAction(nameof(Dashboard));
            }
            ModelState.AddModelError("", "The email or password is incorrect.");
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or TimeoutException)
        {
            logger.LogWarning("Login storage unavailable ({ErrorType})", ex.GetType().Name);
            ModelState.AddModelError("", "Sign-in is temporarily unavailable. Please try again later.");
        }
        return LoginPage(model);
    }

    [HttpGet("/dashboard"), Authorize(AuthenticationSchemes = "Web")]
    public async Task<IActionResult> Dashboard()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        if (!User.IsInRole("HR") && !User.IsInRole("SuperAdmin") &&
            await HttpContext.RequestServices.GetRequiredService<Attendance>().PendingEnrollment(id))
            return RedirectToAction("Registration", "Attendance");
        return View(history.For(id));
    }

    [HttpGet("/dashboard/activity"), Authorize(AuthenticationSchemes = "Web")]
    public IActionResult ActivityLog()
    {
        ViewData["ActivityOnly"] = true;
        return View("Dashboard", Array.Empty<WebActivity>());
    }

    [HttpPost("/logout"), ValidateAntiForgeryToken, Authorize(AuthenticationSchemes = "Web")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync("Web");
        history.Record(User.FindFirstValue(ClaimTypes.NameIdentifier)!, "Signed out", HttpContext);
        return LocalRedirect("/");
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
