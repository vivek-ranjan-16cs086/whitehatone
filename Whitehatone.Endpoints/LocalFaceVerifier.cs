using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace Whitehatone.Endpoints;

public sealed class LocalFaceVerifier(IConfiguration config, IDataProtectionProvider keys,
    ILogger<LocalFaceVerifier> logger, IHostEnvironment? environment = null) : ILocalFaceVerifier, IDisposable
{
    private const double MatchThreshold = 0.50;
    private readonly bool diagnostics = environment?.IsDevelopment() == true;
    private static readonly string Models = Path.Combine(AppContext.BaseDirectory, "FaceModels");
    private static readonly string DetectorFile = Path.Combine(Models, "face_detection_yunet_2023mar.onnx");
    private static readonly string EncoderFile = Path.Combine(Models, "face_recognition_sface_2021dec.onnx");
    private static readonly Size Input = new(640, 640);
    private static readonly Size Crop = new(112, 112);
    private readonly SemaphoreSlim gate = new(1, 1);
    private FaceDetectorYN? detector;
    private Net? encoder;
    private PassiveLiveness? liveness;
    private EyeStateDetector? eyes;

    public string? UnavailableReason
    {
        get
        {
            if (!config.GetValue("Face:Enabled", true)) return "Face verification is disabled in the site settings.";
            if (!string.Equals(config["Face:Provider"] ?? "Local", "Local", StringComparison.OrdinalIgnoreCase))
                return "Select the Local face provider in the site settings.";
            if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
                return "The face matcher requires a 64-bit Windows application process.";
            if (!File.Exists(DetectorFile) || !File.Exists(EncoderFile) ||
                (config.GetValue("Face:LivenessValidated", false) && (!File.Exists(Path.Combine(Models, "MiniFAS-minifasnet_v2.onnx")) || !File.Exists(Path.Combine(Models, "ocec_s.onnx")))))
                return "The face model files are missing from the deployment.";
            return null;
        }
    }

    public bool Enabled => UnavailableReason == null;
    public bool LivenessValidated => config.GetValue("Face:LivenessValidated", false);

    private IDataProtector Protector(string account) => keys.CreateProtector("EmployeeFace.v1", account);

    public Task<byte[]> Enroll(string account, byte[] image) => Match(account, null, image);

    public Task Verify(string account, byte[] reference, byte[]? image) => Match(account, reference, image, true);

    public Task ComparePortraits(string account, byte[] reference, byte[] image) => Match(account, reference, image);
    public Task VerifyCameraFrame(string account, byte[] reference, byte[] image, bool checkLiveness, bool checkEyes, Action<CameraPose> observe) =>
        Match(account, reference, image, attendance: true, observe: observe, checkLiveness: checkLiveness, checkEyes: checkEyes);

    private async Task<byte[]> Match(string account, byte[]? reference, byte[]? image, bool attendance = false,
        Action<CameraPose>? observe = null, bool checkLiveness = true, bool checkEyes = false)
    {
        if (!Enabled) throw new AttendanceError("Local face verification requires a configured 64-bit Windows host.");
        if (image is not { Length: > 3 and <= 2097152 })
            throw new AttendanceError("Capture a JPEG or PNG photo up to 2 MB.");
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(8)))
            throw new AttendanceError("The camera service is busy. Please try again.");
        try
        {
            var requireLiveness = attendance && config.GetValue("Face:LivenessValidated", false);
            if (attendance && !requireLiveness)
            {
                if (diagnostics) logger.LogInformation("Face verification stopped before comparison: liveness validation pending");
                throw new AttendanceError("Automatic punches are pending liveness validation. Contact HR for manual attendance.");
            }
            using var live = Encode(image, requireLiveness && checkLiveness, observe, checkEyes);
            if (reference == null)
            {
                if (!live.GetArray(out float[] features) || features.Length != 128)
                    throw new AttendanceError("Could not create the face template.");
                var template = new byte[4 + features.Length * sizeof(float)];
                try
                {
                    "SFT1"u8.CopyTo(template);
                    Buffer.BlockCopy(features, 0, template, 4, template.Length - 4);
                    return Protector(account).Protect(template);
                }
                finally
                {
                    Array.Clear(features);
                    CryptographicOperations.ZeroMemory(template);
                }
            }
            var bytes = Protector(account).Unprotect(reference);
            try
            {
                var isTemplate = bytes.AsSpan().StartsWith("SFT1"u8);
                if (isTemplate && bytes.Length != 516)
                    throw new AttendanceError("The saved face template has an invalid length. Contact HR.");
                using var enrolled = isTemplate
                    ? new Mat(1, 128, MatType.CV_32FC1)
                    : Encode(bytes);
                if (isTemplate)
                    System.Runtime.InteropServices.Marshal.Copy(bytes, 4, enrolled.Data, 512);
                var similarity = live.Dot(enrolled) / (live.Norm() * enrolled.Norm());
                if (!double.IsFinite(similarity))
                    throw new AttendanceError("Could not compare the face images. Retry in even lighting.");
                var matched = similarity >= MatchThreshold;
                if (diagnostics) logger.LogInformation("Face comparison cosine {Similarity:F4}, threshold {Threshold:F2}, matched {Matched}",
                    similarity, MatchThreshold, matched);
                if (!matched) throw new FaceMismatchError();
                return Array.Empty<byte>();
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "Face enrollment protection unavailable");
            throw new AttendanceError(reference == null ? "The server could not secure your enrollment. Contact HR."
                : "This server cannot open your saved enrollment. Ask HR to check the site's data protection keys or renew your face enrollment.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or BadImageFormatException or IOException)
        {
            logger.LogError(ex, "Local face matching unavailable");
            throw new AttendanceError("The face recognition service is unavailable. Ask HR to check the server installation.");
        }
        catch (Exception ex) when (ex is OpenCVException or OpenCvSharpException)
        {
            logger.LogError(ex, "Face recognition image processing failed");
            throw new AttendanceError("The server could not process the face image. Retry with a clear, front-facing photo. If this repeats, ask HR to check the face recognition logs.");
        }
        finally { gate.Release(); }
    }

    public async Task<(double Yaw, double Width, double X, double Y, float[] Features)> MeasureEnrollmentFrame(byte[] frame,
        bool requireLiveness = true, Action<double, double>? onPosition = null)
    {
        if (!Enabled || frame.Length is < 4 or > 524288)
            throw new AttendanceError("A local camera frame up to 512 KB is required.");
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(3)))
            throw new AttendanceError("Camera verification is busy. Hold your position.");
        try
        {
            (double Yaw, double Width, double X, double Y) pose = default;
            if (!config.GetValue("Face:LivenessValidated", false)) throw new AttendanceError("Live enrollment requires validated liveness.");
            using var embedding = Encode(frame, requireLiveness, observe: measured =>
            {
                pose = (measured.Yaw, measured.Width, measured.X, measured.Y);
                onPosition?.Invoke(measured.X, measured.Y);
            });
            if (!embedding.GetArray(out float[] features) || features.Length != 128)
                throw new AttendanceError("Face measurement unavailable.");
            return (pose.Yaw, pose.Width, pose.X, pose.Y, features);
        }
        finally { gate.Release(); }
    }

    private Mat Encode(byte[] bytes, bool requireLiveness = false, Action<CameraPose>? observe = null, bool checkEyes = false)
    {
        if (!(bytes.AsSpan().StartsWith(new byte[] { 255, 216, 255 }) ||
            bytes.AsSpan().StartsWith(new byte[] { 137,80,78,71,13,10,26,10 })))
            throw new AttendanceError("Use a JPEG or PNG portrait.");
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (original.Empty() || original.Total() > 16000000)
            throw new AttendanceError("Use a clear JPEG or PNG up to 16 megapixels.");
        detector ??= FaceDetectorYN.Create(DetectorFile, "", Input, 0.85f);
        encoder ??= CvDnn.ReadNetFromOnnx(EncoderFile) ?? throw new AttendanceError("Face model unavailable.");
        var scale = 640.0 / Math.Max(original.Cols, original.Rows);
        using var scaled = new Mat();
        Cv2.Resize(original, scaled, new Size(Math.Max(1, (int)(original.Cols * scale)),
            Math.Max(1, (int)(original.Rows * scale))));
        using var padded = new Mat();
        Cv2.CopyMakeBorder(scaled, padded, 0, 640 - scaled.Rows, 0, 640 - scaled.Cols, BorderTypes.Constant);
        using var faces = new Mat();
        detector.Detect(padded, faces);
        if (diagnostics)
            logger.LogInformation("Face detection count {Count}, single-face confidence {Confidence:F4}, input {Width}x{Height}",
                faces.Rows, faces.Rows == 1 ? faces.At<float>(0, 14) : (float?)null, original.Width, original.Height);
        if (faces.Rows < 1) throw new AttendanceError("No face detected. Center your face in the preview with light in front of you.");
        if (faces.Rows > 1) throw new AttendanceError("Multiple faces detected. Only your face should be in the preview.");
        if (faces.At<float>(0, 2) < 65) throw new AttendanceError("Your face is too far from the camera. Move closer and retry.");
        if (observe != null)
        {
            var faceX = faces.At<float>(0, 0);
            var faceY = faces.At<float>(0, 1);
            var faceWidth = faces.At<float>(0, 2);
            var faceHeight = faces.At<float>(0, 3);
            if (faceX < 0 || faceY < 0 || faceX + faceWidth > scaled.Width || faceY + faceHeight > scaled.Height)
                throw new AttendanceError("Move back so your entire face fits in the guide.");
            var eyeLeft = faces.At<float>(0, 4);
            var eyeRight = faces.At<float>(0, 6);
            var yaw = (faces.At<float>(0, 8) - (eyeLeft + eyeRight) / 2) / Math.Max(1, eyeRight - eyeLeft);
            var eyeState = EyeState.Unknown;
            if (checkEyes && Math.Abs(yaw) <= .20)
            {
                try
                {
                    eyes ??= new EyeStateDetector(Path.Combine(Models, "ocec_s.onnx"));
                    eyeState = eyes.Observe(original,
                        new Point2f((float)(eyeLeft / scale), (float)(faces.At<float>(0, 5) / scale)),
                        new Point2f((float)(eyeRight / scale), (float)(faces.At<float>(0, 7) / scale)));
                }
                catch (Microsoft.ML.OnnxRuntime.OnnxRuntimeException ex)
                {
                    logger.LogError(ex, "Eye state inference unavailable");
                    throw new AttendanceError("Blink verification is unavailable. Contact HR.");
                }
            }
            observe(new CameraPose(yaw, faceWidth / scaled.Width,
                (faceX + faceWidth / 2) / scaled.Width,
                (faceY + faceHeight / 2) / scaled.Height, eyeState));
        }

        // YuNet landmarks in SFace order: eyes, nose and mouth corners.
        if (requireLiveness)
        {
            try
            {
                liveness ??= new PassiveLiveness(Path.Combine(Models, "MiniFAS-minifasnet_v2.onnx"));
                var box = new Rect2d(faces.At<float>(0, 0) / scale, faces.At<float>(0, 1) / scale,
                    faces.At<float>(0, 2) / scale, faces.At<float>(0, 3) / scale);
                var threshold = config.GetValue("Face:LivenessThreshold", 0.95);
                if (!double.IsFinite(threshold) || threshold <= 0.5 || threshold >= 1)
                    throw new AttendanceError("Invalid server liveness threshold. Contact HR.");
                var score = liveness.Score(original, box);
                if (diagnostics) logger.LogInformation("Passive liveness score {Score:F4}, threshold {Threshold:F2}, passed {Passed}",
                    score, threshold, score >= threshold);
                if (!(score >= threshold))
                    throw new FaceLivenessError();
            }
            catch (Microsoft.ML.OnnxRuntime.OnnxRuntimeException ex)
            {
                logger.LogError(ex, "Local liveness inference unavailable");
                throw new AttendanceError("Live verification unavailable. Contact HR for manual attendance.");
            }
        }
        var landmarks = new Point2f[5];
        for (var i = 0; i < landmarks.Length; i++)
            landmarks[i] = new Point2f(faces.At<float>(0, 4 + i * 2), faces.At<float>(0, 5 + i * 2));
        Point2f[] target = [new(38.2946f,51.6963f), new(73.5318f,51.5014f), new(56.0252f,71.7366f),
            new(41.5493f,92.3655f), new(70.7299f,92.2041f)];
        using var sourcePoints = Mat.FromArray(landmarks);
        using var targetPoints = Mat.FromArray(target);
        using var transform = Cv2.EstimateAffinePartial2D(sourcePoints, targetPoints);
        if (transform == null || transform.Empty()) throw new AttendanceError("Look directly at the camera and retry.");
        using var aligned = new Mat();
        Cv2.WarpAffine(padded, aligned, transform, Crop);
        using var blob = CvDnn.BlobFromImage(aligned, 1, Crop, default, true, false);
        encoder.SetInput(blob);
        using var output = encoder.Forward();
        if (output.Type() != MatType.CV_32FC1 || output.Rows != 1 || output.Cols != 128 ||
            !double.IsFinite(output.Norm()) || output.Norm() <= 0)
            throw new AttendanceError("The recognition model returned an invalid face template.");
        return output.Clone();
    }

    public void Dispose()
    {
        detector?.Dispose();
        encoder?.Dispose();
        liveness?.Dispose();
        eyes?.Dispose();
        gate.Dispose();
    }
}
