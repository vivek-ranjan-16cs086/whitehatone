using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

public sealed record EmployeeView(AccessRecord Person, EmployeeDetails Details, string? JobRole, Dictionary<int, string> Offices, string? Shift,
    Dictionary<int, string> Managers, string[] AccessRoles, List<EmployeeSection> Sections, AllocationRow[]? Assets, Punch[]? Attendance,
    bool ShowPersonal, bool CanEdit, bool CanSwitch);

/// <summary>One kind of record on the employee page, with what the viewer may do with it.</summary>
public sealed record EmployeeSection(string Page, string Title, AccessRecord[] Rows, bool CanAdd, HashSet<int> Editable, HashSet<int> Removable)
{
    public static readonly string[] Pages = ["hierarchy", "documents", "contacts", "transfers", "promotions", "employee-devices"];

    public bool HasActions => Page == "documents" || Editable.Count + Removable.Count > 0;

    public string[] Columns => Page switch
    {
        "hierarchy" => ["Reporting manager"],
        "documents" => ["Name", "Type", "Added"],
        "contacts" => ["Name", "Relationship", "Phone"],
        "transfers" => ["Date", "Department", "Company", "Reason"],
        "promotions" => ["Date", "Designation", "Reason"],
        _ => ["Name", "Type", "Details", "Date"]
    };

    public string?[] Cells(AccessRecord r, EmployeeView employee)
    {
        var date = r.EffectiveDate?.ToString("dd MMM yyyy");
        return Page switch
        {
            "hierarchy" => [employee.Managers.GetValueOrDefault(r.ManagerId ?? 0)],
            "documents" => [r.Name, r.Category, r.CreatedAt.AddMinutes(330).ToString("dd MMM yyyy")],
            "contacts" => [r.Name, r.Category, r.Description],
            "transfers" => [date, r.Department, employee.Offices.GetValueOrDefault(r.OfficeId ?? 0), r.Description],
            "promotions" => [date, r.Designation, r.Description],
            _ => [r.Name, r.Category, r.Description, date]
        };
    }
}
