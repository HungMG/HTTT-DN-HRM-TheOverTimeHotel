using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Services;

namespace OvertimeHotel.HRM.WebAdmin.Controllers;

/// <summary>
/// Quản lý lịch ngày lễ Dương/Âm và ngày nghỉ bù khối Hành chính (dùng chung cho Phân ca, Sự kiện và Tính lương).
/// </summary>
[Authorize]
public sealed class LichNgayLeController(IHolidayCalendarService holidayService) : Controller
{
    private readonly IHolidayCalendarService _holidayService = holidayService;

    private bool CanManageHolidays => User.IsInRole("Admin") || User.IsInRole("HR");

    [HttpGet]
    public async Task<IActionResult> Year(int? year, CancellationToken cancellationToken)
    {
        var targetYear = Math.Clamp(year ?? DateTime.Today.Year, 1900, 2100);
        var items = await _holidayService.GetYearHolidaysAsync(targetYear, includeDisabled: true, cancellationToken);

        return Json(new
        {
            year = targetYear,
            canManage = CanManageHolidays,
            items = items.Select(h => new
            {
                ngay = h.Date.ToString("yyyy-MM-dd"),
                ngayHienThi = h.Date.ToString("dd/MM/yyyy"),
                thu = GetDayOfWeekLabel(h.Date.DayOfWeek),
                amLich = h.LunarDate.ToFullLabel(),
                tenNgayLe = h.TenNgayLe,
                loaiNgay = h.LoaiNgay,
                loaiNgayLabel = HolidayTypes.ToDisplayName(h.LoaiNgay),
                phamViApDung = h.PhamViApDung,
                phamViLabel = HolidayScopes.ToDisplayName(h.PhamViApDung),
                heLich = h.HeLich,
                heLichLabel = HolidayCalendarSystems.ToDisplayName(h.HeLich),
                apDungHeSoLe = h.ApDungHeSoLe,
                dangHieuLuc = h.DangHieuLuc,
                laTuyChinh = h.LaTuyChinh,
                tuDongSinh = h.TuDongSinh,
                ghiChu = h.GhiChu ?? string.Empty
            })
        });
    }

    [HttpPost]
    [Authorize(Roles = "Admin,HR")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromBody] HolidayOverrideInput input, CancellationToken cancellationToken)
    {
        if (input is null)
        {
            return BadRequest(new { success = false, message = "Dữ liệu ngày lễ không hợp lệ." });
        }

        var (success, message) = await _holidayService.UpsertOverrideAsync(input, cancellationToken);
        return success ? Json(new { success, message }) : BadRequest(new { success, message });
    }

    [HttpPost]
    [Authorize(Roles = "Admin,HR")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset([FromBody] HolidayDateRequest request, CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { success = false, message = "Thiếu ngày cần khôi phục." });
        }

        var (success, message) = await _holidayService.DeleteOverrideAsync(request.Ngay, cancellationToken);
        return success ? Json(new { success, message }) : BadRequest(new { success, message });
    }

    [HttpPost]
    [Authorize(Roles = "Admin,HR")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncYear([FromBody] HolidayYearRequest request, CancellationToken cancellationToken)
    {
        var targetYear = request?.Year ?? DateTime.Today.Year;
        var (success, message) = await _holidayService.SyncYearToDatabaseAsync(targetYear, cancellationToken);
        return success ? Json(new { success, message }) : BadRequest(new { success, message });
    }

    private static string GetDayOfWeekLabel(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Monday => "Thứ 2",
        DayOfWeek.Tuesday => "Thứ 3",
        DayOfWeek.Wednesday => "Thứ 4",
        DayOfWeek.Thursday => "Thứ 5",
        DayOfWeek.Friday => "Thứ 6",
        DayOfWeek.Saturday => "Thứ 7",
        _ => "Chủ nhật"
    };
}

public sealed class HolidayDateRequest
{
    public DateOnly Ngay { get; set; }
}

public sealed class HolidayYearRequest
{
    public int Year { get; set; }
}
