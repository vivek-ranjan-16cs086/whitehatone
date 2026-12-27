using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Whitehatone.Web.Models;

public static class Icons
{
    /// <summary>The icon file with its version, so browsers fetch it again as soon as an icon was added.</summary>
    public static string IconFile(this HttpContext context) =>
        context.RequestServices.GetRequiredService<IFileVersionProvider>().AddFileVersionToPath(context.Request.PathBase, "/icons/hr.svg");
}
