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
        Console.WriteLine("Permission scopes, revocation, Manage and live administrator membership passed.");
    }
}
