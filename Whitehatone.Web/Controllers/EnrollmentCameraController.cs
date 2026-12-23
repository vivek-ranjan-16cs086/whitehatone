using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Whitehatone.Endpoints;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance/enrollment-camera")]
public sealed class EnrollmentCameraController(IMemoryCache cache, IFaceVerifier verifier) : Controller
{
    private sealed class Capture(string actor, string target, float[] features, double width, double yaw)
    {
        public string Actor { get; } = actor;
        public string Target { get; } = target;
        public float[] Features { get; } = features;
        public double Width { get; } = width;
        public double Yaw { get; } = yaw;
        public int Step = 1;
        public double X, Y, LastWidth;
        public DateTimeOffset LastAccepted = DateTimeOffset.UtcNow;
        public byte[]? Digest;
    }

    [HttpPost, RequestSizeLimit(800000)]
    public async Task<IActionResult> Frame(byte[]? frame, string? ticket, string target, int step)
    {
        var actor = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        if (string.IsNullOrWhiteSpace(target) || target.Length > 256 || frame == null || verifier is not LocalFaceVerifier local)
            return BadRequest(new { message = "Live camera verification is unavailable." });
        if (target != "self" && !User.IsInRole("HR") && !User.IsInRole("SuperAdmin")) return Forbid();
        Capture? capture = null;
        if (ticket != null && (!cache.TryGetValue("camera:" + ticket, out capture) || capture == null ||
            capture.Actor != actor || capture.Target != target))
            return BadRequest(new { message = "Capture expired. Open the camera again." });
        if (step != (capture?.Step ?? 0) || step >= 5)
            return BadRequest(new { message = "Restart the camera sequence." });
        try
        {
            var pose = await local.MeasureEnrollmentFrame(frame);
            if (capture == null)
            {
                if (Math.Abs(pose.Yaw) > .14 || Math.Abs(pose.X - .5) > .16 || Math.Abs(pose.Y - .5) > .22)
                    return Ok(new { accepted = false, message = "Center your face and look straight ahead." });
                ticket = Guid.NewGuid().ToString("N");
                cache.Set("camera:" + ticket, new Capture(actor, target, pose.Features, pose.Width, pose.Yaw), TimeSpan.FromMinutes(2));
            }
            else lock (capture)
            {
                if (capture.Step != step) return Conflict();
                var reference = capture.Features;
                double dot = 0, a = 0, b = 0;
                for (var i = 0; i < reference.Length; i++)
                {
                    dot += reference[i] * pose.Features[i];
                    a += reference[i] * reference[i];
                    b += pose.Features[i] * pose.Features[i];
                }
                if (!(dot / Math.Sqrt(a * b) >= .50))
                    return Ok(new { accepted = false, message = "Keep the same face in view and turn gently." });
                var delta = pose.Yaw - capture.Yaw;
                var forward = Math.Abs(pose.Yaw) <= .14 && Math.Abs(delta) <= .10;
                var passed = step switch
                {
                    1 => delta >= .20,
                    2 => delta <= -.20,
                    3 => forward && pose.Width >= capture.Width * 1.12,
                    4 => forward && Math.Abs(pose.Width / capture.LastWidth - 1) < .06 &&
                        Math.Abs(pose.X - capture.X) < .035 && Math.Abs(pose.Y - capture.Y) < .035,
                    _ => false
                };
                if (!passed || DateTimeOffset.UtcNow - capture.LastAccepted < TimeSpan.FromMilliseconds(650))
                    return Ok(new { accepted = false });
                capture.Step++;
                capture.LastAccepted = DateTimeOffset.UtcNow;
                capture.X = pose.X;
                capture.Y = pose.Y;
                capture.LastWidth = pose.Width;
                if (step == 4) capture.Digest = SHA256.HashData(frame);
            }
            return Ok(new { accepted = true, ticket });
        }
        catch (AttendanceError e) { return Ok(new { accepted = false, message = e.Message }); }
    }

    internal static void RequireCapture(HttpContext context, string target, byte[]? frame)
    {
        var cache = context.RequestServices.GetRequiredService<IMemoryCache>();
        var key = "camera:" + context.Request.Form["captureTicket"].ToString();
        if (cache.TryGetValue<Capture>(key, out var capture) && capture != null)
        {
            lock (capture)
            {
                if (capture.Actor == context.User.FindFirstValue(ClaimTypes.NameIdentifier) && capture.Target == target &&
                    frame != null && capture.Digest != null && SHA256.HashData(frame).SequenceEqual(capture.Digest))
                {
                    capture.Digest = null;
                    cache.Remove(key);
                    return;
                }
            }
        }
        throw new AttendanceError("Complete all five live camera steps again before saving the face.");
    }
}
