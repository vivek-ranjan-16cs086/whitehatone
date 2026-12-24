using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Whitehatone.Endpoints;

public enum EyeState { Unknown, Open, Closed }
public readonly record struct CameraPose(double Yaw, double Width, double X, double Y, EyeState Eyes = EyeState.Unknown);

public sealed record PunchCameraResult(bool InFrame, bool Ready, int Step, string Message,
    string? Ticket = null, bool? Liveness = null, bool? Face = null, int? HoldSecondsRemaining = null,
    string? Action = null, int TotalSteps = 5);

public sealed class PunchCaptureChallenge(IMemoryCache cache, TimeProvider clock)
{
    private const int GestureCount = 4;
    private const int FinalStep = GestureCount + 1;
    private static readonly TimeSpan MinimumFrameGap = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan BlinkWindow = TimeSpan.FromSeconds(4);

    private sealed class Capture(string account, Guid requestId, bool checkIn, double yaw, DateTimeOffset acceptedAt, byte[] digest, string[] actions)
    {
        public string Account { get; } = account;
        public Guid RequestId { get; } = requestId;
        public bool CheckIn { get; } = checkIn;
        public double Yaw { get; } = yaw;
        public double LastYaw { get; set; } = yaw;
        public string[] Actions { get; } = actions;
        public int Step { get; set; } = 1;
        public DateTimeOffset AcceptedAt { get; set; } = acceptedAt;
        public List<byte[]> Digests { get; } = [digest];
        public DateTimeOffset? ClosedAt { get; set; }
        public bool OpenObserved { get; set; }
        public bool Consumed { get; set; }

        public void ResetBlink() { OpenObserved = false; ClosedAt = null; }
    }

    private static string Key(string ticket) => "punch-camera:" + ticket;

    private static string[] ShuffleActions()
    {
        string[] actions = ["left", "right", "straight", "blink"];
        do
        {
            for (var i = actions.Length - 1; i > 0; i--)
            {
                var j = RandomNumberGenerator.GetInt32(i + 1);
                (actions[i], actions[j]) = (actions[j], actions[i]);
            }
            var straight = Array.IndexOf(actions, "straight");
            // Straight is a meaningful change of pose only after a turn.
            if (straight > 0 && actions[straight - 1] is "left" or "right") return actions;
        } while (true);
    }

    private static string CurrentAction(Capture? capture, int step) => step switch
    {
        0 => "match",
        FinalStep => "finish",
        _ => capture!.Actions[step - 1]
    };

    private static string Prompt(string action) => action switch
    {
        "match" => "Look straight at the camera.",
        "left" => "Turn your head slightly left.",
        "right" => "Turn your head slightly right.",
        "straight" => "Look straight at the camera.",
        "blink" => "Look straight and blink once, slowly.",
        "finish" => "Look straight briefly to finish verification.",
        _ => "Complete the live check."
    };

    private static int DisplayStep(int step) => Math.Min(step + 1, FinalStep);

    public async Task<PunchCameraResult> CheckFrame(string account, Guid requestId, bool checkIn, byte[] frame, string? ticket,
        Func<bool, bool, Action<CameraPose>, Task> verify)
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
                    capture.ResetBlink();
                    return new(false, false, DisplayStep(step), "Show a fresh live camera frame.", ticket, Action: CurrentAction(capture, step));
                }
            }
        }

        var action = CurrentAction(capture, step);
        var inFrame = false;
        CameraPose pose = default;
        try
        {
            await verify(step == 0 || step == FinalStep, action == "blink", measured =>
            {
                pose = measured;
                inFrame = Math.Abs(pose.X - .5) <= .24 && Math.Abs(pose.Y - .5) <= .30;
                if (!inFrame) throw new AttendanceError("Move your face into the center of the guide.");
                var delta = pose.Yaw - (capture?.Yaw ?? 0);
                var correctPose = action switch
                {
                    "left" => delta >= .07 && pose.Yaw >= .07,
                    "right" => delta <= -.07 && pose.Yaw <= -.07,
                    "straight" => Math.Abs(pose.Yaw) <= .20 && Math.Abs(pose.Yaw - capture!.LastYaw) >= .07,
                    _ => Math.Abs(pose.Yaw) <= .20
                };
                if (!correctPose) throw new AttendanceError(Prompt(action));
            });
        }
        catch (FaceLivenessError)
        {
            ResetCurrentBlink(capture, step);
            return new(inFrame, false, DisplayStep(step), "Live check pending. Face a light source and look at the camera.", ticket, false, Action: action);
        }
        catch (FaceMismatchError)
        {
            ResetCurrentBlink(capture, step);
            return new(inFrame, false, DisplayStep(step), "Face does not match the registered face. Keep your own face in view.", ticket, null, false, Action: action);
        }
        catch (AttendanceError error)
        {
            ResetCurrentBlink(capture, step);
            return new(inFrame, false, DisplayStep(step), error.Message, ticket, Action: action);
        }

        var now = clock.GetUtcNow();
        if (capture == null)
        {
            ticket = Guid.NewGuid().ToString("N");
            capture = new Capture(account, requestId, checkIn, pose.Yaw, now, digest, ShuffleActions());
            cache.Set(Key(ticket), capture, TimeSpan.FromMinutes(2));
            action = CurrentAction(capture, capture.Step);
            return new(true, false, DisplayStep(capture.Step), "Face matched. Now verifying liveness and anti-spoofing. " + Prompt(action), ticket, null, true, Action: action);
        }

        lock (capture)
        {
            if (capture.Consumed || capture.Step != step)
                throw new AttendanceError("The live camera challenge changed. Start again.");
            if (capture.Digests.Any(accepted => CryptographicOperations.FixedTimeEquals(accepted, digest)))
            {
                capture.ResetBlink();
                return new(false, false, DisplayStep(step), "Show a fresh live camera frame.", ticket, Action: action);
            }
            if (now - capture.AcceptedAt < MinimumFrameGap)
                return new(true, false, DisplayStep(step), Prompt(action), ticket, null, true, Action: action);

            capture.Digests.Add(digest);
            if (action == "blink")
            {
                if (capture.ClosedAt is { } closedAt && now - closedAt > BlinkWindow) capture.ResetBlink();
                if (pose.Eyes == EyeState.Open)
                {
                    if (capture.ClosedAt == null)
                    {
                        capture.OpenObserved = true;
                        return new(true, false, DisplayStep(step), "Blink once, then open your eyes.", ticket, null, true, Action: action);
                    }
                }
                else
                {
                    if (pose.Eyes == EyeState.Closed && capture.OpenObserved)
                        capture.ClosedAt ??= now;
                    return new(true, false, DisplayStep(step), capture.ClosedAt != null ? "Now open your eyes." : Prompt(action), ticket, null, true, Action: action);
                }
            }

            capture.ResetBlink();
            capture.LastYaw = pose.Yaw;
            capture.AcceptedAt = now;
            capture.Step++;
            if (capture.Step > FinalStep)
                return new(true, true, FinalStep, "Live challenge completed. Recording attendance.", ticket, true, true, Action: "complete");
            action = CurrentAction(capture, capture.Step);
            return new(true, false, DisplayStep(capture.Step), Prompt(action), ticket, null, true, Action: action);
        }
    }

    private static void ResetCurrentBlink(Capture? capture, int step)
    {
        if (capture == null) return;
        lock (capture)
        {
            if (capture.Step == step) capture.ResetBlink();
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
