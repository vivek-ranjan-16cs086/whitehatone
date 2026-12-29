using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

/// <summary>One thing the company owns. "Allocated" is set and cleared only by allocating and returning it.</summary>
public sealed class Asset
{
    public const string Available = "Available", Allocated = "Allocated";
    /// <summary>What a person may choose for an asset that nobody has.</summary>
    public static readonly string[] Statuses = [Available, "UnderRepair", "Lost", "Retired"];
    public static readonly string[] Conditions = ["New", "Good", "Fair", "Damaged"];
    /// <summary>Suggestions only; any other category can be typed.</summary>
    public static readonly string[] Categories = ["Laptop", "Desktop", "Monitor", "Mobile phone", "SIM card", "Tablet", "Headset", "ID card", "Access card", "Vehicle", "Furniture"];

    public int Id { get; set; }
    /// <summary>The number on the label. Generated when it is left empty.</summary>
    [MaxLength(40)] public string Tag { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(100)] public string Category { get; set; } = "";
    public int? OfficeId { get; set; }
    [MaxLength(100)] public string? Brand { get; set; }
    [MaxLength(100)] public string? Model { get; set; }
    [MaxLength(100)] public string? SerialNumber { get; set; }
    public DateOnly? PurchasedOn { get; set; }
    [Precision(12, 2)] public decimal? Cost { get; set; }
    [MaxLength(120)] public string? Vendor { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    [MaxLength(20)] public string Condition { get; set; } = "Good";
    [MaxLength(20)] public string Status { get; set; } = Available;
    [MaxLength(500)] public string? Notes { get; set; }
}

/// <summary>An asset given to an employee. It is open until ReturnedOn is filled, and stays as history afterwards.</summary>
public sealed class AssetAllocation
{
    public int Id { get; set; }
    public int AssetId { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly GivenOn { get; set; }
    /// <summary>Null when the employee keeps it for as long as they need it.</summary>
    public DateOnly? DueOn { get; set; }
    [MaxLength(20)] public string ConditionOut { get; set; } = "";
    [MaxLength(300)] public string? Note { get; set; }
    [MaxLength(255)] public string GivenBy { get; set; } = "";
    public DateOnly? ReturnedOn { get; set; }
    [MaxLength(20)] public string? ConditionIn { get; set; }
    [MaxLength(300)] public string? ReturnNote { get; set; }
    [MaxLength(255)] public string? ReturnedBy { get; set; }

    public string State(DateOnly today) => ReturnedOn != null ? "Returned" : DueOn < today ? "Overdue" : Asset.Allocated;
}

public sealed record AssetInput(string? Tag, string? Name, string? Category, int? OfficeId, string? Brand, string? Model, string? SerialNumber,
    DateOnly? PurchasedOn, decimal? Cost, string? Vendor, DateOnly? WarrantyUntil, string? Condition, string? Status, string? Notes);
public sealed record AllocationInput(int? AssetId, int? EmployeeId, DateOnly? GivenOn, DateOnly? DueOn, string? Note);
public sealed record ReturnInput(DateOnly? ReturnedOn, string? Condition, string? Status, string? Note);
/// <summary>One allocation as the lists show it.</summary>
public sealed record AllocationRow(int Id, int AssetId, string Tag, string Asset, string Category, int EmployeeId, string Employee, string Department,
    DateOnly GivenOn, DateOnly? DueOn, DateOnly? ReturnedOn, string ConditionOut, string? ConditionIn, string? Note, string? ReturnNote, string Status);

public sealed class AssetService(Accounts db, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromMinutes(330)).DateTime);
    private static void Require(bool valid, string message) { if (!valid) throw new AttendanceError(message); }
    private static string? Text(string? value, int length, string field)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        Require(value == null || value.Length <= length, $"{field} may have at most {length} characters.");
        return value;
    }

    /// <summary>The people who can be given an asset: everyone who is still employed.</summary>
    public IQueryable<Employee> Staff() => db.Set<Employee>().AsNoTracking()
        .Where(e => !db.UserClaims.Any(c => c.UserId == e.UserId && c.ClaimType == "whitehatone:removed-employee"));

    /// <summary>Allocations, open ones first, optionally of one asset or one employee.</summary>
    public async Task<AllocationRow[]> Allocations(int? assetId = null, int? employeeId = null)
    {
        var rows = await (from l in db.Set<AssetAllocation>().AsNoTracking()
                          join a in db.Set<Asset>().AsNoTracking() on l.AssetId equals a.Id
                          join e in db.Set<Employee>().AsNoTracking() on l.EmployeeId equals e.Id
                          where (assetId == null || l.AssetId == assetId) && (employeeId == null || l.EmployeeId == employeeId)
                          select new { Allocation = l, a.Tag, a.Name, a.Category, Employee = e.Name, e.Department }).ToListAsync();
        return [..rows.OrderBy(r => r.Allocation.ReturnedOn != null).ThenByDescending(r => r.Allocation.GivenOn).ThenByDescending(r => r.Allocation.Id)
            .Select(r => new AllocationRow(r.Allocation.Id, r.Allocation.AssetId, r.Tag, r.Name, r.Category, r.Allocation.EmployeeId, r.Employee, r.Department,
                r.Allocation.GivenOn, r.Allocation.DueOn, r.Allocation.ReturnedOn, r.Allocation.ConditionOut, r.Allocation.ConditionIn,
                r.Allocation.Note, r.Allocation.ReturnNote, r.Allocation.State(Today)))];
    }

    public async Task<Asset> Save(int id, AssetInput input, Action<int> log)
    {
        var name = Text(input.Name, 120, "The name");
        var category = Text(input.Category, 100, "The category");
        var tag = Text(input.Tag, 40, "The asset tag");
        var serial = Text(input.SerialNumber, 100, "The serial number");
        Require(name != null, "Enter the name of the asset.");
        Require(category != null, "Enter a category.");
        Require(Asset.Conditions.Contains(input.Condition), "Choose the condition.");
        Require(input.Cost is null or >= 0 and <= 9999999999m, "Check the purchase cost.");
        Require(input.PurchasedOn == null || input.PurchasedOn <= Today, "The purchase date cannot be in the future.");
        Require(input.PurchasedOn == null || input.WarrantyUntil == null || input.WarrantyUntil >= input.PurchasedOn, "The warranty cannot end before the purchase date.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var asset = id == 0 ? new Asset() : await db.Set<Asset>().SingleOrDefaultAsync(a => a.Id == id);
        Require(asset != null, "This asset no longer exists.");
        Require(input.OfficeId == null || input.OfficeId == asset!.OfficeId || await db.Set<Office>().AnyAsync(o => o.Id == input.OfficeId && o.Active), "Choose an active company.");
        Require(tag == null || !await db.Set<Asset>().AnyAsync(a => a.Id != id && a.Tag == tag), "This asset tag is already in use.");
        Require(serial == null || !await db.Set<Asset>().AnyAsync(a => a.Id != id && a.SerialNumber == serial), "This serial number is already in the inventory.");
        // An allocated asset changes its status only when it is returned.
        if (asset!.Status != Asset.Allocated)
        {
            Require(Asset.Statuses.Contains(input.Status), "Choose the status.");
            asset.Status = input.Status!;
        }
        else Require(input.Status is null or "" or Asset.Allocated, "This asset is allocated. Record its return first.");
        (asset.Name, asset.Category, asset.OfficeId, asset.SerialNumber, asset.Condition) = (name!, category!, input.OfficeId, serial, input.Condition!);
        (asset.Brand, asset.Model, asset.Vendor) = (Text(input.Brand, 100, "The brand"), Text(input.Model, 100, "The model"), Text(input.Vendor, 120, "The supplier"));
        (asset.PurchasedOn, asset.Cost, asset.WarrantyUntil, asset.Notes) = (input.PurchasedOn, input.Cost, input.WarrantyUntil, Text(input.Notes, 500, "The notes"));
        // The generated tag contains the record number, which is known only after the first save.
        asset.Tag = tag ?? (id == 0 ? Guid.NewGuid().ToString("N") : asset.Tag);
        if (id == 0) db.Add(asset);
        await db.SaveChangesAsync();
        if (id == 0 && tag == null)
        {
            var number = "AST-" + asset.Id.ToString("D5");
            asset.Tag = await db.Set<Asset>().AnyAsync(a => a.Tag == number) ? number + "-" + asset.Tag[..4] : number;
        }
        log(asset.Id);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return asset;
    }

    /// <summary>Gives an available asset to an employee, or corrects the dates and note of one that is still out.</summary>
    public async Task<int> Allocate(int id, AllocationInput input, string actor, Action<int> log)
    {
        var note = Text(input.Note, 300, "The note");
        Require(input.GivenOn != null && input.GivenOn <= Today, "Enter the date the asset was given. It cannot be in the future.");
        Require(input.DueOn == null || input.DueOn >= input.GivenOn, "The return date cannot be before the date the asset was given.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var item = id == 0 ? new AssetAllocation { AssetId = input.AssetId ?? 0, EmployeeId = input.EmployeeId ?? 0, GivenBy = actor }
            : await db.Set<AssetAllocation>().SingleOrDefaultAsync(l => l.Id == id);
        Require(item != null, "This allocation no longer exists.");
        Require(item!.ReturnedOn == null, "This asset was already returned.");
        if (id == 0)
        {
            var asset = await db.Set<Asset>().SingleOrDefaultAsync(a => a.Id == item.AssetId);
            Require(asset != null, "Choose an asset.");
            Require(asset!.Status == Asset.Available, "This asset is not available. Choose another one.");
            Require(await Staff().AnyAsync(e => e.Id == item.EmployeeId), "Choose an active employee.");
            (item.ConditionOut, asset.Status) = (asset.Condition, Asset.Allocated);
            db.Add(item);
        }
        Require(!await db.Set<AssetAllocation>().AnyAsync(l => l.Id != id && l.AssetId == item.AssetId && l.ReturnedOn > input.GivenOn),
            "Another employee still had this asset on that date.");
        (item.GivenOn, item.DueOn, item.Note) = (input.GivenOn!.Value, input.DueOn, note);
        await db.SaveChangesAsync();
        log(item.Id);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return item.Id;
    }

    public async Task Return(int id, ReturnInput input, string actor, Action<int> log)
    {
        var note = Text(input.Note, 300, "The note");
        Require(Asset.Conditions.Contains(input.Condition), "Choose the condition.");
        Require(Asset.Statuses.Contains(input.Status), "Choose what happens with the asset now.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var item = await db.Set<AssetAllocation>().SingleOrDefaultAsync(l => l.Id == id);
        Require(item != null, "This allocation no longer exists.");
        Require(item!.ReturnedOn == null, "This asset was already returned.");
        Require(input.ReturnedOn >= item.GivenOn && input.ReturnedOn <= Today, "The return date must be between the date the asset was given and today.");
        var asset = await db.Set<Asset>().SingleAsync(a => a.Id == item.AssetId);
        (item.ReturnedOn, item.ConditionIn, item.ReturnNote, item.ReturnedBy) = (input.ReturnedOn, input.Condition, note, actor);
        (asset.Condition, asset.Status) = (input.Condition!, input.Status!);
        log(id);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>Removes an asset that was never given to anybody. Otherwise its history would be lost.</summary>
    public async Task<bool> Delete(int id, Action<int> log)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var asset = await db.Set<Asset>().SingleOrDefaultAsync(a => a.Id == id);
        if (asset == null) return false;
        Require(!await db.Set<AssetAllocation>().AnyAsync(l => l.AssetId == id), "This asset has an allocation history and cannot be deleted. Set its status to Retired instead.");
        db.Remove(asset);
        log(id);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    /// <summary>Removes an allocation that was entered by mistake. The asset becomes available again when it was still out.</summary>
    public async Task<bool> DeleteAllocation(int id, Action<int> log)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var item = await db.Set<AssetAllocation>().SingleOrDefaultAsync(l => l.Id == id);
        if (item == null) return false;
        if (item.ReturnedOn == null) (await db.Set<Asset>().SingleAsync(a => a.Id == item.AssetId)).Status = Asset.Available;
        db.Remove(item);
        log(id);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }
}
