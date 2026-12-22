using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

if (args is ["--face-check", var firstFile, var secondFile, var differentFile])
{
    using var logger = Microsoft.Extensions.Logging.LoggerFactory.Create(b => b.AddConsole());
    using var matcher = new LocalFaceVerifier(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
        new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), logger.CreateLogger<LocalFaceVerifier>());
    var reference = await matcher.Enroll("sample", File.ReadAllBytes(firstFile));
    await matcher.Verify("sample", reference, File.ReadAllBytes(secondFile));
    Console.WriteLine("Same-person comparison passed.");
    await Reject(() => matcher.Verify("sample", reference, File.ReadAllBytes(differentFile)));
    using var blank = new OpenCvSharp.Mat(400,400,OpenCvSharp.MatType.CV_8UC3,OpenCvSharp.Scalar.Black);
    await Reject(() => matcher.Verify("sample", reference, blank.ToBytes(".jpg")));
    Console.WriteLine("Different-person and no-face rejection passed.");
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
async Task Reject(Func<Task> call)
{
    try { await call(); }
    catch (AttendanceError) { return; }
    throw new Exception("Expected rejection");
}
async Task<DayReport> Punch(bool enter) => await service.Record("one",new(enter,20,80,Guid.NewGuid()));
var original = (await service.Directory()).Employees.Single();
await Reject(() => service.SaveEmployee(original.Id, original with { Email = "two@example.org" }));
await Reject(() => service.SaveEmployee(original.Id, original with { JobRoleId = 987 }));
await Reject(() => service.SaveEmployee(original.Id, original with { Revision = -1 }));
await service.SaveRole(null, "Support");
await Reject(() => service.SaveRole(null, " support "));
await Reject(() => service.Profile("two"));
await Reject(() => Punch(false));
await Reject(() => service.Record("one",new(true,21,80,Guid.NewGuid())));
var first = new PunchRequest(true,20,80,Guid.NewGuid());
await service.Record("one",first);
if ((await service.Record("one",first)).Punches.Length != 1) throw new Exception("Retry");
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
await faces.SaveEmployee(staff.Id, staff, info, [1], "admin");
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
await faces.SaveEmployee(staff.Id, staff, new EmployeeInput { RemoveFace = true });
if ((await faces.Profile("one")).FaceRequired) throw new Exception("Face removal");
await HttpChecks.Run();
Console.WriteLine("Attendance checks passed.");

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = new(2026,12,21,5,11,0,TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(int minutes) => now = now.AddMinutes(minutes);
}

sealed class TestFaces : IFaceVerifier
{
    public bool Enabled => true;
    public Task<byte[]> Enroll(string account, byte[] image) => Task.FromResult(image);
    public Task Verify(string account, byte[] reference, byte[]? image) =>
        image != null && reference.SequenceEqual(image) ? Task.CompletedTask : throw new AttendanceError("No match");
}
