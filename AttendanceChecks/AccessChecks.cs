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
            db.Add(new AccessRecord{Page="employee-devices",Name=name,Code="LD-"+name,Company="Dates",CreatedAt=at,UpdatedAt=at});
        }
        db.Add(new Employee("dated@example.test","Dated employee","Dates","Staff",1,1){Id=890,UserId="dated"});
        db.Add(new EmployeeDetails{EmployeeId=890,Joined=day});
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var access=new Whitehatone.Web.Controllers.AccessController(db,policy,changes){ControllerContext=context};
        Require(Rows(await access.List("employee-devices",sort:"createdAt",date:day)),2,"access records");
        var csv=System.Text.Encoding.UTF8.GetString(((Microsoft.AspNetCore.Mvc.FileContentResult)await access.Output("employee-devices","csv",null,"name,createdAt",false,day)).FileContents);
        if(!csv.Contains("10 Mar 2026, 23:59") || csv.Contains("After")) throw new Exception("List dates: export "+csv);
        var staff=new Whitehatone.Web.Controllers.StaffController(null!,db,null!,policy,changes){ControllerContext=context};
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
        // Rows and ticks left behind by a removed module are neither offered nor effective, and its name stays reserved.
        db.Add(new AccessRecord{Page="modules",Name="Payroll",Code="payroll",Category="Payroll",Revision=1});
        db.Add(new AccessRecord{Page="permissions",Name="Payroll / View",Code="payroll/View",Module="payroll",Action="View",Revision=1});
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
        Require((await policy.Modules()).All(m=>m.Key!="payroll") && !(await policy.ModuleTitles()).ContainsKey("payroll"),"a removed module is not offered");
        foreach(var page in new[]{"modules","permissions"})
            Require(!await (await policy.Allowed("root",page,"View")).AnyAsync(r=>r.Code!.StartsWith("payroll")),"a removed module is listed under "+page);
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","modules","save",0,new AccessRecord{Name="Payroll"}));
        db.RemoveRange(await db.Set<AccessRecord>().Where(r=>r.Code!.StartsWith("payroll")).ToListAsync());await db.SaveChangesAsync();
        await changes.RegisterModules("u3");
        Require(!await db.Set<AccessRecord>().AnyAsync(r=>r.Page=="modules"),"only an administrator registers modules");
        var role=await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="roles" && r.Code=="CLERK");
        async Task<RoleAccess> Load() => await changes.RoleAccess("root",role.Id) ?? throw new Exception("Missing role.");
        async Task Save(params string[] cells) => await changes.SaveRoleAccess("root",role.Id,new((await Load()).Version,[..cells,..PermissionCatalog.OwnPages.Select(p=>p.Key+"/View")]));
        await changes.SaveEmployeeRole("root",3,new(role.Id,[]));
        await Save("attendance/View","employee-devices/View");
        await changes.RegisterModules("root");
        (await db.Set<AccessRecord>().SingleAsync(r=>r.Page=="modules" && r.Code=="documents")).Category="People";await db.SaveChangesAsync();
        Require((await policy.Modules()).Single(m=>m.Key=="documents").Group=="Employees","the former group name is understood");
        await changes.RegisterModules("root");
        Require(!await db.Set<AccessRecord>().AnyAsync(r=>r.Page=="modules" && r.Category=="People"),"the former group name is replaced");
        Require(await db.Set<AccessRecord>().CountAsync(r=>r.Page=="modules")==PermissionCatalog.Modules.Length,"registered once");
        Require((await policy.ModuleGrants("u3")).SetEquals(["attendance/View"]),"registering changes nobody's access");
        async Task<AccessRecord> Row(string key){db.ChangeTracker.Clear();return await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="modules" && r.Code==key);}
        async Task Change(string operation,string key,Action<AccessRecord> edit){var row=await Row(key);edit(row);await changes.Apply("root","modules",operation,row.Id,row);db.ChangeTracker.Clear();}

        await Change("save","attendance",r=>{r.Name="Pay desk";r.Code="roles";});
        Require((await policy.Modules()).Single(m=>m.Key=="attendance").Title=="Pay desk","renaming keeps the key");
        foreach(var (off,on) in new[]{("archive","restore"),("status","status")})
        {
            await Change(off,"attendance",r=>r.Active=off!="status");
            Require((await policy.ModuleGrants("u3")).Count==0 && (await policy.Modules()).All(m=>m.Key!="attendance"),off+" stops the ticks");
            await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Save("attendance/View"));
            await Save("employee-devices/View","employee-devices/Edit");
            await Change(on,"attendance",r=>r.Active=true);
            Require((await policy.ModuleGrants("u3")).SetEquals(["attendance/View"]),on+" brings the ticks back");
        }
        await Change("archive","employee-devices",_=>{});
        Require(!await policy.HasGrant("u3","employee-devices","View") && !(await policy.VisiblePages("u3")).Contains("employee-devices"),"scoped modules stop too");

        var added=await changes.Apply("root","modules","save",0,new AccessRecord{Name="Visitor Desk",Code="roles"});
        Require(added is {Code:"visitor-desk",Category:"Other"},"key comes from the name");
        await Save("attendance/View","visitor-desk/Create");
        Require((await policy.ModuleGrants("u3")).SetEquals(["attendance/View","visitor-desk/View","visitor-desk/Create"]),"an added module can be ticked");
        foreach(var name in new[]{"Roles","role permissions","Visitor desk","Attendance","---",""})
            await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","modules","save",0,new AccessRecord{Name=name}));
        await Reject<AccessDenied>(()=>changes.Apply("u3","modules","save",0,new AccessRecord{Name="Sneaky"}));
        await Change("archive","visitor-desk",_=>{});
        Require((await policy.ModuleGrants("u3")).SetEquals(["attendance/View"]),"deleting an added module");
        // Deleted records are not listed any more, so adding them again must bring them back.
        added=await changes.Apply("root","modules","save",0,new AccessRecord{Name="Visitor Desk",Category="Front office"});
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","modules","save",0,new AccessRecord{Name="Extra",Category="dashboard"}));
        Require(added is {Code:"visitor-desk",Category:"Front office",Archived:false} && (await policy.ModuleGrants("u3")).Contains("visitor-desk/Create"),"adding a deleted module restores it");
        Require((await policy.Modules()).Any(m=>m.Key=="visitor-desk" && m.Group=="Front office"),"restored module is offered");
        var builtIn=await Row("attendance");await Change("archive","attendance",_=>{});
        added=await changes.Apply("root","modules","save",0,new AccessRecord{Name="Attendance",Active=false});
        Require(added.Id==builtIn.Id && added is {Code:"attendance",Active:false} && (await policy.Modules()).All(m=>m.Key!="attendance"),"a built-in module returns with the chosen status");
        await Change("save","attendance",r=>r.Active=true);
        Require((await policy.Modules()).Any(m=>m.Key=="attendance"),"status is saved by the form");
        var spare=await changes.Apply("root","roles","save",0,new AccessRecord{Name="Spare",Code="SPARE",Description="Old"});
        await changes.Apply("root","roles","archive",spare.Id,new AccessRecord{Revision=spare.Revision});db.ChangeTracker.Clear();
        var again=await changes.Apply("root","roles","save",0,new AccessRecord{Name="Spare again",Code="SPARE"});
        Require(again.Id==spare.Id && again is {Name:"Spare again",Description:null,Archived:false},"adding a deleted role restores it");
        if(db.Database.IsRelational()) await Reject<DbUpdateException>(()=>changes.Apply("root","roles","save",0,new AccessRecord{Name="Twin",Code="SPARE"}));
        var named=await changes.Apply("root","roles","save",0,new AccessRecord{Name=" Front-Desk & Lead! ",Company="Elsewhere",Priority=4});
        Require(named is {Code:"front-desk-lead",Company:"WhitehatOne",Priority:0},"a role gets its slug from the name");
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","roles","save",0,new AccessRecord{Name="!!!"}));
        db.Add(new AccessRecord{Page="roles",Name="Other company",Code="OC",Company="Elsewhere",Priority=3,Revision=1});await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var foreign=await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Code=="OC");
        foreign=await changes.Apply("root","roles","save",foreign.Id,new AccessRecord{Name="Renamed",Code="renamed",Revision=1});
        Require(foreign is {Company:"Elsewhere",Priority:3,Code:"renamed"},"editing keeps the company and priority a role already had");
        var line=await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="hierarchy" && r.EmployeeId==3);
        await changes.Apply("root","hierarchy","archive",line.Id,line);db.ChangeTracker.Clear();
        Require((await changes.Apply("root","hierarchy","save",0,new AccessRecord{EmployeeId=3,ManagerId=1})) is {ManagerId:1} moved && moved.Id==line.Id,"a deleted reporting line can be added again");
        db.ChangeTracker.Clear();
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
        db.Add(new Office("Dash Co",0,0,100){Id=900});
        for(var i=1;i<=6;i++) db.Add(new Employee($"d{i}@example.test",$"Dash {i}",i<=4?"Dash team":"Dash other","Staff",900,1){Id=900+i,UserId=$"d{i}"});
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
        var punch=await db.Set<Punch>().FirstAsync(p=>p.EmployeeId==902);
        db.Add(new AttendanceCorrection{PunchId=punch.Id,OriginalAt=punch.At,CorrectedAt=punch.At,Reason="Test",RequestedBy="d2",RequestedUtc=now});
        db.Add(new AttendanceRequest{EmployeeId=904,Type="MissedPunch",RequestDate=today,Reason="Test",SubmittedBy="d4",SubmittedUtc=now});
        await db.SaveChangesAsync();db.ChangeTracker.Clear();

        var service=new DashboardService(db,policy,clock);
        var access=new DashboardAccess(true,true,true);
        var result=await service.Load(access,"Dash Co",null,true);
        Require(result.Headcount is {Total:5,Active:4,Inactive:1},"headcount "+result.Headcount);
        Require(result.Today is {Present:2,Late:1,Absent:2,ClockedIn:1,NotDue:0},"today "+result.Today);
        Require(result.Today!.People.Single(p=>p.Id==901).WorkedMinutes==120 && result.Today.People.Single(p=>p.Id==902).WorkedMinutes==45,"working hours");
        DashboardTrendDay Day(int back)=>result.Trend!.Single(d=>d.Day==today.AddDays(-back));
        Require(Day(0) is {OnTime:1,Late:1,Absent:2},"trend today "+Day(0));
        Require(Day(2) is {OnTime:1,Late:0,Absent:2},"employees who had not joined are not absent "+Day(2));
        Require(Day(1) is {Recorded:false,Absent:0} && Day(3) is {Recorded:false,Absent:0},"days off");
        Require(result.Departments is [{Name:"Dash team",Total:4,Present:2}],"departments");
        Require(result.Approvals.Length==2 && result.ApprovalTotal==2 && result.Approvals.All(a=>a.CanDecide),"approvals");
        Require(result.Upcoming.Select(e=>e.Kind).SequenceEqual(["birthday","anniversary","anniversary","anniversary"]) && result.Upcoming[1].Detail=="2 years with the company","upcoming");
        Require(result.Activity.Length>0 && result.Activity.All(a=>a.Employee.StartsWith("Dash")),"activity scope");
        var other=await service.Load(access,"Dash Co","Dash other",false);
        Require(other is {Headcount:{Total:1,Active:0},Trend:null,ApprovalTotal:0} && other.Filters.Departments.Length==2,"department filter");
        var limited=await service.Load(new(false,true,false),"Dash Co",null,true);
        Require(limited is {Headcount:null,Today:not null,Departments:null,Branches:null,Upcoming.Length:0} && limited.Approvals.All(a=>!a.CanDecide) && limited.Activity.All(a=>a.Kind!="employee"),"attendance role");
        limited=await service.Load(new(true,false,false),"Dash Co",null,true);
        Require(limited is {Headcount:not null,Today:null,Trend:null,ApprovalTotal:0} && limited.Activity.All(a=>a.Kind=="employee"),"employee role");
        var early=await new DashboardService(db,policy,new FixedClock(new DateTimeOffset(2026,6,16,8,0,0,zone).ToUniversalTime())).Load(access,"Dash Co",null,false);
        Require(early.Today is {Absent:0,NotDue:4},"nobody is absent before the shift starts");
        Require(DashboardService.Next(new(2000,2,29),new(2027,1,1))==new DateOnly(2027,2,28),"leap day");
    }

    // The tick screen: one role, one save, no side effects on what was not changed.
    private static async Task Companies(Accounts db, AccessPolicy policy, AccessChanges changes)
    {
        static void Require(bool valid,string message) { if(!valid) throw new Exception("Company setup: "+message); }
        async Task Reject<T>(Func<Task> change) where T:Exception
        {
            try { await change(); }
            catch(T) { db.ChangeTracker.Clear(); return; }
            throw new Exception("Company setup: expected "+typeof(T).Name);
        }
        Task<AccessRecord> Add(string page,AccessRecord r)=>changes.Apply("root",page,"save",0,r);
        async Task<AccessRecord> Row(string page,string name){db.ChangeTracker.Clear();return await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page==page && r.Name==name && !r.Archived);}
        db.ChangeTracker.Clear();
        await changes.RegisterDepartments("u3");
        Require(!await db.Set<AccessRecord>().AnyAsync(r=>r.Page=="departments"),"only an administrator registers departments");
        var used=await (from e in db.Set<Employee>() join o in db.Set<Office>() on e.OfficeId equals o.Id where e.Department!="" &&
            !db.UserClaims.Any(c=>c.UserId==e.UserId && c.ClaimType=="whitehatone:removed-employee") select new{Company=o.Name,e.Department}).Distinct().ToListAsync();
        // A department and a policy stored under the former company name.
        var formerly=new AccessRecord{Page="departments",Name=used[0].Department,Code=used[0].Department.ToLowerInvariant().Replace(' ','-'),Company="WhitehatOne",Revision=1};
        var oldRules=new AccessRecord{Page="company-policies",Name="Old rules",Code="old-rules",Category="General",Description="Text",Company="WhitehatOne",Revision=1};
        db.AddRange(formerly,oldRules);await db.SaveChangesAsync();db.ChangeTracker.Clear();
        await changes.RegisterDepartments("root");await changes.RegisterDepartments("root");db.ChangeTracker.Clear();
        Require((await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Id==formerly.Id)).Company!="WhitehatOne","a department moves to its company");
        db.Add(new Office("Acme",0,0,100){Id=950});await db.SaveChangesAsync();db.ChangeTracker.Clear();
        oldRules=await changes.Apply("root","company-policies","save",oldRules.Id,new(){Name="Old rules",Category="General",Description="Text",Company="Acme",Revision=1});
        Require(oldRules.Company=="Acme","a policy of a former company can be moved");
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","company-policies","save",oldRules.Id,new(){Name="Old rules",Category="General",Description="Text",Company=used[0].Company,Revision=oldRules.Revision}));
        await changes.Apply("root","company-policies","archive",oldRules.Id,new(){Revision=oldRules.Revision});
        foreach(var item in used)Require(await db.Set<AccessRecord>().CountAsync(r=>r.Page=="departments" && r.Company==item.Company && r.Name==item.Department)==1,"departments in use are listed once");

        var sales=await Add("departments",new(){Name="Field Sales",Company="Acme"});
        Require(sales is {Code:"field-sales",Company:"Acme"},"a department gets its code from the name");
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Add("departments",new(){Name="Field sales",Company="Acme"}));
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Add("departments",new(){Name="Ops",Company="Nowhere"}));
        sales=await changes.Apply("root","departments","save",sales.Id,new(){Name="Sales team",Company="Acme",Revision=sales.Revision});
        Require(sales.Code=="sales-team","an unused department can be renamed");
        await changes.Apply("root","departments","archive",sales.Id,new(){Revision=sales.Revision});db.ChangeTracker.Clear();

        var busy=used[0];var department=await db.Set<AccessRecord>().AsNoTracking().FirstAsync(r=>r.Page=="departments" && r.Name==busy.Department && r.Company==busy.Company);
        await Reject<AccessConflict>(()=>changes.Apply("root","departments","archive",department.Id,new(){Revision=department.Revision}));
        await Reject<AccessConflict>(()=>changes.Apply("root","departments","save",department.Id,new(){Name="Other",Company=department.Company,Revision=department.Revision}));
        // The former cleanup archived such rows; they return because employees use them.
        (await db.Set<AccessRecord>().SingleAsync(r=>r.Id==department.Id)).Archived=true;await db.SaveChangesAsync();db.ChangeTracker.Clear();
        await changes.RegisterDepartments("root");
        Require(await db.Set<AccessRecord>().AnyAsync(r=>r.Id==department.Id && !r.Archived),"a department in use is restored");

        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Add("company-policies",new(){Name="Leave rules",Category="Leave"}));
        var rules=await Add("company-policies",new(){Name="Leave rules",Category="Leave",Company="Acme",Description="Ask two weeks ahead.",EffectiveDate=new DateTime(2026,12,1),Active=false});
        Require(rules is {Code:"leave-rules",Active:false},"policy saved");
        await Reject<AccessDenied>(()=>changes.Apply("u3","company-policies","save",0,new(){Name="No",Category="Leave",Description="x"}));
        // A ticked role may do exactly what is ticked, inside its own company.
        var role=await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="roles" && r.Code=="CLERK");
        await changes.SaveRoleAccess("root",role.Id,new((await changes.RoleAccess("root",role.Id))!.Version,["company-policies/Create"]));
        await changes.SaveEmployeeRole("root",3,new(role.Id,[]));
        var site=await (from e in db.Set<Employee>() join o in db.Set<Office>() on e.OfficeId equals o.Id where e.Id==3 select o.Name).SingleAsync();
        await Reject<AccessDenied>(()=>changes.Apply("u3","company-policies","save",0,new(){Name="Elsewhere rules",Category="General",Company="Acme",Description="x"}));db.ChangeTracker.Clear();
        var own=await changes.Apply("u3","company-policies","save",0,new(){Name="Desk rules",Category="General",Company=site,Description="Keep it tidy."});
        await Reject<AccessDenied>(()=>changes.Apply("u3","company-policies","archive",own.Id,new(){Revision=own.Revision}));
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","companies","save",0,new(){Name="Mine",Code="MN"}));
        await changes.SaveEmployeeRole("root",3,new(null,[role.Id]));
        await changes.SaveRoleAccess("root",role.Id,new((await changes.RoleAccess("root",role.Id))!.Version,[]));

        // Module rows of the earlier version move to the new group, once.
        db.Add(new AccessRecord{Page="modules",Name="Departments",Code="departments",Category="Organisation",Archived=true,Revision=1});await db.SaveChangesAsync();
        await changes.RegisterModules("root");
        Require((await policy.Modules()).Single(m=>m.Key=="departments").Group=="Company Management","the departments module returns");
        db.RemoveRange(await db.Set<AccessRecord>().Where(r=>r.Page=="modules").ToListAsync());await db.SaveChangesAsync();db.ChangeTracker.Clear();
    }

    private static async Task Leave(Accounts db)
    {
        static void Require(bool valid,string message) { if(!valid) throw new Exception("Leave: "+message); }
        db.ChangeTracker.Clear();
        var zone=TimeSpan.FromMinutes(330);
        LeaveService At(int year,int month,int day)=>new(db,new FixedClock(new DateTimeOffset(year,month,day,12,0,0,zone).ToUniversalTime()));
        var service=At(2026,6,16);
        async Task Reject(string part,Func<Task> change)
        {
            try { await change(); }
            catch(AttendanceError e) when(e.Message.Contains(part,StringComparison.OrdinalIgnoreCase)) { db.ChangeTracker.Clear(); return; }
            throw new Exception("Leave: expected a message with "+part);
        }
        db.Add(new Office("Leave Co",0,0,100){Id=960});db.AddRange(new Employee("l1@example.test","Leave One","L","S",960,1){Id=951,UserId="l1"},new Employee("l2@example.test","Leave Two","L","S",960,1){Id=952,UserId="l2"});
        await db.SaveChangesAsync();
        db.AddRange(new EmployeeCompany{EmployeeId=951,Company="Leave Co"},new EmployeeCompany{EmployeeId=952,Company="Leave Co"},new EmployeeDetails{EmployeeId=952,Code="LV-2",Joined=new(2026,4,10)});
        await db.SaveChangesAsync();
        await service.SavePolicy(0,new(){Company="Leave Co",Name="Casual",DaysPerYear=12,CarryForward=5,MaxDays=5});
        await service.SavePolicy(0,new(){Company="Leave Co",Name="Unpaid",Paid=false,DaysPerYear=9,HalfDay=false});
        await service.SavePolicy(0,new(){Company="Other",Name="Casual",DaysPerYear=3});
        await Reject("already in use",()=>service.SavePolicy(0,new(){Company="Leave Co",Name="Casual",DaysPerYear=1}));
        await Reject("days per year",()=>service.SavePolicy(0,new(){Company="Leave Co",Name="Zero"}));
        await Reject("steps of 0.5",()=>service.SavePolicy(0,new(){Company="Leave Co",Name="Odd",DaysPerYear=1.3m}));
        db.ChangeTracker.Clear();
        int casual=(await db.Set<LeavePolicy>().SingleAsync(p=>p.Company=="Leave Co" && p.Name=="Casual")).Id,unpaid=(await db.Set<LeavePolicy>().SingleAsync(p=>p.Company=="Leave Co" && p.Name=="Unpaid")).Id,
            foreign=(await db.Set<LeavePolicy>().SingleAsync(p=>p.Company=="Other")).Id;
        async Task<LeaveBalance> Balance(int employee,int year=2026)=>(await service.Balances(year,employee)).Single(b=>b.PolicyId==casual);
        Require((await Balance(951)).Left==12,"a full year");
        Require((await Balance(952)).Left==9,"a joiner in April gets nine months "+(await Balance(952)).Left);
        Require((await service.Balances(2026,951)).Single(b=>b.PolicyId==unpaid).Left==null && (await service.Balances(2026,951)).Length==2,"unpaid has no limit and other companies' leave is not listed");

        await service.SaveHoliday(0,new(){Company="Leave Co",Kind=Holiday.Weekly,Weekday=0});
        await service.SaveHoliday(0,new(){Company="Leave Co",Kind=Holiday.Public,Name="Festival",Day=new(2026,6,17)});
        await service.SaveHoliday(0,new(){Company="Leave Co",Kind=Holiday.Optional,Name="Choice",Day=new(2026,6,18)});
        await service.SaveHoliday(0,new(){Company="Other",Kind=Holiday.Public,Name="Elsewhere",Day=new(2026,6,19)});
        await Reject("already in the calendar",()=>service.SaveHoliday(0,new(){Company="Leave Co",Kind=Holiday.Weekly,Weekday=0}));
        LeaveInput Ask(int employee,int kind,DateOnly from,DateOnly to,bool half=false)=>new(employee,kind,from,to,half,"Family");
        // Tuesday to Monday: seven days without the Wednesday holiday and the Sunday are five working days.
        var first=await service.Save("l1",0,Ask(951,casual,new(2026,6,16),new(2026,6,22)));
        Require(first is {Days:5,Status:"Pending"},"holidays and weekly offs are not counted "+first.Days);
        Require(await Balance(951) is {Left:7,Pending:5,Used:0},"pending days are reserved");
        await Reject("already a leave request",()=>service.Save("l1",0,Ask(951,casual,new(2026,6,22),new(2026,6,23))));
        await Reject("already holidays",()=>service.Save("l1",0,Ask(951,casual,new(2026,6,28),new(2026,6,28))));
        await Reject("at most 5 days",()=>service.Save("l1",0,Ask(951,casual,new(2026,7,6),new(2026,7,14))));
        await Reject("company",()=>service.Save("l1",0,Ask(951,foreign,new(2026,7,6),new(2026,7,6))));
        await Reject("half days",()=>service.Save("l1",0,Ask(951,unpaid,new(2026,7,6),new(2026,7,6),true)));
        await Reject("same start and end",()=>service.Save("l1",0,Ask(951,casual,new(2026,7,6),new(2026,7,7),true)));
        await Reject("before the start",()=>service.Save("l1",0,Ask(951,casual,new(2026,7,7),new(2026,7,6))));
        await Reject("two years",()=>service.Save("l1",0,Ask(951,casual,new(2026,12,31),new(2027,1,1))));
        await Reject("joining date",()=>service.Save("l2",0,Ask(952,casual,new(2026,4,9),new(2026,4,9))));
        Require((await service.Save("l1",0,Ask(951,casual,new(2026,7,6),new(2026,7,6),true))).Days==0.5m,"half day");

        await Reject("your own leave",()=>service.Decide("l1",false,first.Id,"Approved"));
        await service.Decide("root",true,first.Id,"Approved");
        await Reject("already decided",()=>service.Decide("root",true,first.Id,"Rejected"));
        await Reject("Ask HR",()=>service.Withdraw("l1",first.Id));
        Require(await Balance(951) is {Used:5,Pending:0.5m,Left:6.5m},"approved days are used");
        var off=await LeaveService.DaysOff(db,new(2026,6,14),new(2026,6,23));
        Require(off(951,new(2026,6,16))=="On leave" && off(951,new(2026,6,17))=="Holiday" && off(951,new(2026,6,18))=="On leave" && off(951,new(2026,6,21))=="Weekly off" && off(951,new(2026,6,23))==null &&
            off(952,new(2026,6,17))=="Holiday" && off(952,new(2026,6,18))==null && off(1,new(2026,6,17))==null,"days off");
        var clock=new FixedClock(new DateTimeOffset(2026,6,16,12,0,0,zone).ToUniversalTime());
        Require((await new Attendance(db,clock).Reports(new(2026,6,14),new(2026,6,16),951)).Select(r=>r.Status).SequenceEqual(["Weekly off","No punches","On leave"]),"attendance shows the leave");
        var today=(await new DashboardService(db,new AccessPolicy(db),clock).Load(new(true,true,true,true,true,false,"l1"),"Leave Co",null,false));
        Require(today.Today!.People.Single(p=>p.Id==951).State=="On leave" && today.Today.Absent<=1,"leave is not absence "+today.Today);
        Require(today.Approvals is [{Kind:"leave",CanDecide:false}],"own leave waits for somebody else");

        // Opening balances, and what moves to the next year: at most five days.
        await service.Adjust("root",951,casual,2026,-1,"Correction");
        Require((await Balance(951)).Left==5.5m,"adjusted");
        Require(await Balance(951,2027) is {Carried:5,Entitled:12,Left:17},"carried over");
        // A company's own rules replace the shared ones, and days already used stay used.
        var shared=new Employee("l3@example.test","Leave Three","L","S",960,1){Id=953,UserId="l3"};db.Add(shared);await db.SaveChangesAsync();
        await service.SavePolicy(0,new(){Company=LeaveService.Shared,Name="Sick",DaysPerYear=6});
        var sick=(await db.Set<LeavePolicy>().SingleAsync(p=>p.Name=="Sick")).Id;
        await service.Save("l3",0,Ask(953,sick,new(2026,7,6),new(2026,7,7)));
        Require((await service.Balances(2026,953)).Single(b=>b.Policy=="Sick") is {Left:4,Company:"Leave Co"},"shared leave applies to every company");
        await service.SavePolicy(0,new(){Company="Leave Co",Name="Sick",DaysPerYear=10});
        Require((await service.Balances(2026,953)).Single(b=>b.Policy=="Sick") is {Entitled:10,Pending:2,Left:8},"own rules replace the shared ones and keep the used days");
        await Reject("company",()=>service.Save("l3",0,Ask(953,sick,new(2026,7,8),new(2026,7,8))));
        await service.Decide("root",true,(await db.Set<LeaveRequest>().SingleAsync(r=>r.EmployeeId==953)).Id,"Approved");
        await Salary(db);
        await Reject("paid leave type",()=>service.Adjust("root",951,unpaid,2026,1,"No"));
        await Reject("but only",()=>service.Save("l1",0,Ask(951,casual,new(2026,8,3),new(2026,8,7))).ContinueWith(async t=>{ await t; await service.Save("l1",0,Ask(951,casual,new(2026,9,7),new(2026,9,8))); }).Unwrap());
        // Cancelling approved leave gives the days back.
        await service.Decide("root",true,first.Id,"Cancelled");
        Require((await Balance(951)).Used==0,"cancelled days return");
        var pending=await db.Set<LeaveRequest>().Where(r=>r.EmployeeId==951 && r.Status=="Pending").OrderBy(r=>r.Id).FirstAsync();
        await Reject("no longer exists",()=>service.Withdraw("l2",pending.Id));
        await service.Withdraw("l1",pending.Id);
        await Reject("Only pending",()=>service.Save("root",pending.Id,Ask(951,casual,new(2026,7,6),new(2026,7,6))));

        db.ChangeTracker.Clear();
        db.RemoveRange(await db.Set<LeaveRequest>().ToListAsync());db.RemoveRange(await db.Set<LeaveAdjustment>().ToListAsync());db.RemoveRange(await db.Set<Holiday>().ToListAsync());await db.SaveChangesAsync();
        db.RemoveRange(await db.Set<LeavePolicy>().ToListAsync());db.RemoveRange(await db.Set<EmployeeCompany>().Where(c=>c.Company=="Leave Co").ToListAsync());db.RemoveRange(await db.Set<EmployeeDetails>().Where(d=>d.EmployeeId==952).ToListAsync());await db.SaveChangesAsync();
        db.RemoveRange(await db.Set<Employee>().Where(e=>e.Id==951 || e.Id==952 || e.Id==953).ToListAsync());await db.SaveChangesAsync();db.ChangeTracker.Clear();
    }

    // The Leave Co staff: weekly off on Sunday, a holiday on 17 June, and unpaid leave.
    private static async Task Salary(Accounts db)
    {
        static void Require(bool valid,string message) { if(!valid) throw new Exception("Salary: "+message); }
        var zone=TimeSpan.FromMinutes(330);
        SalaryService At(int year,int month,int day)=>new(db,new FixedClock(new DateTimeOffset(year,month,day,12,0,0,zone).ToUniversalTime()));
        async Task Reject(string part,Func<Task> change)
        {
            try { await change(); }
            catch(AttendanceError e) when(e.Message.Contains(part,StringComparison.OrdinalIgnoreCase)) { db.ChangeTracker.Clear(); return; }
            throw new Exception("Salary: expected a message with "+part);
        }
        Require(SalaryService.PayDay(new(2026,5,1))==new DateOnly(2026,5,30) && SalaryService.PayDay(new(2026,6,9))==new DateOnly(2026,6,30) && SalaryService.PayDay(new(2027,2,1))==new DateOnly(2027,2,27),"pay day is the last day, or Saturday before a Sunday");
        var june=new DateOnly(2026,6,1);
        SalaryRule rule=new(){Company="Leave Co",BasicPercent=50,HraPercent=40,PfPercent=12,PfCeiling=15000,EsiPercent=0.75m,EsiLimit=21000,ProfessionalTax=200};
        var early=At(2026,6,29);
        await early.SaveSalary("root",true,951,june,60000,1000,null);
        await early.SaveSalary("root",true,953,new(2026,1,1),20000,0,null);
        await early.SaveSalary("root",true,953,new(2026,7,1),25000,0,"Increment");
        await Reject("your own",()=>early.SaveSalary("l1",false,951,june,90000,0,null));
        await Reject("generated on Tuesday, 30 June 2026",()=>early.Start("root","Leave Co",june));
        Require((await early.GenerateDue()).Length==0 && !await db.Set<SalaryRun>().AnyAsync(),"nothing is generated before pay day");
        var service=At(2026,6,30);
        Require((await service.GenerateDue()) is [var problem] && problem.Contains("salary rules"),"a company without rules is reported");
        await Reject("more than the whole",()=>service.SaveRule(0,new(){Company="Leave Co",BasicPercent=80,HraPercent=50}));
        await service.SaveRule(0,rule);
        // 951 worked every working day but 2 June (absent) and a half day on 3 June; somebody was at work on all of them.
        var shift=await db.Set<Shift>().AsNoTracking().FirstAsync(s=>s.Id==1);
        void Day(int employee,DateOnly day,int minutes)
        {
            var start=new DateTimeOffset(day.ToDateTime(shift.Start),zone);
            db.AddRange(new Punch(employee,day,true,start,5,Guid.NewGuid(),960,1){Photo=[1]},new Punch(employee,day,false,start.AddMinutes(minutes),5,Guid.NewGuid(),960,1){Photo=[1]});
        }
        for(var day=june;day<new DateOnly(2026,6,30);day=day.AddDays(1))
        {
            if(day.DayOfWeek==DayOfWeek.Sunday || day.Day is 17) continue;
            if(day.Day!=2 && day.Day is not (>=16 and <=22)) Day(951,day,day.Day==3?shift.HalfDayMinutes:shift.FullDayMinutes);
            Day(953,day,shift.FullDayMinutes);
            await db.SaveChangesAsync();
        }
        await early.SaveAdvance("root",true,0,new(){EmployeeId=953,GivenOn=new(2026,6,10),Amount=25000,Instalment=15000,FromMonth=june,Reason="Family"});
        await Reject("before the advance",()=>early.SaveAdvance("root",true,0,new(){EmployeeId=953,GivenOn=new(2026,6,10),Amount=100,Instalment=100,FromMonth=new(2026,5,1),Reason="Family"}));
        await early.SaveAdjustment("root",true,0,951,june,SalaryAdjustment.Bonus,1500,"Target");
        Require((await service.GenerateDue()).Length==0 && (await service.GenerateDue()).Length==0 && await db.Set<SalaryRun>().CountAsync()==1,"generated once on pay day");
        var run=await db.Set<SalaryRun>().AsNoTracking().SingleAsync();
        async Task<Payslip> Slip(int employee,DateOnly month) { db.ChangeTracker.Clear();return await db.Set<Payslip>().AsNoTracking().SingleAsync(s=>s.EmployeeId==employee && s.Month==month); }
        var one=await Slip(951,june);
        Require(one is {UnpaidDays:1.5m,MonthDays:30,Earned:57000,Basic:28500,Hra:11400,Special:17100,Bonus:1500,Pf:1800,Esi:0,ProfessionalTax:200,IncomeTax:1000,Net:55500},"payslip "+System.Text.Json.JsonSerializer.Serialize(one));
        var three=await Slip(953,june);
        Require(three is {UnpaidDays:0,Monthly:20000,Earned:20000,Pf:1200,Esi:150,ProfessionalTax:200,Advance:15000,Net:3450},"the raise starts in July, and the advance is recovered "+System.Text.Json.JsonSerializer.Serialize(three));
        Require((await service.WithoutSalary(run)).SequenceEqual(["Leave Two"]),"employees without a salary are named");
        await service.SetUnpaid("root",true,one.Id,0);
        Require((await Slip(951,june)) is {UnpaidDays:0,Earned:60000},"unpaid days entered by hand");
        await service.SetUnpaid("root",true,one.Id,null);
        Require((await Slip(951,june)).UnpaidDays==1.5m,"back to the calculated days");
        await early.SaveAdjustment("root",true,0,951,june,SalaryAdjustment.Deduction,500,"Damage");
        await Reject("figures changed",()=>service.Finish("root",run.Id));
        await service.Finish("root",run.Id);db.ChangeTracker.Clear();
        await Reject("final",()=>service.Recalculate(run.Id));
        await Reject("final",()=>service.SaveAdjustment("root",true,0,951,june,SalaryAdjustment.Bonus,1,"Late"));
        await Reject("final",()=>service.SaveSalary("root",true,951,june,1000,0,null));
        await Reject("Super Admin",()=>service.Reopen(false,run.Id));
        Require((await service.Advances(953)).Single() is {Recovered:15000,Left:10000},"what is left of the advance");
        await Reject("already recovers",()=>service.DeleteAdvance("root",true,(service.Advances(953).Result).Single().Id));
        // August without attendance: closed days are not deducted, and only the rest of the advance is taken.
        var august=await At(2026,8,31).Start("root","Leave Co",new(2026,8,1));
        Require((await Slip(953,new(2026,8,1))) is {UnpaidDays:0,Monthly:25000,Advance:10000},"the last instalment is what is left");
        // An instalment is never more than the salary; the rest stays for later.
        await service.SaveAdvance("root",true,0,new(){EmployeeId=951,GivenOn=new(2026,6,1),Amount=200000,Instalment=200000,FromMonth=june,Reason="House"});
        await At(2026,8,31).Recalculate(august.Id);
        Require((await Slip(951,new(2026,8,1))) is {Net:0,Advance:57000},"an advance never makes the salary negative "+(await Slip(951,new(2026,8,1))).Advance);
        await service.Delete(august.Id);
        await service.Reopen(true,run.Id);await service.Delete(run.Id);
        db.ChangeTracker.Clear();
        db.RemoveRange(await db.Set<SalaryAdvance>().ToListAsync());db.RemoveRange(await db.Set<SalaryAdjustment>().ToListAsync());db.RemoveRange(await db.Set<EmployeeSalary>().ToListAsync());db.RemoveRange(await db.Set<SalaryRule>().ToListAsync());
        db.RemoveRange(await db.Set<Punch>().Where(p=>p.EmployeeId==951 || p.EmployeeId==953).ToListAsync());
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
    }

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
        // The own pages are on for every role; the checks below look at the other modules.
        string[] own=[..PermissionCatalog.OwnPages.Select(p=>p.Key+"/View")];
        RoleAccess Rest(RoleAccess access){Require(own.All(access.Cells.Contains),"own pages start switched on");return access with{Cells=[..access.Cells.Except(own)]};}
        async Task<RoleAccess> Load() => Rest(await changes.RoleAccess("root",role.Id) ?? throw new Exception("Missing role."));
        async Task<RoleAccess> Save(params string[] cells) => Rest(await changes.SaveRoleAccess("root",role.Id,new((await Load()).Version,[..cells,..own])));
        var empty=await Load();
        Require(empty.Cells.Length==0 && !empty.Locked,"a new role starts without ticks");
        var saved=await Save("attendance/Edit","documents/Delete","documents/View");
        Require(saved.Cells.Order().SequenceEqual(new[]{"attendance/Edit","attendance/View","documents/Delete","documents/View"}),"Edit brings View");
        await Reject<AccessConflict>(()=>changes.SaveRoleAccess("root",role.Id,new(empty.Version,[])));
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Save("roles/Edit"));
        await Reject<AccessDenied>(()=>changes.SaveRoleAccess("u3",role.Id,new(saved.Version,["attendance/View"])));
        await Reject<AccessDenied>(()=>changes.RoleAccess("u3",role.Id));
        var system=await db.Set<AccessRecord>().SingleAsync(r=>r.Page=="roles" && r.Code=="SUPERADMIN");
        var locked=await changes.RoleAccess("root",system.Id);
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.SaveRoleAccess("root",system.Id,new(locked!.Version,[])));
        Require(locked!.Locked,"the system role is locked");
        // Only Super Admin is a system role; any other protected role is released.
        db.Add(new AccessRecord{Page="roles",Name="Developer",Code="developer",IsSystem=true,Revision=1});await db.SaveChangesAsync();
        await changes.ReleaseRoles("u3");
        Require(await db.Set<AccessRecord>().AnyAsync(r=>r.Code=="developer" && r.IsSystem),"only an administrator releases roles");
        await changes.ReleaseRoles("root");db.ChangeTracker.Clear();
        var developer=await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Page=="roles" && r.Code=="developer");
        Require(!developer.IsSystem && (await db.Set<AccessRecord>().AsNoTracking().SingleAsync(r=>r.Id==system.Id)).IsSystem,"only Super Admin stays protected");
        await changes.SaveRoleAccess("root",developer.Id,new((await changes.RoleAccess("root",developer.Id))!.Version,["documents/View"]));
        Require(!(await changes.Apply("root","roles","save",0,new AccessRecord{Name="Tester",IsSystem=true})).IsSystem,"the form cannot protect a role");
        db.ChangeTracker.Clear();

        await changes.SaveEmployeeRole("root",3,new(role.Id,[]));
        Require((await policy.ModuleGrants("u3")).SetEquals(["attendance/View","attendance/Edit","attendance/Approve"]) && await policy.HasGrant("u3","documents","Restore"),"ticks reach the employee");
        await Reject<AccessConflict>(()=>changes.SaveEmployeeRole("root",3,new(null,[])));
        await Reject<AccessDenied>(()=>changes.SaveEmployeeRole("u3",3,new(null,[role.Id])));

        // Own pages: only switching off is stored, it reaches the employee at once, and switching on again removes it.
        Require((await policy.HiddenOwnPages("u3")).Count==0 && (await policy.HiddenOwnPages("root")).Count==0,"own pages are on");
        async Task<RoleAccess> Own(params string[] off){var now=(await changes.RoleAccess("root",role.Id))!;return await changes.SaveRoleAccess("root",role.Id,new(now.Version,[..now.Cells.Union(own).Except(off.Select(k=>k+"/View"))]));}
        for(var round=0;round<2;round++)
        {
            Require(!(await Own("own-payslips","own-attendance")).Cells.Contains("own-payslips/View"),"an own page is switched off");
            Require((await policy.HiddenOwnPages("u3")).SetEquals(["own-payslips","own-attendance"]) && (await policy.ModuleGrants("u3")).IsSupersetOf(["attendance/View","attendance/Edit","attendance/Approve"]),"only that page goes");
            Require((await policy.HiddenOwnPages("u2")).Count==0 && !(await policy.ModuleTitles()).ContainsKey("own-leave"),"other roles keep it");
            await Own();
            Require((await policy.HiddenOwnPages("u3")).Count==0 && (await policy.ModuleGrants("u3")).SetEquals(["attendance/View","attendance/Edit","attendance/Approve"]),"it is switched on again");
        }
        db.ChangeTracker.Clear();

        // A narrower scope set in the individual editor survives an unrelated save and is used for new ticks of that module.
        foreach(var row in await db.Set<AccessRecord>().Where(r=>r.Page=="role-permissions" && r.RoleId==role.Id && r.Name.Contains("documents")).ToListAsync()) row.Scope="Department";
        await db.SaveChangesAsync();
        await Save("documents/View","documents/Delete","documents/Edit");
        db.ChangeTracker.Clear();
        var scopes=await policy.Live.Where(r=>r.Page=="role-permissions" && r.RoleId==role.Id).Select(r=>r.Scope).Distinct().ToArrayAsync();
        Require(scopes.SequenceEqual(new[]{"Department"}),"scope kept");
        Require((await policy.ModuleGrants("u3")).Count==0,"unticking revokes");
        // Ticking again reuses the archived records instead of colliding with them.
        await Save("attendance/View");
        Require((await policy.ModuleGrants("u3")).SetEquals(["attendance/View"]) && !await policy.HasGrant("u3","documents","View"),"re-tick");

        // A narrower grant on a module that shows every company's records must not open it.
        foreach(var row in await policy.Live.Where(r=>r.Page=="role-permissions" && r.RoleId==role.Id).ToListAsync()) row.Scope="Own Records";
        await db.SaveChangesAsync();
        Require((await policy.ModuleGrants("u3")).Count==0 && (await Load()).Cells.Length==0,"narrow scope on a standalone module");

        // Removing one tick from "Manage" leaves the others as individual permissions.
        var manage=await changes.Apply("root","permissions","save",0,new AccessRecord{Module="contacts",Action="Manage"});
        await changes.Apply("root","role-permissions","save",0,new AccessRecord{RoleId=role.Id,PermissionId=manage.Id,Scope="Company"});
        Require((await Load()).Cells.Length==4,"Manage shows as fully ticked");
        await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>Save("contacts/View","contacts/Export"));
        await Save("contacts/View");
        Require(await policy.HasGrant("u3","contacts","Print") && !await policy.HasGrant("u3","contacts","Delete"),"Manage split");
        // Export has no box: it stays through other changes and goes when the role may no longer view the module.
        await Save("contacts/View","contacts/Edit");
        Require(await policy.HasGrant("u3","contacts","Export"),"unlisted rights survive a save");
        await Save();
        Require(!await policy.HasGrant("u3","contacts","Export"),"unlisted rights end with View");
        await Save("contacts/View");
        Require(!await policy.HasGrant("u3","contacts","Export"),"View alone does not grant Export");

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
        var protectedRole=new AccessRecord{Page="roles",Name="System administrator",Code="SUPERADMIN",IsSystem=true,Revision=1};db.Add(protectedRole);await db.SaveChangesAsync();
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
        async Task<string[]> Choices(string actor,string kind) => await ((Func<Task<string[]>>)(async()=>{
            var form=new Whitehatone.Web.Controllers.AccessController(db,policy,changes){ControllerContext=new(){HttpContext=new Microsoft.AspNetCore.Http.DefaultHttpContext{User=new(new System.Security.Claims.ClaimsIdentity([new("sub",actor)],"Test"))}}};
            return await form.Choices(kind,"") is Microsoft.AspNetCore.Mvc.JsonResult reply ? System.Text.Json.JsonSerializer.SerializeToElement(reply.Value,System.Text.Json.JsonSerializerOptions.Web).EnumerateArray().Select(r=>r.GetProperty("name").GetString()!).ToArray() : [];}))();
        if(!(await Choices("root","departments")).SequenceEqual(["Sales","Tech"]) || !(await Choices("root","offices")).SequenceEqual(["Branch A","Branch B"]) ||
            !(await Choices("root","shifts")).SequenceEqual(["Day"]) || !(await Choices("root","employment-types")).Contains("Contract") || (await Choices("u3","offices")).Length!=0)
            throw new Exception("Employee form suggestions.");
        db.Add(new IdentityUser("new@example.test"){Email="new@example.test",NormalizedEmail="NEW@EXAMPLE.TEST"});await db.SaveChangesAsync();
        var hired=await changes.Apply("root","workforce","save",0,new AccessRecord{Name="New hire",Email="new@example.test",Department="Support",Designation="Technician",OfficeId=2,ShiftId=1,Category="Contract"});
        if(hired.Code!="EMP-"+hired.Id.ToString("D5"))throw new Exception("Employee ID generation failed.");
        foreach(var wrong in new[]{new AccessRecord{EmployeeId=hired.Id,OfficeId=99,Department="Sales"},new AccessRecord{EmployeeId=hired.Id,OfficeId=1}})
        { wrong.Description="Move";wrong.EffectiveDate=DateTime.UtcNow.Date;await Reject<System.ComponentModel.DataAnnotations.ValidationException>(()=>changes.Apply("root","transfers","save",0,wrong)); }
        await changes.Apply("root","transfers","save",0,new AccessRecord{EmployeeId=hired.Id,OfficeId=1,Department="Field service",Description="Move",EffectiveDate=DateTime.UtcNow.Date});
        hired=await Workforce.Directory(db).SingleAsync(e=>e.Id==hired.Id);
        if(hired is not {OfficeId:1,Department:"Field service",Category:"Contract"})throw new Exception("Transfer missing from the profile.");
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
        if(!teamIds.SequenceEqual(new[]{3}) || await policy.HasGrant("u2","documents","View"))
            throw new Exception("Team directory or document isolation failed.");
        await RoleScreen(db,policy,changes);
        await Companies(db,policy,changes);
        await Leave(db);
        await ListDates(db,policy,changes);
        await ModuleList(db,policy,changes);
        await Dashboard(db,policy);
        Console.WriteLine("Permission scopes, revocation, Manage and live administrator membership passed.");
    }
}
