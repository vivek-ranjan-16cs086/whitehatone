using Whitehatone.Endpoints;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(EnrollmentCameraController).Assembly);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<Whitehatone.Web.Models.ActivityHistory>();
builder.Services.AddSignalR();
builder.AddWhitehatApi();
builder.Services.AddAuthentication().AddCookie("Web", options =>
{
    options.Events.OnValidatePrincipal = Whitehatone.Web.Models.WebSession.Validate;
    var redirectToLogin = options.Events.OnRedirectToLogin;
    options.Events.OnRedirectToLogin = context =>
    {
        if ((context.Request.Path.StartsWithSegments("/access") || context.Request.Headers["X-Requested-With"]=="XMLHttpRequest") &&
            context.Request.Headers.Accept.Any(value=>value?.Contains("application/json")==true))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return context.Response.WriteAsJsonAsync(new { message = "Your session expired. Sign in again." });
        }
        if ((context.Request.Path == "/attendance/punch" || context.Request.Path == "/attendance/enrollment-camera")
            && context.Request.Headers.Accept == "application/json")
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        return redirectToLogin(context);
    };
    var redirectDenied=options.Events.OnRedirectToAccessDenied;
    options.Events.OnRedirectToAccessDenied=context=>
    {
        if(context.Request.Headers["X-Requested-With"]=="XMLHttpRequest")
        {
            context.Response.StatusCode=StatusCodes.Status403Forbidden;
            return context.Response.WriteAsJsonAsync(new {message="You do not have permission for this action."});
        }
        return redirectDenied(context);
    };
    // The dashboard refreshes itself; only what the user does may keep an idle session signed in.
    options.Events.OnCheckSlidingExpiration = context =>
    {
        if (context.Request.Path == "/dashboard/data" && context.Request.Query.ContainsKey("auto")) context.ShouldRenew = false;
        return Task.CompletedTask;
    };
    options.LoginPath = "/";
    options.Cookie.Name = "Whitehatone.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.SlidingExpiration = true;
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

#if SINGLE_SITE
app.UseWhitehatApi();
#else
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
#endif

app.MapStaticAssets();
app.MapHub<Whitehatone.Web.Hubs.NotificationHub>("/hubs/notifications");
app.MapGet("/health/face", (IServiceProvider services) =>
{
    var verifier = services.GetService<IFaceVerifier>();
    var reason = verifier is LocalFaceVerifier local ? local.UnavailableReason :
        verifier?.Enabled == true ? null : "The selected face provider is not configured.";
    return Results.Json(new { available = reason == null, reason }, statusCode: reason == null ? 200 : 503);
});

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
