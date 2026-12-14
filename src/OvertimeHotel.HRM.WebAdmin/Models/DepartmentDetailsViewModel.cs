using OvertimeHotel.HRM.Core.Models;

namespace OvertimeHotel.HRM.WebAdmin.Models;

public sealed class DepartmentDetailsViewModel
{
    public required PhongBan Department { get; init; }
    public required IReadOnlyList<ChucVu> Positions { get; init; }
}

public sealed record PhongBanPrintRow(PhongBan Department, int WorkingCount, int AssignedCount);

public sealed record PhongBanPrintViewModel(
    IReadOnlyList<PhongBanPrintRow> Departments,
    string FilterSummary,
    int TotalWorkingEmployees,
    int TotalAssignedEmployees,
    DateTime PrintedAt);

public sealed record ChucVuPrintViewModel(
    IReadOnlyList<ChucVu> Positions,
    string FilterSummary,
    int TotalEmployees,
    DateTime PrintedAt);
