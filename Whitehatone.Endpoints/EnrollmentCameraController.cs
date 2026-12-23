using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Whitehatone.Endpoints;

namespace Whitehatone.Endpoints;


[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("attendance/enrollment-camera")]
public sealed class EnrollmentCameraController(IMemoryCache cache, IFaceVerifier verifier,
    IHostEnvironment? environment = null, ILogger<EnrollmentCameraController>? logger = null) : Controller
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

    [HttpPost, RequestSizeLimit(800000), Authorize(AuthenticationSchemes = "Web")]
    public async Task<IActionResult> Frame(byte[]? frame, string? ticket, string target, int step)
    {
        var actor = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub")!;
        if (string.IsNullOrWhiteSpace(target) || target.Length > 256 || frame == null || verifier is not LocalFaceVerifier local)
            return BadRequest(new { message = "Live camera verification is unavailable." });
        if (target != "self") return Forbid();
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
                var similarity = dot / Math.Sqrt(a * b);
                if (environment?.IsDevelopment() == true)
                    logger?.LogInformation("Enrollment pose {Step}: cosine {Similarity:F4}, threshold {Threshold:F2}, matched {Matched}",
                            step + 1, similarity, .50, similarity >= .50);
                if (!(similarity >= .50))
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
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or TypeInitializationException
            or IOException or OpenCvSharp.OpenCVException or OpenCvSharp.OpenCvSharpException)
        {
            logger?.LogError(e, "Enrollment camera frame processing failed");
            return StatusCode(503, new { message = "The server could not process the camera frame. Ask your administrator to check the local face models and native runtime." });
        }
    }

    [HttpPost("/api/v1/attendance/me/enrollment/frames"), Authorize(AuthenticationSchemes = "Bearer"), IgnoreAntiforgeryToken, RequestSizeLimit(800000)]
    public Task<IActionResult> MobileFrame([FromForm] byte[] frame, [FromForm] string? ticket, [FromForm] int step) =>
        Frame(frame, ticket, "self", step);

    [HttpPost("/api/v1/attendance/me/enrollment"), Authorize(AuthenticationSchemes = "Bearer"), IgnoreAntiforgeryToken, RequestSizeLimit(800000)]
    public async Task<IActionResult> MobileEnroll([FromServices] Attendance attendance, [FromForm] byte[] faceImage, [FromForm] bool consent)
    {
        try
        {
            RequireCapture(HttpContext, "self", faceImage);
            await attendance.EnrollSelf(User.FindFirstValue("sub")!, faceImage, consent);
            return NoContent();
        }
        catch (AttendanceError e) { return BadRequest(new { message = e.Message }); }
    }

    [NonAction]
    public static void RequireCapture(HttpContext context, string target, byte[]? frame)
    {
        var cache = context.RequestServices.GetRequiredService<IMemoryCache>();
        var key = "camera:" + context.Request.Form["captureTicket"].ToString();
        if (cache.TryGetValue<Capture>(key, out var capture) && capture != null)
        {
            lock (capture)
            {
                if (capture.Actor == (context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub")) && capture.Target == target &&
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
