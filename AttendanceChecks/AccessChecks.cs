using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;

internal static class AccessChecks
{
    public static async Task Run()
    {
        var options = new DbContextOptionsBuilder<Accounts>();
        // The optional relational run owns a fresh, uniquely named local test database.
        var port = Environment.GetEnvironmentVariable("WHITEHAT_ACCESS_TEST_PORT");
        if(port is null) options.UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning));
        else options.UseMySQL($"Server=127.0.0.1;Port={int.Parse(port)};Database=access_checks_{Guid.NewGuid():N};User ID=root;SslMode=Disabled");
        using var db = new Accounts(options.Options);
        if(port != null) await db.Database.EnsureCreatedAsync();
        try { await Verify(db); }
        finally { if(port != null) await db.Database.EnsureDeletedAsync(); }
    }

    // The date filter of the server-side lists uses Indian calendar days over UTC times.
    private static async Task ListDates(Accounts db, AccessPolicy policy, AccessChanges changes)
    {
        db.ChangeTracker.Clear();
        var context=new Microsoft.AspNetCore.Mvc.ControllerContext{HttpContext=new Microsoft.AspNetCore.Http.DefaultHttpContext{User=new(new System.Security.Claims.ClaimsIdentity(
            [new("sub","root"),new(System.Security.Claims.ClaimTypes.NameIdentifier,"root"),new(System.Security.Claims.ClaimTypes.Role,"SuperAdmin")],"Test"))}};
        static int Rows(Microsoft.AspNetCore.Mvc.IActionResult reply,string field="recordsFiltered")=>System.Text.Json.JsonSerializer.SerializeToElement(((Microsoft.AspNetCore.Mvc.JsonResult)reply).Value).GetProperty(field).GetInt32();
        static void Require(int actual,int expected,string message) { if(actual!=expected) throw new Exception($"List dates: {message}: {actual}"); }
        var day=new DateOnly(2026,3,10);
        // 18:29 and 18:30 UTC are the last minute of 10 March and the first of 11 March in India.
        foreach(var (name,at) in new[]{("Before",new DateTime(2026,3,9,18,29,0)),("Start",new DateTime(2026,3,9,18,30,0)),("End",new DateTime(2026,3,10,18,29,0)),("After",new DateTime(2026,3,10,18,30,0))})
        {
            db.Add(new AccessRecord{Page="grades",Name=name,Code="LD-"+name,Company="Dates",CreatedAt=at,UpdatedAt=at});
            db.Add(new OrganizationCatalog{Kind="departments",Name=name,Code="LD-"+name,CreatedUtc=new(at,TimeSpan.Zero),UpdatedUtc=new(at,TimeSpan.Zero)});
        }
        db.Add(new Employee("dated@example.test","Dated employee","Dates","Staff",1,1){Id=890,UserId="dated"});
        db.Add(new EmployeeDetails{EmployeeId=890,Joined=day});
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var access=new Whitehatone.Web.Controllers.AccessController(db,policy,changes){ControllerContext=context};
        Require(Rows(await access.List("grades",sort:"createdAt",date:day)),2,"access records");
        var csv=System.Text.Encoding.UTF8.GetString(((Microsoft.AspNetCore.Mvc.FileContentResult)await access.Output("grades","csv",null,"name,createdAt",false,day)).FileContents);
        if(!csv.Contains("10 Mar 2026, 23:59") || csv.Contains("After")) throw new Exception("List dates: export "+csv);
        var organisation=new Whitehatone.Web.Controllers.OrganizationController(db,TimeProvider.System){ControllerContext=context};
        Require(Rows(await organisation.Data("departments",sort:"createdUtc",date:day)),2,"organisation lists");
        var staff=new Whitehatone.Web.Controllers.StaffController(null!,db,null!,policy){ControllerContext=context};
        Require(Rows(await staff.EmployeeData(sort:"joined",descending:true,date:day)),1,"employees");
        await db.Set<EmployeeDetails>().Where(d=>d.EmployeeId==890).ToListAsync().ContinueWith(t=>db.RemoveRange(t.Result));
        db.Remove(await db.Set<Employee>().SingleAsync(e=>e.Id==890));
        await db.SaveChangesAsync();
    }

    // The module list decides which rows the permission screen offers and whether their ticks count.
    private static async Task ModuleList(Accounts db, AccessPolicy policy, AccessChanges changes)
    {
        static void Require(bool valid,string message) { if(!valid) throw new Exception("Module list: "+message); }
        async Task Reject<T>(Func<Task> change) where T:Exception
        {
            try { await change(); }
            catch(T) { db.ChangeTracker.Clear(); return; }
            throw new Exception("Module list: expected "+typeof(T).Name);
        }
        db.ChangeTracker.Clear();
        await changes.RegisterModules("u3");
        Require(!await db.Set<AccessRecord>().AnyAsync(r=>r.Page=="modules"),"only an administrator registers modules");
        var role=await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="roles" && r.Code=="CLERK");
        async Task<RoleAccess> Load() => await changes.RoleAccess("root",role.Id) ?? throw new Exception("Missing role.");
        async Task Save(params string[] cells) => await changes.SaveRoleAccess("root",role.Id,new((await Load()).Version,cells));
        await changes.SaveEmployeeRole("root",3,new(role.Id,[]));
        await Save("payroll/View","salary-records/View");
        await changes.RegisterModules("root");await changes.RegisterModules("root");
        Require(await db.Set<AccessRecord>().CountAsync(r=>r.Page=="modules")==PermissionCatalog.Modules.Length,"registered once");
        Require((await policy.ModuleGrants("u3")).SetEquals(["payroll/View"]),"registering changes nobody's access");
        async Task<AccessRecord> Row(string key){db.ChangeTracker.Clear();return await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="modules" && r.Code==key);}
        async Task Change(string operation,string key,Action<AccessRecord> edit){var row=await Row(key);edit(row);await changes.Apply("root","modules",operation,row.Id,row);db.ChangeTracker.Clear();}

        await Change("save","payroll",r=>{r.Name="Pay desk";r.Code="roles";});
        Require((await policy.Modules()).Single(m=>m.Key=="payroll").Title=="Pay desk","renaming keeps the key");
        foreach(var (off,on) in new[]{("archive","restore"),("status","status")})
        {
            await Change(off,"payroll",r=>r.Active=off!="status");
            Require((await policy.ModuleGrants("u3")).Count==0 && (await policy.Modules()).All(m=>m.Key!="payroll"),off+" stops the ticks");
            await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Save("payroll/View"));
            await Save("salary-records/View","salary-records/Edit");
            await Change(on,"payroll",r=>r.Active=true);
            Require((await policy.ModuleGrants("u3")).SetEquals(["payroll/View"]),on+" brings the ticks back");
        }
        await Change("archive","salary-records",_=>{});
        Require(!await policy.HasGrant("u3","salary-records","View") && !(await policy.VisiblePages("u3")).Contains("salary-records"),"scoped modules stop too");

        var added=await changes.Apply("root","modules","save",0,new AccessRecord{Name="Visitor Desk",Code="roles"});
        Require(added is {Code:"visitor-desk",Category:"Other"},"key comes from the name");
        await Save("payroll/View","visitor-desk/Create");
        Require((await policy.ModuleGrants("u3")).SetEquals(["payroll/View","visitor-desk/View","visitor-desk/Create"]),"an added module can be ticked");
        foreach(var name in new[]{"Roles","role permissions","Visitor desk","Payroll","---",""})
            await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","modules","save",0,new AccessRecord{Name=name}));
        await Reject<AccessDenied>(()=>changes.Apply("u3","modules","save",0,new AccessRecord{Name="Sneaky"}));
        await Change("archive","visitor-desk",_=>{});
        Require((await policy.ModuleGrants("u3")).SetEquals(["payroll/View"]),"deleting an added module");
        await changes.SaveEmployeeRole("root",3,new(null,[role.Id]));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }

    // Fixed figures on a fixed Friday: 11:00 in India, two hours into the 09:00 shift.
    private static async Task Dashboard(Accounts db, AccessPolicy policy)
    {
        static void Require(bool valid,string message) { if(!valid) throw new Exception("Dashboard: "+message); }
        db.ChangeTracker.Clear();
        var zone=TimeSpan.FromMinutes(330);
        var now=new DateTimeOffset(2026,6,12,11,0,0,zone);
        var today=new DateOnly(2026,6,12);
        var clock=new FixedClock(now.ToUniversalTime());
        for(var i=1;i<=6;i++) db.Add(new Employee($"d{i}@example.test",$"Dash {i}",i<=4?"Dash team":"Dash other","Staff",1,1){Id=900+i,UserId=$"d{i}"});
        foreach(var type in new[]{"whitehatone:removed-employee","whitehatone:inactive-employee"}) db.Add(new IdentityUserClaim<string>{UserId="d5",ClaimType=type,ClaimValue="root"});
        db.Add(new IdentityUserClaim<string>{UserId="d6",ClaimType="whitehatone:removed-employee",ClaimValue="root"});
        if(!db.Users.Any(u=>u.Id=="d5")) db.AddRange(new IdentityUser("d5"){Id="d5"},new IdentityUser("d6"){Id="d6"});
        await db.SaveChangesAsync();
        for(var i=1;i<=6;i++) db.Add(new EmployeeDetails{EmployeeId=900+i,Joined=i==4?today.AddDays(-1):new DateOnly(2024,6,20),BirthDate=i==1?new DateOnly(1996,6,12):null,ProtectedFace=[1]});
        for(var i=1;i<=6;i++) db.Add(new EmployeeCompany{EmployeeId=900+i,Company="Dash Co"});
        DateTimeOffset At(DateOnly day,int hour,int minute)=>new(day.ToDateTime(new TimeOnly(hour,minute)),zone);
        void In(int id,DateOnly day,int hour,int minute,bool entry=true)=>db.Add(new Punch(id,day,entry,At(day,hour,minute),5,Guid.NewGuid(),1,1){Photo=[1,2]});
        In(901,today,9,0);await db.SaveChangesAsync();
        In(902,today,9,30);await db.SaveChangesAsync();In(902,today,10,15,false);
        In(901,today.AddDays(-2),9,5);await db.SaveChangesAsync();In(901,today.AddDays(-2),18,0,false);
        var type1=new LeaveType{Company="Dash Co",Code="D",Name="Dash leave"};db.Add(type1);await db.SaveChangesAsync();
        LeaveApplication Leave(int id,DateOnly from,DateOnly to,string status,decimal days)
        { var a=new LeaveApplication{EmployeeId=id,LeaveTypeId=type1.Id,StartDate=from,EndDate=to,Status=status,RequestedDays=days,SubmittedUtc=now};db.Add(a);return a; }
        Leave(903,today,today,"Approved",1);
        var first=Leave(901,today.AddDays(5),today.AddDays(6),"Pending",2);var second=Leave(902,today.AddDays(5),today.AddDays(5),"Pending",1);
        db.Add(new LeaveLedger{EmployeeId=901,LeaveTypeId=type1.Id,EntryDate=today,EntryType="Credit",Days=5,BalanceAfter=5,ReferenceType="Test",Actor="root",CreatedUtc=now});
        db.AddRange(new Holiday{Company="Dash Co",Name="Past holiday",HolidayDate=today.AddDays(-3)},new Holiday{Company="Dash Co",Name="Next holiday",HolidayDate=today.AddDays(3)});
        var punch=await db.Set<Punch>().FirstAsync(p=>p.EmployeeId==902);
        db.Add(new AttendanceCorrection{PunchId=punch.Id,OriginalAt=punch.At,CorrectedAt=punch.At,Reason="Test",RequestedBy="d2",RequestedUtc=now});
        db.Add(new AttendanceRequest{EmployeeId=904,Type="MissedPunch",RequestDate=today,Reason="Test",SubmittedBy="d4",SubmittedUtc=now});
        await db.SaveChangesAsync();db.ChangeTracker.Clear();

        var service=new DashboardService(db,policy,clock);
        var access=new DashboardAccess("d1",true,true,true,true,true);
        var result=await service.Load(access,"Dash Co",null,true);
        Require(result.Headcount is {Total:5,Active:4,Inactive:1},"headcount "+result.Headcount);
        Require(result.Today is {Present:2,Late:1,OnLeave:1,Absent:1,ClockedIn:1,NotDue:0},"today "+result.Today);
        Require(result.Today!.People.Single(p=>p.Id==901).WorkedMinutes==120 && result.Today.People.Single(p=>p.Id==902).WorkedMinutes==45,"working hours");
        DashboardTrendDay Day(int back)=>result.Trend!.Single(d=>d.Day==today.AddDays(-back));
        Require(Day(0) is {OnTime:1,Late:1,OnLeave:1,Absent:1},"trend today "+Day(0));
        Require(Day(2) is {OnTime:1,Late:0,Absent:2},"employees who had not joined are not absent "+Day(2));
        Require(Day(1) is {Recorded:false,Absent:0} && Day(3) is {Holiday:"Past holiday",Absent:0},"days off");
        Require(result.Departments is [{Name:"Dash team",Total:4,Present:2}],"departments");
        Require(result.Approvals.Length==4 && result.ApprovalTotal==4 && result.Approvals.Single(a=>a.Kind=="leave" && a.Id==first.Id) is {CanDecide:false},"approvals");
        Require(result.Upcoming.Select(e=>e.Kind).SequenceEqual(["birthday","holiday","anniversary","anniversary","anniversary"]) && result.Upcoming[2].Detail=="2 years with the company","upcoming");
        Require(result.Activity.Length>0 && result.Activity.All(a=>a.Employee.StartsWith("Dash")),"activity scope");
        var other=await service.Load(access,"Dash Co","Dash other",false);
        Require(other is {Headcount:{Total:1,Active:0},Trend:null,ApprovalTotal:0} && other.Filters.Departments.Length==2,"department filter");
        var limited=await service.Load(new("d1",false,false,true,false,false),null,null,true);
        Require(limited is {Headcount:null,Today:null,Trend:null,Departments:null} && limited.Approvals.All(a=>a.Kind=="leave" && !a.CanDecide) && limited.Activity.All(a=>a.Kind=="leave") && limited.Upcoming.All(e=>e.Kind=="holiday"),"role visibility");
        var early=await new DashboardService(db,policy,new FixedClock(new DateTimeOffset(2026,6,15,8,0,0,zone).ToUniversalTime())).Load(access,"Dash Co",null,false);
        Require(early.Today is {Absent:0,Holiday:4},"holiday today");
        early=await new DashboardService(db,policy,new FixedClock(new DateTimeOffset(2026,6,16,8,0,0,zone).ToUniversalTime())).Load(access,"Dash Co",null,false);
        Require(early.Today is {Absent:0,NotDue:4},"nobody is absent before the shift starts");
        Require(DashboardService.Next(new(2000,2,29),new(2027,1,1))==new DateOnly(2027,2,28),"leap day");

        var leave=new LeaveService(db,clock);
        async Task Refused(Func<Task> run) { try { await run(); } catch(AttendanceError) { db.ChangeTracker.Clear(); return; } throw new Exception("Dashboard: expected a refused decision"); }
        async Task<string> Status(long id)=>await db.Set<LeaveApplication>().AsNoTracking().Where(a=>a.Id==id).Select(a=>a.Status).SingleAsync();
        await Refused(()=>leave.ApproveApplication(first.Id,"d1"));
        await leave.ApproveApplication(first.Id,"d2");
        await Refused(()=>leave.RejectApplication(first.Id,"d2"));
        await Refused(()=>leave.ApproveApplication(second.Id,"d1"));
        Require(await Status(second.Id)=="Pending","an insufficient balance still blocks approval");
        db.Add(new LeaveApproval{ApplicationId=second.Id,Level=1,ApproverId="d3"});await db.SaveChangesAsync();
        await Refused(()=>leave.RejectApplication(second.Id,"d1"));
        await leave.RejectApplication(second.Id,"d3");
        Require(await Status(first.Id)=="Approved" && await Status(second.Id)=="Rejected" && await leave.Balance(901,type1.Id)==3,"leave decisions");
    }

    // The tick screen: one role, one save, no side effects on what was not changed.
    private static async Task RoleScreen(Accounts db, AccessPolicy policy, AccessChanges changes)
    {
        static void Require(bool valid,string message) { if(!valid) throw new Exception("Role screen: "+message); }
        async Task Reject<T>(Func<Task> change) where T:Exception
        {
            try { await change(); }
            catch(T) { db.ChangeTracker.Clear(); return; }
            throw new Exception("Role screen: expected "+typeof(T).Name);
        }
        db.ChangeTracker.Clear();
        var role=await changes.Apply("root","roles","save",0,new AccessRecord{Name="Clerk",Code="CLERK"});
        async Task<RoleAccess> Load() => await changes.RoleAccess("root",role.Id) ?? throw new Exception("Missing role.");
        async Task<RoleAccess> Save(params string[] cells) => await changes.SaveRoleAccess("root",role.Id,new((await Load()).Version,cells));
        var empty=await Load();
        Require(empty.Cells.Length==0 && !empty.Locked,"a new role starts without ticks");
        var saved=await Save("payroll/Edit","documents/Delete","documents/View");
        Require(saved.Cells.Order().SequenceEqual(new[]{"documents/Delete","documents/View","payroll/Edit","payroll/View"}),"Edit brings View");
        await Reject<AccessConflict>(()=>changes.SaveRoleAccess("root",role.Id,new(empty.Version,[])));
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Save("roles/Edit"));
        await Reject<AccessDenied>(()=>changes.SaveRoleAccess("u3",role.Id,new(saved.Version,["payroll/View"])));
        await Reject<AccessDenied>(()=>changes.RoleAccess("u3",role.Id));
        var system=await db.Set<AccessRecord>().SingleAsync(r=>r.Page=="roles" && r.Code=="SUPERADMIN");
        var locked=await changes.RoleAccess("root",system.Id);
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.SaveRoleAccess("root",system.Id,new(locked!.Version,[])));
        Require(locked!.Locked,"the system role is locked");

        await changes.SaveEmployeeRole("root",3,new(role.Id,[]));
        Require((await policy.ModuleGrants("u3")).SetEquals(["payroll/View","payroll/Edit"]) && await policy.HasGrant("u3","documents","Restore"),"ticks reach the employee");
        await Reject<AccessConflict>(()=>changes.SaveEmployeeRole("root",3,new(null,[])));
        await Reject<AccessDenied>(()=>changes.SaveEmployeeRole("u3",3,new(null,[role.Id])));

        // A narrower scope set in the individual editor survives an unrelated save and is used for new ticks of that module.
        foreach(var row in await db.Set<AccessRecord>().Where(r=>r.Page=="role-permissions" && r.RoleId==role.Id && r.Name.Contains("documents")).ToListAsync()) row.Scope="Department";
        await db.SaveChangesAsync();
        await Save("documents/View","documents/Delete","documents/Edit");
        db.ChangeTracker.Clear();
        var scopes=await policy.Live.Where(r=>r.Page=="role-permissions" && r.RoleId==role.Id).Select(r=>r.Scope).Distinct().ToArrayAsync();
        Require(scopes.SequenceEqual(new[]{"Department"}),"scope kept");
        Require((await policy.ModuleGrants("u3")).Count==0,"unticking revokes");
        // Ticking again reuses the archived records instead of colliding with them.
        await Save("payroll/View");
        Require((await policy.ModuleGrants("u3")).SetEquals(["payroll/View"]) && !await policy.HasGrant("u3","documents","View"),"re-tick");

        // A narrower grant on a module that shows every company's records must not open it.
        foreach(var row in await policy.Live.Where(r=>r.Page=="role-permissions" && r.RoleId==role.Id).ToListAsync()) row.Scope="Own Records";
        await db.SaveChangesAsync();
        Require((await policy.ModuleGrants("u3")).Count==0 && (await Load()).Cells.Length==0,"narrow scope on a standalone module");

        // Removing one tick from "Manage" leaves the others as individual permissions.
        var manage=await changes.Apply("root","permissions","save",0,new AccessRecord{Module="contacts",Action="Manage"});
        await changes.Apply("root","role-permissions","save",0,new AccessRecord{RoleId=role.Id,PermissionId=manage.Id,Scope="Company"});
        Require((await Load()).Cells.Length==5,"Manage shows as fully ticked");
        await Save("contacts/View","contacts/Export");
        Require(await policy.HasGrant("u3","contacts","Print") && !await policy.HasGrant("u3","contacts","Delete"),"Manage split");

        // A permission that was deliberately deactivated is not switched back on for everyone.
        var contacts=await db.Set<AccessRecord>().SingleAsync(r=>r.Page=="permissions" && r.Module=="contacts" && r.Action=="View");
        await changes.Apply("root","permissions","status",contacts.Id,new AccessRecord{Revision=contacts.Revision,Active=false});
        await Reject<AccessConflict>(()=>Save("contacts/View"));
        await changes.SaveEmployeeRole("root",3,new(null,[role.Id]));
        Require(!await policy.HasGrant("u3","contacts","Export"),"removing the role revokes access");
    }

    private static async Task Verify(Accounts db)
    {
        db.AddRange(new Office("Branch A",0,0,100){Id=1},new Office("Branch B",0,0,100){Id=2},
            new Shift("Day",new TimeOnly(9,0),10,240,480,true){Id=1},new IdentityUser("root"){Id="root"});
        var policy = new AccessPolicy(db);
        var role = new AccessRecord { Page="roles",Name="Supervisor",Id=100 };
        var permission = new AccessRecord { Page="permissions",Module="employee-responsibilities",Action="View",Id=101 };
        var grant = new AccessRecord { Page="role-permissions",RoleId=100,PermissionId=101,Scope="Own Records",Id=102 };
        var member = new AccessRecord { Page="employee-roles",RoleId=100,EmployeeId=1,Id=103 };
        db.AddRange(role,permission,grant,member);
        for (var i=1;i<=6;i++)
        {
            db.Add(new Employee($"e{i}@example.test",$"Employee {i}",i<=3?"Sales":"Tech","Staff",i<=4?1:2,1){Id=i,UserId=$"u{i}"});
            db.Add(new AccessRecord {Id=200+i,Page="employee-responsibilities",EmployeeId=i,Company=i==6?"Other":"WhitehatOne"});
        }
        db.Add(new EmployeeCompany{EmployeeId=6,Company="Other"});
        db.Add(new AccessRecord{Id=300,Page="hierarchy",EmployeeId=2,ManagerId=1});
        await db.SaveChangesAsync();
        async Task Check(string actor,string action,params int[] ids)
        {
            var visible=await (await policy.Allowed(actor,"employee-responsibilities",action)).OrderBy(r=>r.Id).Select(r=>r.Id).ToArrayAsync();
            if (!visible.SequenceEqual(ids)) throw new Exception($"Unexpected {action} scope for {actor}: {string.Join(",",visible)}");
        }
        await Check("u2","View");
        await Check("u1","Edit");
        var expected = new[]{new[]{201},new[]{202},new[]{201,202,203},new[]{201,202,203,204},new[]{201,202,203,204,205},new[]{201,202,203,204,205,206}};
        for(var i=0;i<AccessCatalog.Scopes.Length;i++)
        {
            grant.Scope=AccessCatalog.Scopes[i];await db.SaveChangesAsync();
            await Check("u1","View",expected[i]);
        }
        role.Active=false;await db.SaveChangesAsync();await Check("u1","View");
        role.Active=true;permission.Action="Manage";grant.Scope="Own Records";await db.SaveChangesAsync();
        await Check("u1","Edit",201);
        member.Archived=true;await db.SaveChangesAsync();await Check("u1","View");
        var admin = new IdentityRole("SuperAdmin"){NormalizedName="SUPERADMIN"};
        db.Add(admin);db.Add(new IdentityUserRole<string>{UserId="root",RoleId=admin.Id});await db.SaveChangesAsync();
        await Check("root","Manage",expected[5]);
        var changes = new AccessChanges(db,policy);
        async Task Reject<T>(Func<Task> change) where T:Exception
        {
            try { await change(); }
            catch(T) { db.ChangeTracker.Clear(); return; }
            throw new Exception("Expected " + typeof(T).Name);
        }
        await Reject<AccessDenied>(()=>changes.Apply("u2","roles","save",0,new AccessRecord{Name="Unapproved",Code="NO"}));
        var protectedRole=await changes.Apply("root","roles","save",0,new AccessRecord{Name="System administrator",Code="SUPERADMIN",IsSystem=true});
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","roles","archive",protectedRole.Id,protectedRole));
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","employee-roles","save",0,new AccessRecord{RoleId=protectedRole.Id,EmployeeId=2}));
        await Reject<AccessConflict>(()=>changes.Apply("root","roles","archive",100,new AccessRecord{Revision=0}));
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","hierarchy","save",0,new AccessRecord{EmployeeId=1,ManagerId=2}));
        await changes.Apply("root","authorities","save",0,new AccessRecord{EmployeeId=2,Module="employee-responsibilities",Action="Approve",Scope="Own Records"});
        await Check("u2","Approve",202);
        await Check("u2","Reject");
        var another=await changes.Apply("root","roles","save",0,new AccessRecord{Name="Deputy",Code="DEPUTY"});
        await changes.Apply("root","employee-roles","save",0,new AccessRecord{RoleId=another.Id,EmployeeId=2});
        await changes.Apply("root","employee-roles","save",0,new AccessRecord{RoleId=100,EmployeeId=2});
        await changes.Apply("root","role-permissions","save",0,new AccessRecord{RoleId=another.Id,PermissionId=101,Scope="Assigned Team"});
        await changes.Apply("root","hierarchy","save",0,new AccessRecord{EmployeeId=3,ManagerId=2});
        await Check("u2","View",202,203);
        foreach(var (page,name,code) in new[]{("companies","WhitehatOne","WHO"),("departments","Support","SUP"),("designations","Technician","TECH"),("designations","Supervisor","LEAD")})
            await changes.Apply("root",page,"save",0,new AccessRecord{Name=name,Code=code});
        var location=await changes.Apply("root","locations","save",0,new AccessRecord{Name="New office",Code="NEW",Latitude=12,Longitude=77,RadiusMeters=100});
        db.Add(new IdentityUser("new@example.test"){Email="new@example.test",NormalizedEmail="NEW@EXAMPLE.TEST"});await db.SaveChangesAsync();
        var hired=await changes.Apply("root","workforce","save",0,new AccessRecord{Name="New hire",Email="new@example.test",Department="Support",Designation="Technician",OfficeId=location.OfficeId,ShiftId=1});
        if(hired.Code!="WHO-"+hired.Id.ToString("D6"))throw new Exception("Company prefix generation failed.");
        await changes.Apply("root","promotions","save",0,new AccessRecord{EmployeeId=hired.Id,Designation="Supervisor",Description="Promotion",EffectiveDate=DateTime.UtcNow.Date});
        hired=await Workforce.Directory(db).SingleAsync(e=>e.Id==hired.Id);
        if(hired.Designation!="Supervisor" || !await db.Set<EmploymentEvent>().AnyAsync(e=>e.EmployeeId==hired.Id && e.Operation=="promotions"))throw new Exception("Promotion missing from profile or history.");
        hired=await changes.Apply("root","workforce","status",hired.Id,new AccessRecord{Revision=hired.Revision,Active=false});
        if(hired.Active || hired.Archived)throw new Exception("Employee deactivation failed.");
        hired=await changes.Apply("root","workforce","archive",hired.Id,new AccessRecord{Revision=hired.Revision});
        if(!hired.Archived || !await db.Set<Employee>().AnyAsync(e=>e.Id==hired.Id))throw new Exception("Archive must preserve employee.");
        var workforcePermission=await changes.Apply("root","permissions","save",0,new AccessRecord{Module="workforce",Action="View"});
        await changes.Apply("root","role-permissions","save",0,new AccessRecord{RoleId=another.Id,PermissionId=workforcePermission.Id,Scope="Assigned Team"});
        var teamIds=await (await policy.Allowed("u2","workforce","View")).Select(e=>e.Id).ToArrayAsync();
        if(!teamIds.SequenceEqual(new[]{3}) || await policy.HasGrant("u2","salary-records","View"))
            throw new Exception("Team directory or payroll isolation failed.");
        await RoleScreen(db,policy,changes);
        await ListDates(db,policy,changes);
        await ModuleList(db,policy,changes);
        await Dashboard(db,policy);
        Console.WriteLine("Permission scopes, revocation, Manage and live administrator membership passed.");
    }
}
