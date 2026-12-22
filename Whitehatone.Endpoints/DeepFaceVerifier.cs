using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace Whitehatone.Endpoints;

public sealed class DeepFaceVerifier(HttpClient client, IConfiguration config, IDataProtectionProvider keys) : IFaceVerifier
{
    private Uri? Endpoint => Uri.TryCreate(config["Face:ServiceUrl"], UriKind.Absolute, out var uri)
        && (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) ? uri : null;
    public bool Enabled => config.GetValue("Face:Enabled", true) && Endpoint != null && config["Face:ServiceToken"] is { Length: >= 32 };
    private IDataProtector Protector(string account) => keys.CreateProtector("EmployeeFace.DeepFace.SFace.OpenCV.v1", account);

    private async Task<byte[]> Embed(byte[]? image)
    {
        if (!Enabled) throw new AttendanceError("The self-hosted recognition service is not configured.");
        if (image is not { Length: > 3 and <= 2097152 }) throw new AttendanceError("Capture a JPEG or PNG photo up to 2 MB.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new ByteArrayContent(image) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["Face:ServiceToken"]);
        try
        {
            using var response = await client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
                throw new AttendanceError("Capture exactly one clear, front-facing face.");
            response.EnsureSuccessStatusCode();
            var vector = await response.Content.ReadAsByteArrayAsync();
            if (vector.Length != 512) throw new AttendanceError("Invalid response from the recognition service.");
            return vector;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        { throw new AttendanceError("Face verification is unavailable. Retry or contact HR for manual attendance."); }
    }

    public async Task<byte[]> Enroll(string account, byte[] image)
    {
        var vector = await Embed(image);
        try { return Protector(account).Protect(vector); }
        finally { CryptographicOperations.ZeroMemory(vector); }
    }

    public async Task Verify(string account, byte[] reference, byte[]? image)
    {
        byte[] saved;
        try { saved = Protector(account).Unprotect(reference); }
        catch (CryptographicException) { throw new AttendanceError("Ask HR to check the enrollment keys or renew your enrollment for this recognition provider."); }
        try
        {
            if (saved.Length != 512) throw new AttendanceError("Invalid face enrollment. Contact HR.");
            var live = await Embed(image);
            try
            {
                double dot = 0, a = 0, b = 0;
                for (var i = 0; i < saved.Length; i += sizeof(float))
                {
                    double x = BitConverter.ToSingle(saved, i), y = BitConverter.ToSingle(live, i);
                    dot += x * y;
                    a += x * x;
                    b += y * y;
                }
                var similarity = dot / Math.Sqrt(a * b);
                if (!double.IsFinite(similarity)) throw new AttendanceError("Invalid face template. Contact HR.");
                if (similarity < 0.50) throw new FaceMismatchError();
            }
            finally { CryptographicOperations.ZeroMemory(live); }
        }
        finally { CryptographicOperations.ZeroMemory(saved); }
    }
}
