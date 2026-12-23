using System.ComponentModel.DataAnnotations;
using Amazon.Rekognition;
using Amazon.Rekognition.Model;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Whitehatone.Endpoints;

public sealed class EmployeeDetails
{
    [Key] public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    [MaxLength(40)] public string? Code { get; set; }
    [MaxLength(32), Phone] public string? Mobile { get; set; }
    [MaxLength(100)] public string? Manager { get; set; }
    [MaxLength(50)] public string? EmploymentType { get; set; }
    public DateOnly? Joined { get; set; }
    public DateOnly? BirthDate { get; set; }
    [MaxLength(300)] public string? Address { get; set; }
    [MaxLength(100)] public string? EmergencyContact { get; set; }
    [MaxLength(32), Phone] public string? EmergencyPhone { get; set; }
    public byte[]? ProtectedFace { get; set; }
    public DateTime? EnrolledUtc { get; set; }
    public string? EnrolledBy { get; set; }
}

public sealed class EmployeeInput
{
    [MaxLength(40)] public string? Code { get; set; }
    [MaxLength(32), Phone] public string? Mobile { get; set; }
    [MaxLength(100)] public string? Manager { get; set; }
    [MaxLength(50)] public string? EmploymentType { get; set; }
    public DateOnly? Joined { get; set; }
    public DateOnly? BirthDate { get; set; }
    [MaxLength(300)] public string? Address { get; set; }
    [MaxLength(100)] public string? EmergencyContact { get; set; }
    [MaxLength(32), Phone] public string? EmergencyPhone { get; set; }
    public bool Consent { get; set; }
    public bool RemoveFace { get; set; }
}

public interface ILocalFaceVerifier : IFaceVerifier { }

public interface IFaceVerifier
{
    bool Enabled { get; }
    Task<byte[]> Enroll(string account, byte[] image);
    Task Verify(string account, byte[] reference, byte[]? image);
}

public sealed class FaceVerifier(IConfiguration config, IDataProtectionProvider keys,
    ILogger<FaceVerifier> logger) : IFaceVerifier, IDisposable
{
    private readonly Lazy<AmazonRekognitionClient> client = new(() =>
        new AmazonRekognitionClient(Amazon.RegionEndpoint.GetBySystemName(config["Face:Region"]!)));
    public bool Enabled => config.GetValue<bool>("Face:Enabled") && !string.IsNullOrWhiteSpace(config["Face:Region"]);
    public void Dispose() { if (client.IsValueCreated) client.Value.Dispose(); }

    private IDataProtector Protector(string account) => keys.CreateProtector("EmployeeFace.v1", account);
    private static Image Photo(byte[] bytes) => new() { Bytes = new MemoryStream(bytes, false) };

    private async Task Check(byte[]? image, Func<byte[], CancellationToken, Task> operation)
    {
        if (!Enabled) throw new AttendanceError("Face verification is unavailable. Contact HR.");
        if (image is not { Length: > 3 and <= 2097152 } ||
            !(image.AsSpan().StartsWith(new byte[]{255,216,255}) ||
              image.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})))
            throw new AttendanceError("Provide a JPEG or PNG face photo up to 2 MB.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await operation(image, timeout.Token); }
        catch (AttendanceError) { throw; }
        catch (InvalidImageFormatException) { throw new AttendanceError("Use a valid JPEG or PNG photo."); }
        catch (Exception ex) when (ex is Amazon.Runtime.AmazonClientException or Amazon.Runtime.AmazonServiceException
            or OperationCanceledException or HttpRequestException or System.Security.Cryptography.CryptographicException)
        {
            logger.LogWarning("Face service error {ErrorType}", ex.GetType().Name);
            throw new AttendanceError("Face verification failed. Retry or contact HR.");
        }
    }

    public async Task<byte[]> Enroll(string account, byte[] image)
    {
        await Check(image, async (bytes, token) => {
            var result = await client.Value.DetectFacesAsync(new DetectFacesRequest { Image = Photo(bytes) }, token);
            if (result.FaceDetails?.Count != 1) throw new AttendanceError("Use a clear photo of exactly one person.");
        });
        return Protector(account).Protect(image);
    }

    public Task Verify(string account, byte[] reference, byte[]? image) =>
        Check(image, async (bytes, token) => {
            var result = await client.Value.CompareFacesAsync(new CompareFacesRequest {
                SourceImage = Photo(Protector(account).Unprotect(reference)), TargetImage = Photo(bytes),
                SimilarityThreshold = 99f
            }, token);
            if ((result.FaceMatches?.Count ?? 0) + (result.UnmatchedFaces?.Count ?? 0) > 1)
                throw new AttendanceError("Multiple faces detected. Only your face should be in the preview.");
            if (result.UnmatchedFaces?.Count == 1) throw new FaceMismatchError();
            if (result.FaceMatches?.Count != 1) throw new AttendanceError("No comparable face detected. Face the camera in even lighting.");
        });
}

public sealed class FaceAudit
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    [MaxLength(255)] public required string Actor { get; set; }
    [MaxLength(40)] public required string Action { get; set; }
    [MaxLength(300)] public string? Reason { get; set; }
    public DateTime AtUtc { get; set; }
}