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
    if (args.Contains("--access-checks")) { await AccessChecks.Run(); return; }
    if (args.Contains("--http-checks")) { await HttpChecks.Run(); return; }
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
        if (Whitehatone.Web.Models.AttendanceDayDisplay.From(new DayReport(1, new(2026,1,4), 0, false, "Weekly off", []), new(2026,2,1), new(2026,1,10)).Category != "untracked" ||
            Whitehatone.Web.Models.AttendanceDayDisplay.From(new DayReport(1, new(2026,1,11), 0, false, "Weekly off", []), new(2026,2,1), new(2026,1,10)).Category != "leave")
            throw new Exception("Days off count from the joining date.");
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
            bool rejectFinalLiveness = false;
            var neutralYaw = attempt % 2 == 0 ? .10 : -.10;
            async Task<PunchCameraResult> Frame(double yaw)
            {
                challengeClock.AdvanceSeconds(1);
                var value = frameId++;
                return await challenge.CheckFrame("employee", requestId, true, [255, 216, 255, value], ticket,
                    (checkLiveness, observe) =>
                    {
                        observe(new CameraPose(yaw, .3, .5, .5, .2));
                        if (checkLiveness)
                        {
                            // An inconclusive passive check starts the head-turn challenge.
                            if (ticket == null) throw new FaceLivenessError();
                            if (rejectFinalLiveness) throw new FaceLivenessError();
                            sawFinalLiveness = true;
                        }
                        return Task.CompletedTask;
                    });
            }
            var next = await Frame(neutralYaw);
            ticket = next.Ticket;
            if (next.Ready || next.Step != 1 || ticket == null || next.TotalSteps != 2 || next.Action is not ("left" or "right"))
                throw new Exception("Challenge did not select a head turn and return.");
            var direction = next.Action;
            var submission = new PunchRequest(true, 0, 0, requestId, [255, 216, 255, 1], ticket);
            void MustReject(Action action)
            {
                try { action(); }
                catch (AttendanceError) { return; }
                throw new Exception("Invalid live challenge accepted.");
            }
            MustReject(() => challenge.Consume("employee", submission));
            if ((await Frame(neutralYaw)).Step != 1) throw new Exception("Stationary face accepted as a turn.");
            var turnYaw = neutralYaw + (direction == "left" ? .09 : -.09);
            var turn = await Frame(turnYaw);
            if (turn.Ready || turn.Step != 2 || turn.Action != "straight" || sawFinalLiveness) throw new Exception("Expected a short turn and frontal return.");
            if ((await Frame(turnYaw)).Ready) throw new Exception("Stationary face accepted as a return.");
            orders.Add(direction);
            MustReject(() => challenge.Consume("employee", submission));
            rejectFinalLiveness = true;
            var rejected = await Frame(neutralYaw);
            if (rejected.Ready || rejected.Step != 2 || rejected.Liveness != false) throw new Exception("Failed anti-spoofing check advanced the challenge.");
            MustReject(() => challenge.Consume("employee", submission));
            rejectFinalLiveness = false;
            var finalFrame = frameId;
            var final = await Frame(neutralYaw);
            if (!final.Ready || !sawFinalLiveness || final.TotalSteps != 2) throw new Exception("Final passive liveness retry did not complete.");
            if (final.HeadTop != .2 || rejected.HeadTop != null) throw new Exception("The scan needs the top of the head.");
            var valid = submission with { FaceImage = [255, 216, 255, finalFrame] };
            MustReject(() => challenge.Consume("other", valid));
            MustReject(() => challenge.Consume("employee", submission));
            MustReject(() => challenge.Consume("employee", valid with { RequestId = Guid.NewGuid() }));
            // The scan on the photo gives the server these two seconds.
            MustReject(() => challenge.Consume("employee", valid));
            challengeClock.AdvanceSeconds(2);
            challenge.Consume("employee", valid);
            MustReject(() => challenge.Consume("employee", valid));
        }
        if (orders.Count < 2) throw new Exception("Challenges were not randomized.");
        Console.WriteLine("Random short turn, frontal return, final liveness retry, account and replay checks passed.");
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
        await attendance.AddShift(new("Day", new TimeOnly(10,0), 0, 240, 480, true) { ClockInFrom = new(0, 0), ClockInUntil = new(23, 59) });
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
        Console.Write(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "WhitehatOne.complete.sql")));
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
    await service.AddShift(new("Day", new TimeOnly(10,30), 10, 240, 480, true) { ClockInFrom = new(0, 0), ClockInUntil = new(23, 59) });
    await service.AddEmployee(new("one@example.com","One","IT","Dev",1,1));
    if (args.Contains("--face-only-check"))
    {
        var faceOnly = new Attendance(db, clock, new TestFaces());
        await faceOnly.EnrollSelf("one", [1], true);
        var request = new PunchRequest(true, 0, 0, Guid.NewGuid(), [1]);
        var away = await faceOnly.Record("one", request with { RequestId = Guid.NewGuid() });
        if (away is not { Status: "Waiting for approval", Punches: [{ Approval: "Pending" } outside] } || !outside.ApprovalReason!.Contains("Outside the assigned office radius"))
            throw new Exception("GPS check was skipped in normal mode.");
        await faceOnly.DecidePunch((await db.Set<PunchReview>().SingleAsync()).Id, "Rejected", "hr");
        try { await faceOnly.Record("one", request with { FaceImage = [2] }, faceOnlyTest: true); throw new Exception("Wrong face accepted."); }
        catch (AttendanceError e) when (e.Message == "No match") { }
        var recorded = await faceOnly.Record("one", request, faceOnlyTest: true);
        if (recorded.Punches.Single().DistanceMeters != Attendance.FaceOnlyTestDistance || recorded.Punches.Single().Approval != null)
            throw new Exception("Face-only punch did not accurately record its checks.");
        if ((await faceOnly.Record("one", request, faceOnlyTest: true)).Punches.Length != 1)
            throw new Exception("Duplicate face-only punch.");
        Console.WriteLine("Face-only punches, identity rejection, normal GPS enforcement and retry passed.");
        return;
    }
    if (args.Contains("--clock-in-check"))
    {
        // The test clock starts at 10:41 IST.
        var member = (await service.Directory()).Employees.Single();
        var enrolled = new Attendance(db, clock, new TestFaces());
        await enrolled.EnrollSelf("one", [1], true);
        async Task Window(string from, string until)
        {
            db.ChangeTracker.Clear();
            var shift = await db.Set<Shift>().AsNoTracking().SingleAsync();
            db.Update(shift with { ClockInFrom = TimeOnly.Parse(from), ClockInUntil = TimeOnly.Parse(until) });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        // Outside its time a clock-in is recorded, but waits for HR. A rejected one leaves the day empty.
        async Task Waits(string text)
        {
            try { await enrolled.CheckPunchTime("one", Guid.NewGuid(), true); throw new Exception("Clock-in was accepted outside its time."); }
            catch (AttendanceError e) when (e.Message.Contains(text)) { }
            if ((await enrolled.Profile("one")).ClockInNotice?.Contains(text) != true) throw new Exception("The employee is not told about the clock-in time.");
            var report = await enrolled.Record("one", new(true, 20, 80, Guid.NewGuid(), [1]));
            if (report is not { Status: "Waiting for approval", Punches: [{ Approval: "Pending" } waiting] } || waiting.ApprovalReason?.Contains(text) != true)
                throw new Exception("A clock-in outside its time does not wait for HR.");
            await enrolled.DecidePunch((await db.Set<PunchReview>().SingleAsync(r => r.Status == "Pending")).Id, "Rejected", "hr");
            if ((await enrolled.Profile("one")).Today.Punches.Length != 0) throw new Exception("A rejected clock-in still counts.");
        }
        // Without clock-in times a shift opens at its start and closes 30 minutes later.
        async Task Starts(string start)
        {
            db.ChangeTracker.Clear();
            var id = (await db.Set<Shift>().AsNoTracking().SingleAsync()).Id;
            db.Update(new Shift("Day", TimeOnly.Parse(start), 10, 240, 480, true) { Id = id });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        await Starts("10:42"); await Waits("opens at 10:42 AM");
        await Starts("10:10"); await Waits("closed at 10:40 AM");
        foreach (var start in new[] { "10:11", "10:41" })
        {
            await Starts(start);
            await enrolled.CheckPunchTime("one", Guid.NewGuid(), true);
        }
        var late = new Shift("Night", new TimeOnly(23, 45), 0, 1, 2, true);
        if (late.ClockInUntil != new TimeOnly(23, 59) || !late.ValidClockIn) throw new Exception("A late shift has no clock-in time.");
        await Reject(() => service.AddShift(new("Outside", new TimeOnly(9, 0), 0, 1, 2, true) { ClockInFrom = new(9, 30), ClockInUntil = new(10, 0) }));
        await Window("10:45", "11:00"); await Waits("opens at 10:45 AM");
        await Window("09:30", "10:40"); await Waits("closed at 10:40 AM");
        // HR enters the actual arrival, but never the future or a time before the previous entry.
        await Reject(() => service.RecordManual(member.Id, true, Guid.NewGuid(), "hr", "Missed", new TimeOnly(10, 42)));
        await service.RecordManual(member.Id, true, Guid.NewGuid(), "hr", "Missed", new TimeOnly(10, 5));
        await Reject(() => service.RecordManual(member.Id, false, Guid.NewGuid(), "hr", "Left", new TimeOnly(10, 0)));
        var entry = (await db.Set<ManualEntry>().Include(m => m.Punch).SingleAsync()).Punch;
        if (entry.At.ToUniversalTime() != new DateTimeOffset(2026, 12, 21, 4, 35, 0, TimeSpan.Zero)) throw new Exception("The entered time was not stored.");
        // Clock-out and the next session are not limited.
        await enrolled.Record("one", new(false, 20, 80, Guid.NewGuid(), [1]));
        clock.Advance(5);
        await enrolled.Record("one", new(true, 20, 80, Guid.NewGuid(), [1]));
        Console.WriteLine("Clock-in time, HR entries with the actual time, clock-out and later sessions passed.");
        return;
    }
    if (args.Contains("--punch-review-check"))
    {
        var enrolled = new Attendance(db, clock, new TestFaces());
        await enrolled.EnrollSelf("one", [1], true);
        Task<DayReport> Add(bool enter, double latitude = 20) => enrolled.Record("one", new(enter, latitude, 80, Guid.NewGuid(), [1]));
        async Task Decide(string decision) => await enrolled.DecidePunch((await db.Set<PunchReview>().SingleAsync(r => r.Status == "Pending")).Id, decision, "hr");
        async Task<int> Paid() => PunchReviews.Counted(await db.Set<Punch>().OrderBy(p => p.Id).ToListAsync(), await PunchReviews.Load(db, enrolled.Today, enrolled.Today), approvedOnly: true).Length;
        void Expect(bool valid, string message) { if (!valid) throw new Exception(message); }

        await Reject(() => enrolled.Record("one", new(true, 21, 80, Guid.NewGuid(), [2])));
        Expect(!await db.Set<Punch>().AnyAsync() && !await db.Set<PunchReview>().AnyAsync(), "A wrong face reached HR.");
        await Reject(() => Add(false, 21));
        var retried = new PunchRequest(true, 21, 80, Guid.NewGuid(), [1]);
        await enrolled.Record("one", retried);
        Expect((await enrolled.Record("one", retried)).Punches.Length == 1 && await db.Set<PunchReview>().CountAsync() == 1, "A retry was recorded twice.");
        Expect(await Paid() == 0, "A waiting punch counts for the salary.");
        await Reject(() => enrolled.DecidePunch(1, "Approved", "one"));
        await Reject(() => enrolled.DecidePunch(1, "Maybe", "hr"));
        clock.Advance(60);
        // The clock-out matches, so only the clock-in waits. Without it, the clock-out does not count either.
        Expect(await Add(false) is { Status: "Waiting for approval", WorkedMinutes: 60, Punches: [_, { Approval: null }] }, "Clock-out after a waiting clock-in.");
        Expect(await Paid() == 0, "A clock-out without an approved clock-in counts.");
        await Decide("Approved");
        await Reject(() => enrolled.DecidePunch(1, "Rejected", "hr"));
        Expect((await enrolled.Profile("one")).Today is { Status: "Short day", Punches: [{ Approval: "Approved" }, _] } && await Paid() == 2, "Approval.");
        await Add(true);
        clock.Advance(30);
        var refused = new PunchRequest(false, 21, 80, Guid.NewGuid(), [1]);
        await enrolled.Record("one", refused);
        await Decide("Rejected");
        Expect((await enrolled.Profile("one")).Today is { Status: "Checked in", Punches.Length: 3 }, "A rejected clock-out leaves the session open.");
        await Reject(() => enrolled.Record("one", refused));
        Expect((await Add(false)).Punches.Length == 4, "Clock-out after a rejected one.");
        Console.WriteLine("HR approval of punches: waiting, approved, rejected, own entry, retry and salary passed.");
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
    var info = new EmployeeInput { Mobile = "1234567890" };
    await Reject(() => faces.SaveEmployee(staff.Id, staff, info, [1], "admin"));
    db.ChangeTracker.Clear();
    info.Consent = true;
    await faces.SaveEmployee(staff.Id, staff, info);
    await Reject(() => faces.EnrollSelf("one", [1], true));
    db.ChangeTracker.Clear();
    if (!(await faces.Profile("one")).FaceRequired || (await faces.Details(staff.Id))?.Code != "EMP-00001")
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
