using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Whitehatone.Endpoints;

public sealed record PunchCameraResult(bool InFrame, bool Ready, int Step, string Message,
    string? Ticket = null, bool? Liveness = null, bool? Face = null, int? HoldSecondsRemaining = null);

public sealed class PunchCaptureChallenge(IMemoryCache cache, TimeProvider clock)
{
    private const int FinalStep = 3;
    private static readonly TimeSpan HoldDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MaximumFrameGap = TimeSpan.FromSeconds(2.5);
    private sealed class Capture(string account, Guid requestId, bool checkIn, double yaw, DateTimeOffset acceptedAt, byte[] digest)
    {
        public string Account { get; } = account;
        public Guid RequestId { get; } = requestId;
        public bool CheckIn { get; } = checkIn;
        public double Yaw { get; } = yaw;
        public int Step { get; set; } = 1;
        public DateTimeOffset AcceptedAt { get; set; } = acceptedAt;
        public List<byte[]> Digests { get; } = [digest];
        public DateTimeOffset? HoldStartedAt { get; set; }
        public DateTimeOffset? LastPoseAt { get; set; }
        public int PoseSamples { get; set; }
        public bool Consumed { get; set; }

        public void ResetHold()
        {
            HoldStartedAt = LastPoseAt = null;
            PoseSamples = 0;
        }
    }

    private static string Key(string ticket) => "punch-camera:" + ticket;
    private static string Prompt(int step) => step switch
    {
        0 => "Look straight ahead and hold still.",
        1 => "Turn left and hold for 3 seconds.",
        2 => "Turn right and hold for 3 seconds.",
        3 => "Turn straight and look at the camera.",
        _ => "Complete the live check."
    };

    public async Task<PunchCameraResult> CheckFrame(string account, Guid requestId, bool checkIn, byte[] frame, string? ticket,
        Func<bool, Action<double, double, double, double>, Task> verify)
    {
        if (requestId == Guid.Empty || frame.Length is < 4 or > 524288)
            throw new AttendanceError("A valid attendance request and camera frame are required.");

        Capture? capture = null;
        if (!string.IsNullOrEmpty(ticket))
        {
            if (!Guid.TryParseExact(ticket, "N", out _) || !cache.TryGetValue(Key(ticket), out capture) || capture == null ||
                capture.Account != account || capture.RequestId != requestId || capture.CheckIn != checkIn)
                throw new AttendanceError("The live camera challenge expired. Start again.");
        }

        var digest = SHA256.HashData(frame);
        var step = 0;
        if (capture != null)
        {
            lock (capture)
            {
                if (capture.Consumed || capture.Step > FinalStep)
                    throw new AttendanceError("The live camera challenge has ended. Start again.");
                step = capture.Step;
                if (capture.Digests.Any(accepted => CryptographicOperations.FixedTimeEquals(accepted, digest)))
                {
                    capture.ResetHold();
                    return new(false, false, step + 1, "Show the requested live head movement.", ticket);
                }
            }
        }
        var inFrame = false;
        double yaw = 0;
        var checkLiveness = step == 0 || step == FinalStep;
        try
        {
            await verify(checkLiveness, (measuredYaw, width, x, y) =>
            {
                inFrame = Math.Abs(x - .5) <= .24 && Math.Abs(y - .5) <= .30;
                if (!inFrame) throw new AttendanceError("Move your face into the center of the guide.");
                yaw = measuredYaw;
                var delta = yaw - (capture?.Yaw ?? 0);
                var correctPose = step switch
                {
                    0 => Math.Abs(yaw) <= .20,
                    1 => delta >= .10 && yaw >= .08,
                    2 => delta <= -.10 && yaw <= -.08,
                    _ => Math.Abs(yaw) <= .22
                };
                if (!correctPose) throw new AttendanceError(Prompt(step));
            });
        }
        catch (FaceLivenessError)
        {
            ResetCurrentHold(capture, step);
            return new(inFrame, false, step + 1, "Live check pending. Face a light source and hold still.", ticket, false);
        }
        catch (FaceMismatchError)
        {
            ResetCurrentHold(capture, step);
            return new(inFrame, false, step + 1, "Face does not match the registered face. Keep your own face in view.", ticket,
                null, false);
        }
        catch (AttendanceError error)
        {
            ResetCurrentHold(capture, step);
            return new(inFrame, false, step + 1, error.Message, ticket);
        }

        var now = clock.GetUtcNow();
        if (capture == null)
        {
            ticket = Guid.NewGuid().ToString("N");
            cache.Set(Key(ticket), new Capture(account, requestId, checkIn, yaw, now, digest), TimeSpan.FromMinutes(2));
            return new(true, false, 2, "Face matched. Now verifying liveness and anti-spoofing. " + Prompt(1), ticket, null, true, 3);
        }
        lock (capture)
        {
            if (capture.Consumed || capture.Step != step)
                throw new AttendanceError("The live camera challenge changed. Start again.");
            if (capture.Digests.Any(accepted => CryptographicOperations.FixedTimeEquals(accepted, digest)))
            {
                capture.ResetHold();
                return new(false, false, step + 1, "Show the requested live head movement.", ticket);
            }
            capture.Digests.Add(digest);
            if (step is 1 or 2)
            {
                if (capture.LastPoseAt is not { } last || now - last > MaximumFrameGap)
                    capture.ResetHold();
                capture.HoldStartedAt ??= now;
                capture.LastPoseAt = now;
                capture.PoseSamples++;
                var elapsed = now - capture.HoldStartedAt.Value;
                if (elapsed < HoldDuration || capture.PoseSamples < 3)
                {
                    var remaining = Math.Max(1, (int)Math.Ceiling((HoldDuration - elapsed).TotalSeconds));
                    return new(true, false, step + 1, Prompt(step), ticket, null, true, remaining);
                }
            }
            else if (now - capture.AcceptedAt < TimeSpan.FromMilliseconds(500))
                return new(true, false, step + 1, Prompt(step), ticket, null, true);
            capture.ResetHold();
            capture.AcceptedAt = now;
            capture.Step++;
            return capture.Step > FinalStep
                ? new(true, true, FinalStep + 1, "Live challenge completed. Recording attendance.", ticket, true, true)
                : new(true, false, capture.Step + 1, Prompt(capture.Step), ticket, null, true, capture.Step == 2 ? 3 : null);
        }
    }

    private static void ResetCurrentHold(Capture? capture, int step)
    {
        if (capture == null) return;
        lock (capture)
        {
            if (capture.Step == step) capture.ResetHold();
        }
    }

    public void Consume(string account, PunchRequest request)
    {
        if (request.CaptureTicket is not { } ticket || !Guid.TryParseExact(ticket, "N", out _) ||
            !cache.TryGetValue<Capture>(Key(ticket), out var capture) || capture == null ||
            capture.Account != account || capture.RequestId != request.RequestId || capture.CheckIn != request.CheckIn ||
            request.FaceImage == null)
            throw new AttendanceError("Complete the live camera challenge before recording attendance.");
        lock (capture)
        {
            if (capture.Consumed || capture.Step != FinalStep + 1 ||
                clock.GetUtcNow() - capture.AcceptedAt > TimeSpan.FromSeconds(35) ||
                !CryptographicOperations.FixedTimeEquals(capture.Digests[^1], SHA256.HashData(request.FaceImage)))
                throw new AttendanceError("Live camera verification is incomplete or expired. Start again.");
            capture.Consumed = true;
            cache.Remove(Key(ticket));
        }
    }
}
