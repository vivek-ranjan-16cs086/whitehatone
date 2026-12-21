using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

using var mysql = new Accounts(new DbContextOptionsBuilder<Accounts>()
    .UseMySQL("Server=localhost;Database=test").Options);
var sql = mysql.Database.GenerateCreateScript();
if (args.Contains("--schema"))
{
    foreach (var statement in sql.Split(';').Where(s => s.Contains("hr_")))
        Console.WriteLine(statement.Trim() + ";");
    return;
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
await HttpChecks.Run();
Console.WriteLine("Attendance checks passed.");

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = new(2026,12,21,5,11,0,TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(int minutes) => now = now.AddMinutes(minutes);
}
