using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Whitehatone.Endpoints;
using Whitehatone.Web.Models;

namespace Whitehatone.Web.Controllers;

[Authorize(AuthenticationSchemes = "Web")]
[AutoValidateAntiforgeryToken]
[Route("attendance")]
public sealed class SetupController(Accounts db, AccessChanges changes) : Controller
{
    [HttpGet("offices/add"), Permit("attendance-setup", "Create")]
    public IActionResult AddOffice() => Editor("Offices", null);

    [HttpGet("shifts/add"), Permit("attendance-setup", "Create")]
    public IActionResult AddShift() => Editor("Shifts", null);

    [HttpGet("offices/{id:int}/edit"), Permit("attendance-setup", "Edit")]
    public async Task<IActionResult> EditOffice(int id)
    {
        var item = await db.Set<Office>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        return item == null ? NotFound() : Editor("Offices", item);
    }

    [HttpGet("shifts/{id:int}/edit"), Permit("attendance-setup", "Edit")]
    public async Task<IActionResult> EditShift(int id)
    {
        var item = await db.Set<Shift>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        return item == null ? NotFound() : Editor("Shifts", item);
    }

    private IActionResult Editor(string kind, object? item)
    {
        var id = item is Office office ? office.Id : item is Shift shift ? shift.Id : 0;
        ViewBag.Record = item;
        ViewBag.SaveUrl = id == 0 ? "/attendance/" + (kind == "Offices" ? "office" : "shift") : $"/attendance/{kind.ToLowerInvariant()}/{id}/edit";
        ViewData["Title"] = (id == 0 ? "Add " : "Edit ") + (kind == "Offices" ? "company" : "shift");
        return View($"~/Views/Attendance/{kind}/{(id == 0 ? "Add" : "Edit")}.cshtml");
    }

    [HttpPost("offices/{id:int}/edit"), Permit("attendance-setup", "Edit")]
    public async Task<IActionResult> UpdateOffice(int id, [FromForm] Office input)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 100 ||
            input.Latitude is not (>= -90 and <= 90) || input.Longitude is not (>= -180 and <= 180) || input.RadiusMeters is < 1 or > 10000)
            return BadRequest("Enter a company name, set the location and use a radius of 1–10000 metres.");
        if (!input.HasAddress) return BadRequest("Enter the address, city and state of the company.");
        var item = await db.Set<Office>().FindAsync(id);
        if (item == null) return NotFound();
        var (former, name) = (item.Name, input.Name.Trim());
        if (former != name && await db.Set<Office>().AnyAsync(x => x.Id != id && x.Name == name)) return Conflict("This company already exists.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Entry(item).CurrentValues.SetValues(input with { Id = id, Name = name });
        try
        {
            await db.SaveChangesAsync();
            if (former != name) await changes.RenameCompany(User.FindFirstValue(ClaimTypes.NameIdentifier)!, former, name);
            await transaction.CommitAsync();
        }
        catch (DbUpdateException) { return Conflict("A department or policy with this company name already exists. Choose another name."); }
        return Ok(new { id });
    }

    [HttpPost("shifts/{id:int}/edit"), Permit("attendance-setup", "Edit")]
    public async Task<IActionResult> UpdateShift(int id, [FromForm] Shift input)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 100 ||
            input.GraceMinutes is < 0 or > 240 || input.HalfDayMinutes <= 0 || input.FullDayMinutes <= input.HalfDayMinutes || input.FullDayMinutes > 1440)
            return BadRequest("Enter a valid name and shift duration. Half day must be shorter than full day.");
        if (!input.ValidClockIn) return BadRequest(Attendance.ClockInRule);
        var item = await db.Set<Shift>().FindAsync(id);
        if (item == null) return NotFound();
        // The clock-in time does not affect past results, so it can always be changed.
        if (item with { ClockInFrom = input.ClockInFrom, ClockInUntil = input.ClockInUntil } != input with { Id = id } &&
            await db.Set<Punch>().AnyAsync(p => p.ShiftId == id))
            return Conflict("This shift is used in attendance history, so only its clock-in time can change. Add a new shift to preserve past calculations.");
        db.Entry(item).CurrentValues.SetValues(input with { Id = id });
        await db.SaveChangesAsync();
        return Ok(new { id });
    }
}
