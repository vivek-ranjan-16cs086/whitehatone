using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using OpenCvSharp;
using OpenCvSharp.Dnn;

try { await RunChecks(args); }
catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }

static async Task RunChecks(string[] args)
{
    if (args.Contains("--employee-preview"))
    {
        await HttpChecks.Run(preview: true);
        return;
    }
    if (args.Contains("--face-retry-check"))
    {
        var retryClock = new TestClock();
        var options = new DbContextOptionsBuilder<Accounts>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var data = new Accounts(options);
        var retry = new FaceRetryTracker(data, retryClock);
        async Task ExpectCooldown(Func<Task> attempt, int seconds)
        {
            try { await attempt(); }
            catch (FaceRetryCooldownError e) when (e.RetryAfterSeconds == seconds) { return; }
            throw new Exception($"Expected {seconds} second cooldown.");
        }
        foreach (var minutes in new[] { 2, 5, 10, 60, 60 })
        {
            await retry.CheckAttempt(1, "employee");
            for (var i = 0; i < 3; i++)
            {
                retryClock.AdvanceSeconds(30);
                await retry.CheckAttempt(1, "employee");
            }
            retryClock.AdvanceSeconds(30);
            await ExpectCooldown(() => retry.CheckAttempt(1, "employee"), minutes * 60);
            using (var refreshed = new Accounts(options))
            {
                var freshTracker = new FaceRetryTracker(refreshed, retryClock);
                if (await freshTracker.RemainingSeconds(1) != minutes * 60) throw new Exception("Cooldown did not persist.");
                await ExpectCooldown(() => freshTracker.Complete(1, "employee"), minutes * 60);
                if (await freshTracker.RemainingSeconds(2) != 0) throw new Exception("Other employee was blocked.");
            }
            retryClock.Advance(minutes);
        }
        await retry.CheckAttempt(1, "employee");
        await retry.Complete(1, "employee");
        await retry.CheckAttempt(1, "employee");
        retryClock.Advance(3);
        await retry.CheckAttempt(1, "employee"); // A gap is not a continuous attempt.
        for (var i = 0; i < 3; i++) { retryClock.AdvanceSeconds(30); await retry.CheckAttempt(1, "employee"); }
        retryClock.AdvanceSeconds(30);
        await ExpectCooldown(() => retry.CheckAttempt(1, "employee"), 120);
        Console.WriteLine("2, 5, 10 and 60 minute cooldowns, persistence, employee isolation, inactivity and success reset passed.");
        return;
    }
    if (args.Contains("--attendance-history-check"))
    {
        var today = new DateOnly(2026, 12, 23);
        var previous = today.AddDays(-1);
        string Category(string status, DateOnly day, DateOnly? joined = null) =>
            Whitehatone.Web.Models.AttendanceDayDisplay.From(new DayReport(1, day, 0, false, status, []), today, joined).Category;
        if (Category("Full day", previous) != "present" || Category("Half day", previous) != "half" ||
            Category("Short day", previous) != "incomplete" || Category("Missing checkout", previous) != "incomplete" ||
            Category("No punches", previous) != "absent" || Category("No punches", today) != "pending" ||
            Category("No punches", previous, today) != "untracked" || Category("Checked in", today) != "pending" ||
            Category("Upcoming", today.AddDays(1)) != "untracked")
            throw new Exception("Invalid attendance history status.");
        using var data = new Accounts(new DbContextOptionsBuilder<Accounts>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var history = new Attendance(data, new TestClock());
        data.Add(new EmployeeDetails { EmployeeId = 1, EnrolledUtc = new DateTime(2026,12,21,0,0,0,DateTimeKind.Utc) });
        data.Add(new FaceAudit { EmployeeId = 1, Actor = "one", Action = "Enrollment", AtUtc = new DateTime(2026,12,19,20,0,0,DateTimeKind.Utc) });
        await data.SaveChangesAsync();
        if (await history.AttendanceStartDate(1) != new DateOnly(2026,12,20))
            throw new Exception("Earliest enrollment date must survive re-enrollment and use India time.");
        data.Set<EmployeeDetails>().Single().Joined = new DateOnly(2026,12,15);
        await data.SaveChangesAsync();
        if (await history.AttendanceStartDate(1) != new DateOnly(2026,12,15))
            throw new Exception("Explicit joining date was ignored.");
        Console.WriteLine("Attendance color categories, future and pre-tracking dates, enrollment and joining date fallback passed.");
        return;
    }
    if (args.Contains("--punch-challenge-check"))
    {
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var challengeClock = new TestClock();
        var challenge = new PunchCaptureChallenge(cache, challengeClock);
        var orders = new HashSet<string>();
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var requestId = Guid.NewGuid();
            byte frameId = 1;
            string? ticket = null;
            bool sawFinalLiveness = false;
            async Task<PunchCameraResult> Frame(double yaw, EyeState eyes = EyeState.Unknown)
            {
                challengeClock.AdvanceSeconds(1);
                var value = frameId++;
                return await challenge.CheckFrame("employee", requestId, true, [255, 216, 255, value], ticket,
                    (checkLiveness, checkEyes, observe) =>
                    {
                        if (checkLiveness && ticket != null) sawFinalLiveness = true;
                        if (eyes != EyeState.Unknown && !checkEyes) throw new Exception("Eye state requested outside the blink step.");
                        observe(new CameraPose(yaw, .3, .5, .5, eyes));
                        return Task.CompletedTask;
                    });
            }
            var next = await Frame(0);
            ticket = next.Ticket;
            if (next.Ready || next.Step != 2 || ticket == null || next.TotalSteps != 5) throw new Exception("Challenge did not start.");
            var order = new List<string>();
            var submission = new PunchRequest(true, 0, 0, requestId, [255, 216, 255, 1], ticket);
            void MustReject(Action action)
            {
                try { action(); }
                catch (AttendanceError) { return; }
                throw new Exception("Invalid live challenge accepted.");
            }
            MustReject(() => challenge.Consume("employee", submission));
            while (next.Action is { } action && action != "finish")
            {
                order.Add(action);
                var oldStep = next.Step;
                if (action == "blink")
                {
                    if ((await Frame(0, EyeState.Closed)).Step != oldStep ||
                        (await Frame(0, EyeState.Open)).Step != oldStep ||
                        (await Frame(0, EyeState.Open)).Step != oldStep ||
                        (await Frame(0, EyeState.Closed)).Step != oldStep)
                        throw new Exception("Blink accepted without an open-closed-open sequence.");
                    next = await Frame(0, EyeState.Open);
                }
                else
                {
                    var yaw = action == "left" ? .16 : action == "right" ? -.16 : 0;
                    var wrongYaw = action == "straight" ? .4 : 0;
                    if ((await Frame(wrongYaw)).Step != oldStep) throw new Exception("Wrong head movement accepted.");
                    next = await Frame(yaw);
                }
                if (next.Ready || (next.Step == oldStep && next.Action != "finish")) throw new Exception("Quick gesture was not accepted.");
                if (order.Count > 4) throw new Exception("Challenge did not finish four movements.");
            }
            if (order.Count != 4 || order.Distinct().Count() != 4) throw new Exception("Challenge did not shuffle four distinct movements.");
            orders.Add(string.Join(',', order));
            var finalFrame = frameId;
            var final = await Frame(0);
            if (!final.Ready || !sawFinalLiveness) throw new Exception("Final passive liveness check did not complete.");
            var valid = submission with { FaceImage = [255, 216, 255, finalFrame] };
            MustReject(() => challenge.Consume("other", valid));
            MustReject(() => challenge.Consume("employee", submission));
            MustReject(() => challenge.Consume("employee", valid with { RequestId = Guid.NewGuid() }));
            challenge.Consume("employee", valid);
            MustReject(() => challenge.Consume("employee", valid));
        }
        if (orders.Count < 2) throw new Exception("Challenges were not randomized.");
        Console.WriteLine("Shuffled short gestures, verified blink transitions, final liveness, account and replay checks passed.");
        return;
    }
    if (args.Contains("--eye-model-check"))
    {
        using var passive = new PassiveLiveness(Path.Combine(AppContext.BaseDirectory, "FaceModels", "MiniFAS-minifasnet_v2.onnx"));
        using var model = new EyeStateDetector(Path.Combine(AppContext.BaseDirectory, "FaceModels", "ocec_s.onnx"));
        using var image = new Mat(24, 40, MatType.CV_8UC3, Scalar.All(127));
        var score = model.Score(image);
        if (!double.IsFinite(score) || score < 0 || score > 1) throw new Exception("Invalid eye-state model result.");
        Console.WriteLine("OCEC eye-state model inference passed.");
        return;
    }
    if (args is ["--stationary-enrollment-check", var portrait])
    {
        using var logger = LoggerFactory.Create(builder => builder.AddConsole());
        using var local = new LocalFaceVerifier(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), logger.CreateLogger<LocalFaceVerifier>());
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var controller = new Whitehatone.Endpoints.EnrollmentCameraController(cache, local);
        controller.ControllerContext.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "camera-test")], "test"))
        };
        var bytes = File.ReadAllBytes(portrait);
        async Task<System.Text.Json.JsonElement> Frame(string? ticket, int step)
        {
            var response = await controller.Frame(bytes, ticket, "self", step) as Microsoft.AspNetCore.Mvc.OkObjectResult;
            return System.Text.Json.JsonSerializer.SerializeToElement(response?.Value);
        }
        var initialPose = await Frame(null, 0);
        if (!initialPose.GetProperty("accepted").GetBoolean()) throw new Exception("Fixture must be centered and facing forward.");
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(850);
            var next = await Frame(initialPose.GetProperty("ticket").GetString(), 1);
            if (next.GetProperty("accepted").GetBoolean()) throw new Exception("Still portrait passed the turn step.");
        }
        Console.WriteLine("Stationary face stayed on the first turn prompt.");
        return;
    }
    if (args is ["--liveness-check", var modelPath, var livePath, var spoofPath])
    {
        using var network = new PassiveLiveness(modelPath);
        foreach (var (path, expectedLive) in new[] { (livePath, true), (spoofPath, false) })
        {
            using var frame = Cv2.ImRead(path);
            using var detector = FaceDetectorYN.Create(Path.Combine(AppContext.BaseDirectory, "FaceModels", "face_detection_yunet_2023mar.onnx"), "", frame.Size());
            using var detections = new Mat();
            detector.Detect(frame, detections);
            if (detections.Rows != 1) throw new InvalidOperationException("Expected one face in fixture.");
            var box = new Rect2d(detections.At<float>(0, 0), detections.At<float>(0, 1),
                detections.At<float>(0, 2), detections.At<float>(0, 3));
            var score = network.Score(frame, box);
            Console.WriteLine($"{Path.GetFileName(path)}: {score:F4}");
            if ((score >= 0.95) != expectedLive) throw new InvalidOperationException("Fixture rejected at the pilot threshold.");
        }
        return;
    }

    if (args is ["--face-check", var firstFile, var secondFile, var differentFile])
    {
        using var logger = Microsoft.Extensions.Logging.LoggerFactory.Create(b => b.AddConsole());
        var development = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder(
            new Microsoft.AspNetCore.Builder.WebApplicationOptions { EnvironmentName = "Development" });
        using var matcher = new LocalFaceVerifier(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), logger.CreateLogger<LocalFaceVerifier>(), development.Environment);
        var firstPhoto = File.ReadAllBytes(firstFile);
        using var auditDb = new Accounts(new DbContextOptionsBuilder<Accounts>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var attendance = new Attendance(auditDb, new TestClock(), matcher);
        auditDb.Users.AddRange(new IdentityUser { Id = "sample", NormalizedEmail = "A@EXAMPLE.ORG" },
            new IdentityUser { Id = "other", NormalizedEmail = "B@EXAMPLE.ORG" });
        await auditDb.SaveChangesAsync();
        await attendance.AddOffice(new("Audit", 20, 80, 100));
        await attendance.AddShift(new("Day", new TimeOnly(10,0), 0, 240, 480, true));
        await attendance.AddEmployee(new("a@example.org","A","Audit","Employee",1,1));
        await attendance.AddEmployee(new("b@example.org","B","Audit","Employee",1,1));
        await attendance.EnrollSelf("sample", firstPhoto, true);
        await attendance.EnrollSelf("other", File.ReadAllBytes(differentFile), true);
        auditDb.ChangeTracker.Clear();
        var employee = (await attendance.Profile("sample")).Employee;
        var reference = (await attendance.Details(employee.Id))!.ProtectedFace!;
        try { await matcher.ComparePortraits("other", reference, firstPhoto); throw new Exception("Wrong account opened template."); }
        catch (AttendanceError e) when (e.Message.Contains("cannot open")) { Console.WriteLine("Wrong account rejected."); }
        await matcher.ComparePortraits("sample", reference, firstPhoto);
        Console.WriteLine("Identical-image comparison passed.");
        await matcher.ComparePortraits("sample", reference, File.ReadAllBytes(secondFile));
        Console.WriteLine("Same-person comparison passed.");
        try
        {
            await matcher.ComparePortraits("sample", reference, File.ReadAllBytes(differentFile));
            throw new Exception("Unexpected different-person match.");
        }
        catch (FaceMismatchError) { Console.WriteLine("Different-person comparison reached the matcher and was rejected."); }
        using var blank = new OpenCvSharp.Mat(400,400,OpenCvSharp.MatType.CV_8UC3,OpenCvSharp.Scalar.Black);
        try { await matcher.ComparePortraits("sample", reference, blank.ToBytes(".jpg")); throw new Exception("Blank image accepted."); }
        catch (AttendanceError e) when (e.Message.StartsWith("No face detected")) { Console.WriteLine("Blank image rejected by detector."); }
        try { await matcher.Verify("sample", reference, firstPhoto); throw new Exception("Liveness gate skipped."); }
        catch (AttendanceError e) when (e.Message.Contains("pending liveness validation")) { Console.WriteLine("Attendance liveness gate enforced."); }
        return;
    }
    if (args.Contains("--schema"))
    {
        Console.Write(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "attendance.sql")));
        return;
    }

    // Check the relational mapping too. InMemory alone cannot catch a MySQL TIME cast.
    using (var mysql = new Accounts(new DbContextOptionsBuilder<Accounts>()
        .UseMySQL("Server=localhost;Database=unused").Options))
    {
        var converter = mysql.Model.FindEntityType(typeof(Shift))!.FindProperty(nameof(Shift.Start))!
            .GetTypeMapping().Converter;
        var start = new TimeOnly(12, 45);
        if (converter?.ConvertToProvider(start) is not TimeSpan time || time != start.ToTimeSpan() ||
            !start.Equals(converter.ConvertFromProvider(time)))
            throw new Exception("MySQL shift time conversion");
    }

    using var db = new Accounts(new DbContextOptionsBuilder<Accounts>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    var clock = new TestClock();
    var service = new Attendance(db, clock);
    db.Users.Add(new IdentityUser { Id = "one", NormalizedEmail = "ONE@EXAMPLE.COM" });
    await db.SaveChangesAsync();
    await service.AddOffice(new("Office", 20, 80, 100));
    await service.AddShift(new("Day", new TimeOnly(10,30), 10, 240, 480, true));
    await service.AddEmployee(new("one@example.com","One","IT","Dev",1,1));
    if (args.Contains("--face-only-check"))
    {
        var faceOnly = new Attendance(db, clock, new TestFaces());
        await faceOnly.EnrollSelf("one", [1], true);
        var request = new PunchRequest(true, 0, 0, Guid.NewGuid(), [1]);
        try { await faceOnly.Record("one", request); throw new Exception("GPS check was skipped in normal mode."); }
        catch (AttendanceError e) when (e.Message.Contains("Outside the assigned office radius")) { }
        try { await faceOnly.Record("one", request with { FaceImage = [2] }, faceOnlyTest: true); throw new Exception("Wrong face accepted."); }
        catch (AttendanceError e) when (e.Message == "No match") { }
        var checks = new PunchChecks();
        var recorded = await faceOnly.Record("one", request, checks, faceOnlyTest: true);
        if (recorded.Punches.Single().DistanceMeters != Attendance.FaceOnlyTestDistance || checks.Location != null || checks.Face != true)
            throw new Exception("Face-only punch did not accurately record its checks.");
        if ((await faceOnly.Record("one", request, faceOnlyTest: true)).Punches.Length != 1)
            throw new Exception("Duplicate face-only punch.");
        Console.WriteLine("Face-only punches, identity rejection, normal GPS enforcement and retry passed.");
        return;
    }
    if (args.Contains("--manual-check"))
    {
        var employee = (await service.Directory()).Employees.Single();
        var requestId = Guid.NewGuid();
        await service.RecordManual(employee.Id, true, requestId, "hr", "Witnessed arrival");
        await service.RecordManual(employee.Id, true, requestId, "hr", "Witnessed arrival");
        await Reject(() => service.RecordManual(employee.Id, true, Guid.NewGuid(), "hr", "Duplicate arrival"));
        var audit = await db.Set<ManualEntry>().Include(entry => entry.Punch).SingleAsync();
        if (audit.Punch.DistanceMeters != -1 || audit.ApprovedBy != "hr" || audit.Reason != "Witnessed arrival")
            throw new Exception("Manual attendance audit missing");
        var enrolled = new Attendance(db, clock, new TestFaces());
        await enrolled.EnrollSelf("one", [1], true);
        await enrolled.WithdrawConsent("one");
        if ((await enrolled.Profile("one")).FaceRequired || (await enrolled.Profile("one")).Today.Punches.Length != 1)
            throw new Exception("Withdrawal did not preserve attendance and delete enrollment");
        Console.WriteLine("Manual attendance, retry, audit and consent withdrawal passed.");
        return;
    }
    async Task Reject(Func<Task> call)
    {
        try { await call(); }
        catch (AttendanceError) { return; }
        throw new Exception("Expected rejection");
    }
    var automatic = new Attendance(db, clock, new TestFaces());
    async Task<DayReport> Punch(bool enter) => await automatic.Record("one",new(enter,20,80,Guid.NewGuid(), [1]));
    var original = (await service.Directory()).Employees.Single();
    await Reject(() => service.SaveEmployee(original.Id, original with { Email = "two@example.org" }));
    await Reject(() => service.SaveEmployee(original.Id, original with { JobRoleId = 987 }));
    await Reject(() => service.SaveEmployee(original.Id, original with { Revision = -1 }));
    await service.SaveRole(null, "Support");
    await Reject(() => service.SaveRole(null, " support "));
    await Reject(() => service.Profile("two"));
    await Reject(() => Punch(false));
    await Reject(() => service.Record("one",new(true,21,80,Guid.NewGuid())));
    await Reject(() => Punch(true));
    await automatic.EnrollSelf("one", [1], true);
    var first = new PunchRequest(true,20,80,Guid.NewGuid(), [1]);
    await automatic.Record("one",first);
    if ((await automatic.Record("one",first)).Punches.Length != 1) throw new Exception("Retry");
    await Reject(() => Punch(true));
    clock.Advance(240);
    if (await Punch(false) is not { Status:"Half day", Late:true }) throw new Exception("Half day");
    clock.Advance(30);
    await Punch(true);
    clock.Advance(240);
    if (await Punch(false) is not { Status:"Full day", WorkedMinutes:480 }) throw new Exception("Break");
    await Punch(true);
    clock.Advance(600);
    if ((await service.History("one",service.Today.AddDays(-1),service.Today))[0].Status != "Missing checkout")
        throw new Exception("Overnight");
    var faces = new Attendance(db, clock, new TestFaces());
    var staff = (await faces.Directory()).Employees.Single();
    var info = new EmployeeInput { Code = "A-01", Mobile = "1234567890" };
    await Reject(() => faces.SaveEmployee(staff.Id, staff, info, [1], "admin"));
    db.ChangeTracker.Clear();
    info.Consent = true;
    await faces.SaveEmployee(staff.Id, staff, info);
    await Reject(() => faces.EnrollSelf("one", [1], true));
    db.ChangeTracker.Clear();
    if (!(await faces.Profile("one")).FaceRequired || (await faces.Details(staff.Id))?.Code != "A-01")
        throw new Exception("Face enrollment");
    var punch = new PunchRequest(true, 20, 80, Guid.NewGuid());
    await Reject(() => faces.Record("one", punch));
    await Reject(() => faces.Record("one", punch with { FaceImage = [2] }));
    await Reject(() => service.Record("one", punch with { FaceImage = [1] }));
    await faces.Record("one", punch with { FaceImage = [1] });
    await Reject(() => faces.Record("one", punch with { CheckIn = false, RequestId = Guid.NewGuid() }));
    staff = (await faces.Directory()).Employees.Single();
    await faces.ResetEnrollment(staff.Id, "admin", "Approved test reset", staff.Revision);
    if ((await faces.Profile("one")).FaceRequired) throw new Exception("Face removal");
    await HttpChecks.Run();
    Console.WriteLine("Attendance checks passed.");

}

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = new(2026,12,21,5,11,0,TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(int minutes) => now = now.AddMinutes(minutes);
    public void AdvanceSeconds(int seconds) => now = now.AddSeconds(seconds);
}

sealed class TestFaces : ILocalFaceVerifier
{
    public bool Enabled => true;
    public Task<byte[]> Enroll(string account, byte[] image) => Task.FromResult(image);
    public Task Verify(string account, byte[] reference, byte[]? image) =>
        image != null && reference.SequenceEqual(image) ? Task.CompletedTask : throw new AttendanceError("No match");
}
