using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Whitehatone.Endpoints;

/// <summary>HeadTop is the top of the head as a share of the frame height, 0 being the top edge.</summary>
public readonly record struct CameraPose(double Yaw, double Width, double X, double Y, double HeadTop = 0);

public sealed record PunchCameraResult(bool InFrame, bool Ready, int Step, string Message,
    string? Ticket = null, bool? Liveness = null, bool? Face = null, int? HoldSecondsRemaining = null,
    string? Action = null, int TotalSteps = 0, double? HeadTop = null);

public sealed class PunchCaptureChallenge(IMemoryCache cache, TimeProvider clock)
{
    private static readonly TimeSpan MinimumFrameGap = TimeSpan.FromMilliseconds(120);

    private sealed class Capture(string account, Guid requestId, bool checkIn, double yaw, DateTimeOffset acceptedAt, byte[] digest, string[] actions)
    {
        public string Account { get; } = account;
        public Guid RequestId { get; } = requestId;
        public bool CheckIn { get; } = checkIn;
        public double Yaw { get; } = yaw;
        public double LastYaw { get; set; } = yaw;
        public string[] Actions { get; } = actions;
        public int FinalStep => Actions.Length;
        public int Step { get; set; } = 1;
        public DateTimeOffset AcceptedAt { get; set; } = acceptedAt;
        public List<byte[]> Digests { get; } = [digest];
        public bool Consumed { get; set; }
    }

    private static string Key(string ticket) => "punch-camera:" + ticket;

    private static string[] SelectActions()
    {
        // Used only when passive liveness is inconclusive.
        return [RandomNumberGenerator.GetInt32(2) == 0 ? "left" : "right", "straight"];
    }

    private static string[] SelectPassiveActions() => [];

    private static string CurrentAction(Capture? capture, int step) => step == 0 ? "match" : capture!.Actions[step - 1];

    private static string Prompt(string action) => action switch
    {
        "match" => "Look straight at the camera.",
        "passive" => "Keep your face steady in the guide.",
        "left" => "Turn your head slightly left.",
        "right" => "Turn your head slightly right.",
        "straight" => "Look straight at the camera to finish verification.",
        _ => "Complete the live check."
    };

    private static PunchCameraResult Result(Capture? capture, int step, bool inFrame, bool ready, string message,
        string? ticket, bool? liveness = null, bool? face = null)
    {
        var total = capture?.Actions.Length ?? 0;
        return new(inFrame, ready, Math.Min(step, total), message, ticket, liveness, face,
            Action: ready ? "complete" : CurrentAction(capture, step), TotalSteps: total);
    }

    public async Task<PunchCameraResult> CheckFrame(string account, Guid requestId, bool checkIn, byte[] frame, string? ticket,
        Func<bool, Action<CameraPose>, Task> verify)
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
                if (capture.Consumed || capture.Step > capture.FinalStep)
                    throw new AttendanceError("The live camera challenge has ended. Start again.");
                step = capture.Step;
                if (capture.Digests.Any(accepted => CryptographicOperations.FixedTimeEquals(accepted, digest)))
                {
                    return Result(capture, step, false, false, "Show a fresh live camera frame.", ticket);
                }
            }
        }

        var action = CurrentAction(capture, step);
        var inFrame = false;
        CameraPose pose = default;
        try
        {
            await verify(capture == null || step == capture.FinalStep, measured =>
            {
                pose = measured;
                inFrame = Math.Abs(pose.X - .5) <= .24 && Math.Abs(pose.Y - .5) <= .30;
                if (!inFrame) throw new AttendanceError("Move your face into the center of the guide.");
                var delta = pose.Yaw - (capture?.Yaw ?? 0);
                var correctPose = action switch
                {
                    "passive" => Math.Abs(pose.Yaw) <= .20,
                    "left" => delta >= .07,
                    "right" => delta <= -.07,
                    "straight" => Math.Abs(pose.Yaw) <= .20 && Math.Abs(delta) <= .12 && Math.Abs(pose.Yaw - capture!.LastYaw) >= .05,
                    _ => Math.Abs(pose.Yaw) <= .20
                };
                if (!correctPose) throw new AttendanceError(Prompt(action));
            });
        }
        catch (FaceLivenessError)
        {
            if (capture == null)
            {
                ticket = Guid.NewGuid().ToString("N");
                capture = new Capture(account, requestId, checkIn, pose.Yaw, clock.GetUtcNow(), digest, SelectActions());
                cache.Set(Key(ticket), capture, TimeSpan.FromMinutes(2));
                action = CurrentAction(capture, capture.Step);
                return Result(capture, capture.Step, inFrame, false,
                    Prompt(action), ticket, false, null);
            }
            return Result(capture, step, inFrame, false, "Look straight with even light on your face.", ticket, false);
        }
        catch (FaceMismatchError)
        {
            return Result(capture, step, inFrame, false, "Face does not match the registered face. Keep your own face in view.", ticket, null, false);
        }
        catch (AttendanceError error)
        {
            return Result(capture, step, inFrame, false, error.Message, ticket);
        }

        var now = clock.GetUtcNow();
        if (capture == null)
        {
            ticket = Guid.NewGuid().ToString("N");
            capture = new Capture(account, requestId, checkIn, pose.Yaw, now, digest, SelectPassiveActions());
            cache.Set(Key(ticket), capture, TimeSpan.FromMinutes(2));
            capture.Step = 1;
            return Result(capture, capture.FinalStep, true, true,
                "Hold on while we record your attendance.", ticket, true, true) with { HeadTop = pose.HeadTop };
        }

        lock (capture)
        {
            if (capture.Consumed || capture.Step != step)
                throw new AttendanceError("The live camera challenge changed. Start again.");
            if (capture.Digests.Any(accepted => CryptographicOperations.FixedTimeEquals(accepted, digest)))
            {
                return Result(capture, step, false, false, "Show a fresh live camera frame.", ticket);
            }
            if (now - capture.AcceptedAt < MinimumFrameGap)
                return Result(capture, step, true, false, Prompt(action), ticket, null, true);

            capture.Digests.Add(digest);
            capture.LastYaw = pose.Yaw;
            capture.AcceptedAt = now;
            capture.Step++;
            if (capture.Step > capture.FinalStep)
                return Result(capture, capture.FinalStep, true, true, "Hold on while we record your attendance.", ticket, true, true) with { HeadTop = pose.HeadTop };
            action = CurrentAction(capture, capture.Step);
            return Result(capture, capture.Step, true, false, Prompt(action), ticket, null, true);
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
            if (capture.Consumed || capture.Step != capture.FinalStep + 1 ||
                clock.GetUtcNow() - capture.AcceptedAt < TimeSpan.FromSeconds(2) ||
                clock.GetUtcNow() - capture.AcceptedAt > TimeSpan.FromSeconds(35) ||
                !CryptographicOperations.FixedTimeEquals(capture.Digests[^1], SHA256.HashData(request.FaceImage)))
                throw new AttendanceError("Live camera verification is incomplete or expired. Start again.");
            capture.Consumed = true;
            cache.Remove(Key(ticket));
        }
    }
}
