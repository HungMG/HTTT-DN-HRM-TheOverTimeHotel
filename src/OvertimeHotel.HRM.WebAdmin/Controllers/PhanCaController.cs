using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.Core.Policies;
using OvertimeHotel.HRM.Core.Services;
using OvertimeHotel.HRM.Core.Utilities;
using OvertimeHotel.HRM.Data.Context;
using OvertimeHotel.HRM.Data.Services;
using OvertimeHotel.HRM.WebAdmin.Models;
using OvertimeHotel.HRM.WebAdmin.Security;
using OvertimeHotel.HRM.WebAdmin.Services;

namespace OvertimeHotel.HRM.WebAdmin.Controllers;

[Authorize(Policy = PermissionCodes.ViewShifts)]
public class PhanCaController : Controller
{
    /// <summary>
    /// Thông báo dùng chung khi bảng định biên theo ngày chưa được tạo trên CSDL.
    /// </summary>
    private const string MissingDinhBienNgayMessage =
        "Chưa lưu được định biên riêng theo ngày vì bảng dinh_bien_ngay chưa có trên CSDL. " +
        "Hãy chạy migration 20261021_dinh_bien_ngay_override.sql rồi thử lại.";

    private const string MissingDinhBienBoPhanMessage =
        "Chưa lưu được định biên theo bộ phận vì CSDL chưa có cột ma_phong_ban. " +
        "Hãy chạy migration 20261026_dinh_bien_theo_bo_phan.sql rồi thử lại.";

    private sealed record SharedPositionDept(int MaChucVu, int MaPhongBan, string? TenPhongBan);
    private sealed class ShiftChangeReasonRequiredException(string message) : Exception(message);

    private readonly AppDbContext _context;
    private readonly ILogger<PhanCaController> _logger;
    private readonly IHotelEventService _events;
    private readonly IHolidayCalendarService _holidayService;
    private readonly OfficeShiftAutoScheduler _officeAutoScheduler;

    public PhanCaController(
        AppDbContext context,
        ILogger<PhanCaController> logger,
        IHotelEventService events,
        IHolidayCalendarService holidayService,
        OfficeShiftAutoScheduler officeAutoScheduler)
    {
        _context = context;
        _logger = logger;
        _events = events;
        _holidayService = holidayService;
        _officeAutoScheduler = officeAutoScheduler;
    }

    /// <summary>
    /// Màn hình Ma trận Lịch phân ca 24/7 và Danh sách phân ca (Task 16)
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(
        string? week,
        int? year,
        int? month,
        string? selectedDate,
        int? phongBanId,
        int? caId,
        string viewMode = "calendar",
        bool openShiftModal = false,
        bool openDinhBienModal = false)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly targetDate;

        if (!string.IsNullOrWhiteSpace(selectedDate) && DateOnly.TryParse(selectedDate, out var parsedSelDate))
        {
            targetDate = parsedSelDate;
        }
        else if (!string.IsNullOrWhiteSpace(week) && DateOnly.TryParse(week, out var parsedWeekDate))
        {
            targetDate = parsedWeekDate;
        }
        else
        {
            targetDate = today;
        }

        int calYear = year ?? targetDate.Year;
        int calMonth = month ?? targetDate.Month;

        DateOnly selDate;
        if (!string.IsNullOrWhiteSpace(selectedDate) && DateOnly.TryParse(selectedDate, out var sDate))
        {
            selDate = sDate;
        }
        else if (targetDate.Year == calYear && targetDate.Month == calMonth)
        {
            selDate = targetDate;
        }
        else
        {
            selDate = new DateOnly(calYear, calMonth, 1);
        }

        // Lưới 42 ô tháng bắt đầu từ Thứ 2
        var monthFirst = new DateOnly(calYear, calMonth, 1);
        int offsetFromMonday = ((int)monthFirst.DayOfWeek + 6) % 7;
        var gridStart = monthFirst.AddDays(-offsetFromMonday);
        var gridEnd = gridStart.AddDays(41);

        // Tuần cho Ma trận tuần (tính theo selDate)
        int diff = (7 + ((int)selDate.DayOfWeek - (int)DayOfWeek.Monday)) % 7;
        var weekStart = selDate.AddDays(-diff);
        var weekEnd = weekStart.AddDays(6);

        var prevMonth = monthFirst.AddMonths(-1);
        var nextMonth = monthFirst.AddMonths(1);

        ViewBag.CurrentWeek = weekStart.ToString("yyyy-MM-dd");
        ViewBag.PrevWeek = weekStart.AddDays(-7).ToString("yyyy-MM-dd");
        ViewBag.NextWeek = weekStart.AddDays(7).ToString("yyyy-MM-dd");
        ViewBag.TodayWeek = today.ToString("yyyy-MM-dd");
        ViewBag.PrevMonth = prevMonth;
        ViewBag.NextMonth = nextMonth;
        ViewBag.ViewMode = viewMode;
        ViewBag.OpenShiftModal = openShiftModal;
        ViewBag.OpenDinhBienModal = openDinhBienModal;

        // PHẠM VI BỘ PHẬN (PRD 3.2): Quản lý chỉ thấy lịch của bộ phận mình, Admin/HR/IT
        // thấy toàn khách sạn và tự chọn bộ phận để lọc. Quyết định ở server rồi mới
        // truyền xuống view — lọc bằng tham số `phongBanId` không đủ, vì tham số đó
        // sửa được trên thanh địa chỉ và bỏ trống là thấy hết.
        var phamViPhongBanId = User.ResolveEffectiveDepartmentId(phongBanId);
        var biGioiHanTheoBoPhan = User.GetManagedDepartmentScope().HasValue;
        var isManager = biGioiHanTheoBoPhan;
        var isWindowClosedForUser = isManager && !ShiftSchedulingPolicy.IsManagerSchedulingWindowOpen();

        var model = new PhanCaIndexViewModel
        {
            WeekStart = weekStart,
            WeekEnd = weekEnd,
            Year = calYear,
            Month = calMonth,
            SelectedDate = selDate,
            SelectedPhongBanId = phongBanId,
            SelectedCaId = caId,
            PhamViPhongBanId = phamViPhongBanId,
            BiGioiHanTheoBoPhan = biGioiHanTheoBoPhan,
            IsManagerSchedulingWindowClosed = isWindowClosedForUser
        };

        try
        {
            // 2. Tải danh mục phòng ban và ca làm việc (tái sử dụng từ bộ nhớ đệm SearchListCache)
            var allPhongBans = await this.SearchDataAsync("phanca:departments", () =>
                _context.PhongBans.AsNoTracking().OrderBy(p => p.TenPhongBan).ToListAsync());

            model.DanhSachPhongBan = phamViPhongBanId.HasValue
                ? allPhongBans.Where(p => p.MaPhongBan == phamViPhongBanId.Value).ToList()
                : allPhongBans;
            model.TenPhamViPhongBan = model.DanhSachPhongBan.FirstOrDefault()?.TenPhongBan;

            model.DanhSachCa = await this.SearchDataAsync("phanca:shifts", () =>
                _context.CaLamViecs.AsNoTracking()
                    .Where(c => !c.TenCa.StartsWith("EVT-") && !c.TenCa.StartsWith("TEST-"))
                    .OrderBy(c => c.GioBatDau)
                    .ToListAsync());

            // 3. Tải danh sách nhân viên CÒN HỢP ĐỒNG có hiệu lực bao phủ phạm vi lưới tháng (tái sử dụng bộ đệm)
            var empCacheKey = $"phanca:employees:{gridStart:yyyyMMdd}:{gridEnd:yyyyMMdd}:scope:{phamViPhongBanId}";
            model.DanhSachNhanVien = await this.SearchDataAsync(empCacheKey, () =>
            {
                var empQuery = _context.NhanViens.AsNoTracking()
                    .AsSingleQuery()
                    .Include(n => n.PhongBan)
                    .Include(n => n.ChucVu)
                    .Include(n => n.HopDongs)
                    .Where(n => n.IsProfileComplete && n.TrangThai == "DANG_LAM");

                if (phamViPhongBanId.HasValue)
                {
                    empQuery = empQuery.Where(n => n.MaPhongBan == phamViPhongBanId.Value);
                }

                // RÀNG BUỘC HỢP ĐỒNG: Chỉ hiển thị nhân viên còn hợp đồng hiệu lực trong phạm vi lưới
                empQuery = empQuery.Where(n => n.HopDongs.Any(h =>
                    h.TrangThai == ContractAttendancePolicy.STATUS_HIEU_LUC &&
                    h.NgayBatDau <= gridEnd &&
                    (!h.NgayKetThuc.HasValue || h.NgayKetThuc.Value >= gridStart)));

                return empQuery.OrderBy(n => n.Ten).ThenBy(n => n.Ho).ToListAsync();
            });

            // 4. Tải danh sách phân ca trong phạm vi lưới 42 ngày (tái sử dụng bộ đệm, AsSplitQuery triệt tiêu Cartesian)
            var gridCacheKey = $"phanca:grid:{gridStart:yyyyMMdd}:{gridEnd:yyyyMMdd}:scope:{phamViPhongBanId}:ca:{caId}";
            var allGridPhanCas = await this.SearchDataAsync(gridCacheKey, () =>
            {
                var phanCaQuery = _context.PhanCas.AsNoTracking()
                    .AsSplitQuery()
                    .Include(p => p.NhanVien)
                        .ThenInclude(n => n!.PhongBan)
                    .Include(p => p.NhanVien)
                        .ThenInclude(n => n!.ChucVu)
                    .Include(p => p.CaLamViec)
                    .Include(p => p.ChamCong)
                    .Where(p => p.TrangThai != "DA_HUY" && p.NgayLamViec >= gridStart && p.NgayLamViec <= gridEnd);

                if (phamViPhongBanId.HasValue)
                {
                    phanCaQuery = phanCaQuery.Where(p => p.NhanVien != null && p.NhanVien.MaPhongBan == phamViPhongBanId.Value);
                }

                if (caId.HasValue && caId.Value > 0)
                {
                    phanCaQuery = phanCaQuery.Where(p => p.MaCa == caId.Value);
                }

                return phanCaQuery
                    .OrderBy(p => p.NgayLamViec)
                    .ThenBy(p => p.BatDauDuKien)
                    .ToListAsync();
            });

            model.AllGridPhanCa = allGridPhanCas;

            // Tái sử dụng hợp đồng từ DanhSachNhanVien đã nạp sẵn, triệt tiêu subquery HopDongs thừa
            var empDict = model.DanhSachNhanVien.ToDictionary(n => n.MaNhanVien);
            foreach (var p in allGridPhanCas)
            {
                if (p.NhanVien != null && empDict.TryGetValue(p.MaNhanVien, out var fullEmp))
                {
                    p.NhanVien = fullEmp;
                }
            }

            // 4b. Tải danh mục các ca có giao dịch Đổi ca (đã duyệt + đang chờ xử lý)
            // để gắn icon trực quan trên ma trận tuần và mở popup xem chi tiết người đổi ca ngay tại chỗ.
            var swappedShiftsDict = await this.SearchDataAsync(
                $"phanca:swaps:v2:{gridStart:yyyyMMdd}:{gridEnd:yyyyMMdd}",
                async () =>
                {
                    var swaps = await _context.YeuCauDoiCas
                        .AsNoTracking()
                        .AsSplitQuery()
                        .Include(y => y.NhanVienGui)!.ThenInclude(n => n!.ChucVu)
                        .Include(y => y.NhanVienNhan)!.ThenInclude(n => n!.ChucVu)
                        .Include(y => y.NguoiDuyet)
                        .Include(y => y.PhanCaGui)!.ThenInclude(p => p!.CaLamViec)
                        .Include(y => y.PhanCaNhan)!.ThenInclude(p => p!.CaLamViec)
                        .Where(y => (y.TrangThai == "DA_DUYET" || y.TrangThai == "CHO_DUYET" || y.TrangThai == "CHO_NGUOI_NHAN") &&
                            ((y.PhanCaGui != null && y.PhanCaGui.NgayLamViec >= gridStart && y.PhanCaGui.NgayLamViec <= gridEnd) ||
                             (y.PhanCaNhan != null && y.PhanCaNhan.NgayLamViec >= gridStart && y.PhanCaNhan.NgayLamViec <= gridEnd)))
                        .OrderByDescending(y => y.NgayDuyet ?? y.NgayGui)
                        .ToListAsync();

                    var map = new Dictionary<int, List<ShiftSwapDetailItem>>();
                    var vnOffset = ShiftSchedulingPolicy.VietnamOffset;

                    static string FormatCaLabel(PhanCa? pc)
                    {
                        if (pc == null) return "—";
                        var ten = pc.CaLamViec?.TenCa ?? $"Ca #{pc.MaCa}";
                        var shortTen = ten.Contains('(') ? ten[..ten.IndexOf('(')].Trim() : ten;
                        var gio = pc.CaLamViec != null
                            ? $"{pc.CaLamViec.GioBatDau:HH\\:mm}–{pc.CaLamViec.GioKetThuc:HH\\:mm}"
                            : $"{pc.BatDauDuKien.ToOffset(ShiftSchedulingPolicy.VietnamOffset):HH\\:mm}–{pc.KetThucDuKien.ToOffset(ShiftSchedulingPolicy.VietnamOffset):HH\\:mm}";
                        return $"{shortTen} · {pc.NgayLamViec:dd/MM} ({gio})";
                    }

                    foreach (var s in swaps)
                    {
                        var tenGui = s.NhanVienGui != null ? $"{s.NhanVienGui.Ho} {s.NhanVienGui.Ten}".Trim() : $"NV #{s.MaNhanVienGui}";
                        var tenNhan = s.NhanVienNhan != null ? $"{s.NhanVienNhan.Ho} {s.NhanVienNhan.Ten}".Trim() : $"NV #{s.MaNhanVienNhan}";
                        var cvGui = s.NhanVienGui?.ChucVu?.TenChucVu ?? "Nhân viên";
                        var cvNhan = s.NhanVienNhan?.ChucVu?.TenChucVu ?? "Nhân viên";
                        var caGuiLabel = FormatCaLabel(s.PhanCaGui);
                        var caNhanLabel = FormatCaLabel(s.PhanCaNhan);
                        var tenDuyet = s.NguoiDuyet != null ? $"{s.NguoiDuyet.Ho} {s.NguoiDuyet.Ten}".Trim() : null;
                        var ngayGuiStr = s.NgayGui.ToOffset(vnOffset).ToString("HH:mm dd/MM/yyyy");
                        var ngayDuyetStr = s.NgayDuyet?.ToOffset(vnOffset).ToString("HH:mm dd/MM/yyyy");

                        if (s.MaPhanCaGui > 0)
                        {
                            if (!map.TryGetValue(s.MaPhanCaGui, out var listGui))
                            {
                                listGui = new List<ShiftSwapDetailItem>();
                                map[s.MaPhanCaGui] = listGui;
                            }
                            listGui.Add(new ShiftSwapDetailItem
                            {
                                MaYeuCau = s.MaYeuCau,
                                TrangThai = s.TrangThai,
                                MaNhanVienGui = s.MaNhanVienGui,
                                TenNguoiGui = tenGui,
                                ChucVuGui = cvGui,
                                CaGuiLabel = caGuiLabel,
                                MaNhanVienNhan = s.MaNhanVienNhan,
                                TenNguoiNhan = tenNhan,
                                ChucVuNhan = cvNhan,
                                CaNhanLabel = caNhanLabel,
                                TenDoiTac = s.TrangThai == "DA_DUYET" ? tenGui : tenNhan,
                                TomTat = s.TrangThai == "DA_DUYET"
                                    ? $"Đã đổi ca: {tenNhan} nhận trực thay cho {tenGui}"
                                    : $"Đang đề nghị đổi ca giữa {tenGui} và {tenNhan}",
                                LyDo = s.LyDo,
                                PhanHoiNguoiNhan = s.PhanHoiNguoiNhan,
                                TenNguoiDuyet = tenDuyet,
                                PhanHoiDuyet = s.PhanHoiDuyet,
                                NgayGui = ngayGuiStr,
                                NgayDuyet = ngayDuyetStr
                            });
                        }

                        if (s.MaPhanCaNhan > 0)
                        {
                            if (!map.TryGetValue(s.MaPhanCaNhan, out var listNhan))
                            {
                                listNhan = new List<ShiftSwapDetailItem>();
                                map[s.MaPhanCaNhan] = listNhan;
                            }
                            listNhan.Add(new ShiftSwapDetailItem
                            {
                                MaYeuCau = s.MaYeuCau,
                                TrangThai = s.TrangThai,
                                MaNhanVienGui = s.MaNhanVienGui,
                                TenNguoiGui = tenGui,
                                ChucVuGui = cvGui,
                                CaGuiLabel = caGuiLabel,
                                MaNhanVienNhan = s.MaNhanVienNhan,
                                TenNguoiNhan = tenNhan,
                                ChucVuNhan = cvNhan,
                                CaNhanLabel = caNhanLabel,
                                TenDoiTac = s.TrangThai == "DA_DUYET" ? tenNhan : tenGui,
                                TomTat = s.TrangThai == "DA_DUYET"
                                    ? $"Đã đổi ca: {tenGui} nhận trực thay cho {tenNhan}"
                                    : $"Đang đề nghị đổi ca giữa {tenGui} và {tenNhan}",
                                LyDo = s.LyDo,
                                PhanHoiNguoiNhan = s.PhanHoiNguoiNhan,
                                TenNguoiDuyet = tenDuyet,
                                PhanHoiDuyet = s.PhanHoiDuyet,
                                NgayGui = ngayGuiStr,
                                NgayDuyet = ngayDuyetStr
                            });
                        }
                    }
                    return map;
                });

            model.ShiftSwapDetailsByPhanCa = swappedShiftsDict;

            // model.DanhSachPhanCa vẫn giữ cho tuần hiện tại để phục vụ ma trận tuần
            model.DanhSachPhanCa = allGridPhanCas
                .Where(p => p.NgayLamViec >= weekStart && p.NgayLamViec <= weekEnd)
                .ToList();

            // 5. Thêm nhân viên đã nghỉ nhưng còn ca trong tuần vào ma trận tuần
            // Tối ưu: Tái sử dụng p.NhanVien đã nạp sẵn trong model.DanhSachPhanCa, triệt tiêu query lại CSDL
            var knownEmpIds = model.DanhSachNhanVien.Select(n => n.MaNhanVien).ToHashSet();
            var extraShiftEmps = model.DanhSachPhanCa
                .Where(p => p.NhanVien != null && !knownEmpIds.Contains(p.MaNhanVien))
                .Select(p => p.NhanVien!)
                .DistinctBy(n => n.MaNhanVien)
                .ToList();

            var matrixEmps = model.DanhSachNhanVien
                .Concat(extraShiftEmps)
                .OrderBy(n => n.Ten).ThenBy(n => n.Ho)
                .ToList();

            // Tải danh sách ca trực hôm nay:
            // Tối ưu: Nếu hôm nay nằm trong lưới 42 ngày và không lọc ca cụ thể,
            // tái sử dụng trực tiếp allGridPhanCas từ bộ nhớ để triệt tiêu query thừa.
            if ((!caId.HasValue || caId.Value <= 0) && today >= gridStart && today <= gridEnd)
            {
                model.CaTrucHomNay = allGridPhanCas.Where(p => p.NgayLamViec == today).ToList();
            }
            else
            {
                model.CaTrucHomNay = await this.SearchDataAsync($"phanca:today:{today:yyyyMMdd}:scope:{phamViPhongBanId}", () =>
                {
                    var homNayQuery = _context.PhanCas.AsNoTracking()
                        .AsSplitQuery()
                        .Include(p => p.NhanVien).ThenInclude(n => n!.PhongBan)
                        .Include(p => p.NhanVien).ThenInclude(n => n!.ChucVu)
                        .Include(p => p.CaLamViec)
                        .Include(p => p.ChamCong)
                        .Where(p => p.TrangThai != "DA_HUY" && p.NgayLamViec == today);

                    if (phamViPhongBanId.HasValue)
                    {
                        homNayQuery = homNayQuery.Where(p => p.NhanVien != null && p.NhanVien.MaPhongBan == phamViPhongBanId.Value);
                    }

                    return homNayQuery.ToListAsync();
                });
            }

            // 6. Tính toán thống kê Bento
            model.TongSoCa = model.DanhSachPhanCa.Count;
            model.TongNhanVien = model.DanhSachNhanVien.Count;
            model.SoNhanVienDuocPhan = model.DanhSachPhanCa.Select(p => p.MaNhanVien).Distinct().Count();
            model.TongGioOtTuan = model.DanhSachPhanCa.Where(p => p.TrangThai != "DA_HUY").Sum(p => p.GioTangCaDuKien);

            // 7. Xây dựng 42 ngày cho Cuốn Lịch (Calendar Notebook) kèm lịch Âm Việt Nam & Ngày lễ / Nghỉ bù
            model.CanManageHolidays = User.IsInRole("Admin") || User.IsInRole("HR");
            var gridHolidays = await _holidayService.GetHolidaysInRangeAsync(gridStart, gridStart.AddDays(41));

            for (int i = 0; i < 42; i++)
            {
                var day = gridStart.AddDays(i);
                var dayShifts = allGridPhanCas.Where(p => p.NgayLamViec == day).ToList();
                var expiredCount = dayShifts.Count(p => p.NhanVien != null && !ContractAttendancePolicy.HasValidContractOn(p.NhanVien, day));
                var hasContractIssue = expiredCount > 0;
                var lunar = VietnamLunarCalendar.FromSolar(day);
                gridHolidays.TryGetValue(day, out var holiday);

                model.CalendarDays.Add(new CalendarDaySummary
                {
                    Date = day,
                    // Gom theo MaCa chứ không dò chuỗi tên ca: ca thứ tư trở đi
                    // (Ca Hành Chính) phải có ô đếm riêng thay vì rơi mất.
                    SoLuotTheoCa = dayShifts
                        .GroupBy(p => p.MaCa)
                        .ToDictionary(g => g.Key, g => g.Count()),
                    IsOtherMonth = day.Month != model.Month,
                    IsToday = day == today,
                    IsWeekend = day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday,
                    IsPast = day < today,
                    IsSelected = day == model.SelectedDate,
                    HasContractIssue = hasContractIssue,
                    ExpiredContractCount = expiredCount,
                    LunarShortLabel = lunar.ToShortLabel(),
                    LunarFullLabel = lunar.ToFullLabel(),
                    IsLunarMonthStart = lunar.Day == 1,
                    HolidayName = holiday?.TenNgayLe,
                    HolidayType = holiday?.LoaiNgay,
                    HolidayScope = holiday?.PhamViApDung,
                    HolidayCalendarSystem = holiday?.HeLich,
                    HolidayNote = holiday?.GhiChu,
                    AppliesPayrollHoliday = holiday is { DangHieuLuc: true, ApDungHeSoLe: true }
                });
            }

            // 8. Xây dựng SelectedAgenda cho ngày được chọn
            var avatarColors = new[] { "#1E3A8A", "#D97706", "#059669", "#7C3AED", "#DB2777", "#2563EB", "#0891B2" };
            var selectedDayShifts = allGridPhanCas.Where(p => p.NgayLamViec == model.SelectedDate).ToList();

            model.SelectedAgenda = new AgendaDay { Date = model.SelectedDate };
            foreach (var ca in model.DanhSachCa)
            {
                var shiftGroup = new AgendaShiftGroup
                {
                    MaCa = ca.MaCa,
                    TenCa = ca.TenCa,
                    Gio = $"{ca.GioBatDau:HH\\:mm} - {ca.GioKetThuc:HH\\:mm}",
                    // Sắc thái lấy từ danh mục ca, không dò tên: ca hành chính
                    // không có "Sáng"/"Chiều"/"Đêm" trong tên nên cách dò cũ
                    // luôn gán nhầm cho nó màu ca đêm.
                    SacThai = ca.SacThaiCa,
                    LoaiCa = ca.LoaiCa,
                    QuaDem = ca.QuaDem
                };

                var assignedInCa = selectedDayShifts.Where(p => p.MaCa == ca.MaCa).ToList();
                foreach (var p in assignedInCa)
                {
                    var emp = p.NhanVien;
                    var hasValidContract = emp != null && ContractAttendancePolicy.HasValidContractOn(emp, model.SelectedDate);
                    var hasSwaps = swappedShiftsDict.TryGetValue(p.MaPhanCa, out var swapList) && swapList.Count > 0;
                    var isSwapped = hasSwaps && swapList!.Any(x => x.TrangThai == "DA_DUYET");
                    var swapNote = hasSwaps ? swapList![0].TomTat : null;
                    shiftGroup.Employees.Add(new AgendaEmployeeItem
                    {
                        MaPhanCa = p.MaPhanCa,
                        MaNhanVien = p.MaNhanVien,
                        HoTen = emp != null ? $"{emp.Ho} {emp.Ten}".Trim() : $"NV #{p.MaNhanVien}",
                        TenChucVu = emp?.ChucVu?.TenChucVu ?? "Nhân viên",
                        TenPhongBan = emp?.PhongBan?.TenPhongBan ?? "Khách sạn",
                        AvatarColor = avatarColors[Math.Abs(p.MaNhanVien.GetHashCode()) % avatarColors.Length],
                        HasActiveContract = hasValidContract,
                        DisabledReason = !hasValidContract ? $"Nhân viên {emp?.HoTen} có hợp đồng hết hạn / chưa có hiệu lực vào ngày {model.SelectedDate:dd/MM/yyyy}." : null,
                        GioTangCaDuKien = p.GioTangCaDuKien,
                        GhiChuOt = p.GhiChuOt,
                        DaDoiCa = isSwapped,
                        ThongTinDoiCa = swapNote
                    });
                }

                model.SelectedAgenda.Shifts.Add(shiftGroup);
            }

            // 8b. Đối chiếu định biên tối thiểu theo chức vụ (PRD 3.5).
            // Mức nền nằm ở dinh_bien_ca; ngày đang xem có thể có dòng riêng ở
            // dinh_bien_ngay đè lên. Ô không có dòng riêng thì vẫn theo mức nền.
            //
            // Hai bảng này được mở rộng dần qua nhiều migration (20261020 tạo bảng,
            // 20261021 thêm mức theo ngày, 20261026 thêm chiều bộ phận). CSDL cloud
            // có thể chậm hơn code một nhịp, nên cả hai lần đọc đều chịu được trường
            // hợp cột/bảng chưa có: khi đó bỏ qua phần thiếu và vẫn hiển thị được
            // lịch, thay vì ném lỗi làm sập cả màn phân ca.
            var dinhBienTheoCa = await DocDinhBienCaAsync();
            var dinhBienNgayTheoCa = await DocDinhBienNgayAsync(model.SelectedDate);

            // Đếm người đã xếp theo bộ ba (ca, chức vụ, bộ phận) — khớp đúng khoá của
            // bảng định biên. Đếm theo chức vụ không thôi thì dòng "Giám Sát Ca" của
            // bộ phận Bếp sẽ cộng cả người của bộ phận Ẩm thực vào.
            var soNguoiTheoODinhBien = selectedDayShifts
                .Where(p => p.TrangThai != "VANG_MAT" && p.NhanVien?.MaChucVu != null)
                .GroupBy(p => (p.MaCa, MaChucVu: p.NhanVien!.MaChucVu!.Value, p.NhanVien.MaPhongBan))
                .ToDictionary(g => g.Key, g => g.Count());

            var allChucVus = await this.SearchDataAsync("phanca:positions", () =>
                _context.ChucVus.AsNoTracking().Include(c => c.PhongBan).OrderBy(c => c.TenChucVu).ToListAsync());
            var allChucVuById = allChucVus.ToDictionary(c => c.MaChucVu);

            // Chỉ định biên cho 3 ca trực xoay 24/7 (Sáng, Chiều, Đêm), loại bỏ ca hành chính
            var danhSachCaDinhBien = model.DanhSachCa
                .Where(c => c.LoaiCa != ShiftWorkModes.HANH_CHINH)
                .OrderBy(c => c.GioBatDau)
                .ToList();
            var caXoayIds = danhSachCaDinhBien.Select(c => c.MaCa).ToHashSet();

            foreach (var shiftGroup in model.SelectedAgenda.Shifts)
            {
                // Bỏ qua ca hành chính — định biên 24/7 chỉ áp dụng cho 3 ca trực xoay (Sáng, Chiều, Đêm)
                if (shiftGroup.LoaiCa == ShiftWorkModes.HANH_CHINH)
                {
                    continue;
                }

                var mucNenCuaCa = dinhBienTheoCa
                    .Where(d => d.MaCa == shiftGroup.MaCa
                        && (!allChucVuById.TryGetValue(d.MaChucVu, out var cvNen)
                            || StaffingNormPolicy.ValidatePositionWorkMode(cvNen.CheDoLamViec, cvNen.TenChucVu).IsValid))
                    .ToList();
                var mucNgayCuaCa = dinhBienNgayTheoCa
                    .Where(d => d.MaCa == shiftGroup.MaCa
                        && (!allChucVuById.TryGetValue(d.MaChucVu, out var cvNgay)
                            || StaffingNormPolicy.ValidatePositionWorkMode(cvNgay.CheDoLamViec, cvNgay.TenChucVu).IsValid))
                    .ToList();

                // Chuẩn hóa bộ phận cho chức vụ gắn cứng bộ phận (legacy ma_phong_ban = NULL → cv.MaPhongBan)
                // và ưu tiên dòng khớp chính xác bộ phận trước khi fallback về NULL.
                var normalizedKeys = mucNgayCuaCa
                    .Select(d => (d.MaChucVu, MaPhongBan: allChucVuById.TryGetValue(d.MaChucVu, out var cv) && cv.MaPhongBan.HasValue ? cv.MaPhongBan : d.MaPhongBan))
                    .Concat(mucNenCuaCa.Select(d => (d.MaChucVu, MaPhongBan: allChucVuById.TryGetValue(d.MaChucVu, out var cv) && cv.MaPhongBan.HasValue ? cv.MaPhongBan : d.MaPhongBan)))
                    .Distinct()
                    .ToList();

                var mucHieuLuc = new List<(int MaChucVu, int? MaPhongBan, int SoNguoiToiThieu, ChucVu? ChucVu, PhongBan? PhongBan, bool LaMucRiengNgay)>();
                foreach (var (maChucVu, normDept) in normalizedKeys)
                {
                    allChucVuById.TryGetValue(maChucVu, out var cvInfo);
                    var isDeptOwned = cvInfo?.MaPhongBan.HasValue == true && normDept == cvInfo.MaPhongBan;

                    var dayRow = mucNgayCuaCa.FirstOrDefault(d => d.MaChucVu == maChucVu && d.MaPhongBan == normDept)
                        ?? (isDeptOwned ? mucNgayCuaCa.FirstOrDefault(d => d.MaChucVu == maChucVu && d.MaPhongBan == null) : null);
                    var baseRow = mucNenCuaCa.FirstOrDefault(d => d.MaChucVu == maChucVu && d.MaPhongBan == normDept)
                        ?? (isDeptOwned ? mucNenCuaCa.FirstOrDefault(d => d.MaChucVu == maChucVu && d.MaPhongBan == null) : null);

                    var required = dayRow?.SoNguoiToiThieu ?? baseRow?.SoNguoiToiThieu ?? 0;
                    if (required <= 0) continue;

                    var pb = dayRow?.PhongBan ?? baseRow?.PhongBan ?? cvInfo?.PhongBan;
                    mucHieuLuc.Add((maChucVu, normDept, required, cvInfo ?? dayRow?.ChucVu ?? baseRow?.ChucVu, pb, dayRow != null));
                }

                // PHẠM VI BỘ PHẬN: Quản lý chỉ nhận cảnh báo định biên của các chức vụ
                // thuộc bộ phận mình. Nếu không lọc, Quản lý Bếp sẽ thấy cảnh báo thiếu
                // nhân sự Lễ tân / Buồng phòng (vì lịch đã lọc không có người các bộ phận đó).
                if (phamViPhongBanId.HasValue)
                {
                    var inScopeChucVuIds = model.DanhSachNhanVien
                        .Where(n => n.MaChucVu.HasValue)
                        .Select(n => n.MaChucVu!.Value)
                        .ToHashSet();

                    mucHieuLuc = mucHieuLuc.Where(d =>
                        (d.MaPhongBan.HasValue && d.MaPhongBan.Value == phamViPhongBanId.Value) ||
                        (!d.MaPhongBan.HasValue && d.ChucVu?.MaPhongBan == phamViPhongBanId.Value) ||
                        (!d.MaPhongBan.HasValue && d.ChucVu?.MaPhongBan == null && inScopeChucVuIds.Contains(d.MaChucVu))
                    ).ToList();
                }

                if (mucHieuLuc.Count == 0)
                {
                    continue;
                }

                foreach (var dinhBien in mucHieuLuc
                    .OrderBy(d => d.ChucVu?.TenChucVu)
                    .ThenBy(d => d.PhongBan?.TenPhongBan))
                {
                    // Đếm số người hiện có:
                    // - Định biên cụ thể bộ phận (dinhBien.MaPhongBan.HasValue): đếm nhân viên thuộc bộ phận đó.
                    // - Định biên dùng chung mọi bộ phận (!dinhBien.MaPhongBan.HasValue): đếm tất cả nhân sự có chức vụ này trong ca.
                    var soNguoiHienCo = selectedDayShifts.Count(p =>
                        p.MaCa == shiftGroup.MaCa
                        && p.TrangThai != "VANG_MAT"
                        && p.NhanVien?.MaChucVu == dinhBien.MaChucVu
                        && (!dinhBien.MaPhongBan.HasValue || (p.NhanVien.MaPhongBan ?? p.NhanVien.ChucVu?.MaPhongBan) == dinhBien.MaPhongBan.Value));

                    shiftGroup.DinhBien.Add(new DinhBienCheckItem
                    {
                        MaChucVu = dinhBien.MaChucVu,
                        TenChucVu = dinhBien.ChucVu?.TenChucVu ?? $"Chức vụ #{dinhBien.MaChucVu}",
                        MaPhongBan = dinhBien.MaPhongBan,
                        TenPhongBan = dinhBien.PhongBan?.TenPhongBan ?? string.Empty,
                        SoNguoiToiThieu = dinhBien.SoNguoiToiThieu,
                        SoNguoiHienCo = soNguoiHienCo,
                        LaMucRiengNgay = dinhBien.LaMucRiengNgay
                    });
                }
            }

            model.TongCaThieuDinhBien = model.SelectedAgenda.Shifts
                .Where(s => s.LoaiCa != ShiftWorkModes.HANH_CHINH)
                .Count(s => s.ThieuDinhBien);

            // 8c. Dữ liệu cho popup cấu hình định biên (PRD 3.5).
            // Chỉ đưa vào các chức danh làm việc theo chế độ Ca xoay 24/7 (loại bỏ hoàn toàn
            // các chức danh Giờ hành chính như BOD, HR & ACC, IT Support để đồng bộ với 3 ca xoay).
            var chucVus = allChucVus
                .Where(c => StaffingNormPolicy.ValidatePositionWorkMode(c.CheDoLamViec, c.TenChucVu).IsValid)
                .Where(c => !phamViPhongBanId.HasValue || c.MaPhongBan == null || c.MaPhongBan == phamViPhongBanId.Value)
                .ToList();

            // Bộ phận thực tế của từng chức danh dùng chung, suy từ nhân sự đang làm việc giữ
            // chức danh đó. Tái sử dụng qua bộ đệm SearchListCache.
            var allSharedPositionDepts = await this.SearchDataAsync("phanca:shared-position-depts:active", () =>
                _context.NhanViens.AsNoTracking()
                    .Where(n => n.TrangThai == "DANG_LAM" && n.MaChucVu.HasValue && n.MaPhongBan.HasValue)
                    .Select(n => new SharedPositionDept(n.MaChucVu!.Value, n.MaPhongBan!.Value, n.PhongBan!.TenPhongBan))
                    .Distinct()
                    .ToListAsync());

            var phongBanTheoChucVuDungChung = phamViPhongBanId.HasValue
                ? allSharedPositionDepts.Where(n => n.MaPhongBan == phamViPhongBanId.Value).ToList()
                : allSharedPositionDepts;

            // Dùng lại danh mục đã nạp ở bước 2 (đã co theo phạm vi) thay vì truy vấn
            // lại toàn bộ bảng — truy vấn lại là đường vòng đưa danh sách đầy đủ trở
            // về popup định biên của Quản lý.
            var danhSachPhongBan = model.DanhSachPhongBan;

            var rowDefs = new List<(int MaChucVu, int? MaPhongBan, string TenChucVu, string TenPhongBan)>();

            foreach (var cv in chucVus)
            {
                if (cv.MaPhongBan.HasValue)
                {
                    rowDefs.Add((cv.MaChucVu, cv.MaPhongBan, cv.TenChucVu, cv.PhongBan?.TenPhongBan ?? "Khách sạn"));
                    continue;
                }

                // Chức danh dùng chung: một dòng cho mỗi bộ phận đang có người giữ.
                var phongBansCuaChucVu = phongBanTheoChucVuDungChung
                    .Where(p => p.MaChucVu == cv.MaChucVu)
                    .OrderBy(p => p.TenPhongBan)
                    .ToList();

                if (phamViPhongBanId.HasValue)
                {
                    // Với Quản lý: chỉ định biên cho chính bộ phận của mình.
                    var pbManager = phongBansCuaChucVu.FirstOrDefault(p => p.MaPhongBan == phamViPhongBanId.Value);
                    var tenPb = pbManager?.TenPhongBan ?? model.TenPhamViPhongBan ?? "Bộ phận của bạn";
                    rowDefs.Add((cv.MaChucVu, phamViPhongBanId.Value, cv.TenChucVu, tenPb));
                    continue;
                }

                foreach (var pb in phongBansCuaChucVu)
                {
                    rowDefs.Add((cv.MaChucVu, pb.MaPhongBan, cv.TenChucVu, pb.TenPhongBan ?? "Khách sạn"));
                }

                // Dòng dùng chung: chỉ dành cho Admin/HR khi đã có mức nền/mức ngày đặt ở khoá NULL,
                // hoặc khi chức danh chưa gắn được với bộ phận nào (dữ liệu trống) —
                // nếu bỏ đi thì định biên cũ trở nên vô hình, không sửa được nữa.
                var coMucDungChung = dinhBienTheoCa.Any(d => d.MaChucVu == cv.MaChucVu && d.MaPhongBan == null)
                    || dinhBienNgayTheoCa.Any(d => d.MaChucVu == cv.MaChucVu && d.MaPhongBan == null);

                if (coMucDungChung || phongBansCuaChucVu.Count == 0)
                {
                    rowDefs.Add((cv.MaChucVu, null, cv.TenChucVu, "Dùng chung mọi bộ phận"));
                }
            }

            var dowNames = new[] { "Thứ 2", "Thứ 3", "Thứ 4", "Thứ 5", "Thứ 6", "Thứ 7", "Chủ nhật" };
            var allDinhBienNgayRowsInWeek = await this.SearchDataAsync($"phanca:dinhbien:override-rows:{weekStart:yyyyMMdd}:{weekEnd:yyyyMMdd}", () =>
                _context.DinhBienNgays.AsNoTracking()
                    .Where(d => d.Ngay >= weekStart && d.Ngay <= weekEnd)
                    .ToListAsync());
            var daysWithOverride = allDinhBienNgayRowsInWeek.Select(d => d.Ngay).ToHashSet();

            // Tính tổng số vị trí thiếu định biên trên CẢ TUẦN (7 ngày) đồng bộ 1-1 với PublishWeekAsync
            var weekShortages = new List<string>();
            var scopedWeekShortages = new List<string>();
            var scopedWeekMissingHeads = 0;
            if (dinhBienTheoCa.Count > 0 || allDinhBienNgayRowsInWeek.Count > 0)
            {
                var weekShiftsWholeHotel = model.SelectedPhongBanId.HasValue || isManager
                    ? await _context.PhanCas.AsNoTracking()
                        .Include(p => p.NhanVien)
                        .Where(p => p.NgayLamViec >= weekStart && p.NgayLamViec <= weekEnd && p.TrangThai != "DA_HUY" && p.TrangThai != "VANG_MAT")
                        .ToListAsync()
                    : allGridPhanCas.Where(p => p.NgayLamViec >= weekStart && p.NgayLamViec <= weekEnd && p.TrangThai != "DA_HUY" && p.TrangThai != "VANG_MAT").ToList();

                var scheduledBySlotWeek = weekShiftsWholeHotel
                    .Where(s => s.NhanVien?.MaChucVu != null)
                    .GroupBy(s => (s.NgayLamViec, s.MaCa, MaChucVu: s.NhanVien!.MaChucVu!.Value, MaPhongBan: s.NhanVien.MaPhongBan))
                    .ToDictionary(g => g.Key, g => g.Select(x => x.MaNhanVien).Distinct().Count());

                var caNameById = model.DanhSachCa.ToDictionary(c => c.MaCa, c => c.TenCa);
                var scopedChucVuIds = phamViPhongBanId.HasValue
                    ? model.DanhSachNhanVien.Where(n => n.MaChucVu.HasValue).Select(n => n.MaChucVu!.Value).ToHashSet()
                    : new HashSet<int>();

                for (int i = 0; i < 7; i++)
                {
                    var d = weekStart.AddDays(i);
                    var dayOverrides = allDinhBienNgayRowsInWeek
                        .Where(x => x.Ngay == d && caXoayIds.Contains(x.MaCa))
                        .ToList();
                    var keys = dinhBienTheoCa
                        .Where(b => caXoayIds.Contains(b.MaCa))
                        .Select(b => (b.MaCa, b.MaChucVu, MaPhongBan: allChucVuById.TryGetValue(b.MaChucVu, out var cv) && cv.MaPhongBan.HasValue ? cv.MaPhongBan : b.MaPhongBan))
                        .Concat(dayOverrides.Select(o => (o.MaCa, o.MaChucVu, MaPhongBan: allChucVuById.TryGetValue(o.MaChucVu, out var cv) && cv.MaPhongBan.HasValue ? cv.MaPhongBan : o.MaPhongBan)))
                        .Distinct();

                    foreach (var (maCa, maChucVu, maPhongBan) in keys)
                    {
                        var cvInfo = allChucVuById.GetValueOrDefault(maChucVu);
                        if (cvInfo != null && !StaffingNormPolicy.ValidatePositionWorkMode(cvInfo.CheDoLamViec, cvInfo.TenChucVu).IsValid)
                        {
                            continue;
                        }

                        var isDeptOwned = cvInfo?.MaPhongBan.HasValue == true && maPhongBan == cvInfo.MaPhongBan;
                        var dayOv = dayOverrides.FirstOrDefault(o => o.MaCa == maCa && o.MaChucVu == maChucVu && o.MaPhongBan == maPhongBan)
                            ?? (isDeptOwned ? dayOverrides.FirstOrDefault(o => o.MaCa == maCa && o.MaChucVu == maChucVu && o.MaPhongBan == null) : null);
                        var baseN = dinhBienTheoCa.FirstOrDefault(b => b.MaCa == maCa && b.MaChucVu == maChucVu && b.MaPhongBan == maPhongBan)
                            ?? (isDeptOwned ? dinhBienTheoCa.FirstOrDefault(b => b.MaCa == maCa && b.MaChucVu == maChucVu && b.MaPhongBan == null) : null);
                        var required = dayOv?.SoNguoiToiThieu ?? baseN?.SoNguoiToiThieu ?? 0;
                        if (required <= 0) continue;

                        var actual = maPhongBan.HasValue
                            ? scheduledBySlotWeek.GetValueOrDefault((d, maCa, maChucVu, maPhongBan))
                            : scheduledBySlotWeek.Where(kv => kv.Key.NgayLamViec == d && kv.Key.MaCa == maCa && kv.Key.MaChucVu == maChucVu).Sum(kv => kv.Value);

                        if (actual < required)
                        {
                            var tenCa = caNameById.GetValueOrDefault(maCa, $"Ca #{maCa}");
                            var tenCv = cvInfo?.TenChucVu ?? $"CV #{maChucVu}";
                            var label = $"{d:dd/MM} · {tenCa} · {tenCv}: {actual}/{required} người";
                            weekShortages.Add(label);

                            var effectiveDept = maPhongBan ?? cvInfo?.MaPhongBan;
                            var inScope = !phamViPhongBanId.HasValue
                                || effectiveDept == phamViPhongBanId.Value
                                || (!maPhongBan.HasValue && cvInfo?.MaPhongBan == null && scopedChucVuIds.Contains(maChucVu));
                            if (inScope)
                            {
                                scopedWeekShortages.Add(label);
                                scopedWeekMissingHeads += (required - actual);
                            }
                        }
                    }
                }
            }
            model.TongViTriThieuDinhBienTuan = weekShortages.Count;
            model.TongLuotNguoiThieuDinhBienTuan = scopedWeekMissingHeads;
            model.DanhSachThieuDinhBienTuan = weekShortages;
            model.DanhSachThieuDinhBienPhamViTuan = scopedWeekShortages;

            // Đối chiếu các sự kiện trong tuần chưa xếp đủ ca/nhân sự (đồng bộ 1-1 với PublishWeekAsync)
            var weekStartUtc = HotelEventRules.ToUtc(weekStart.ToDateTime(TimeOnly.MinValue));
            var weekEndUtc = HotelEventRules.ToUtc(weekStart.AddDays(7).ToDateTime(TimeOnly.MinValue));
            var activeWeekEvents = await _context.DuAns.AsNoTracking()
                .Include(d => d.NhuCaus)
                .Include(d => d.PhanCongs)
                .Where(d => d.TrangThai != "HUY" && d.TrangThai != "HOAN_THANH" &&
                            d.NgayBatDau < weekEndUtc && d.NgayKetThuc > weekStartUtc)
                .OrderBy(d => d.NgayBatDau)
                .ToListAsync();

            var eventGaps = new List<EventStaffingGapItem>();
            foreach (var ev in activeWeekEvents)
            {
                var activeNeeds = ev.NhuCaus.Any(n => !n.LaMau)
                    ? ev.NhuCaus.Where(n => !n.LaMau)
                    : ev.NhuCaus;
                var requiredCount = activeNeeds.Sum(n => n.SoNguoi);
                var assignedCount = ev.PhanCongs
                    .Where(p => p.TrangThaiThamGia != "HUY_PHAN_CONG" && (!ev.TinhTheoGio || p.MaPhanCa.HasValue))
                    .Select(p => p.MaNhanVien)
                    .Distinct()
                    .Count();

                var startVn = ev.NgayBatDau.ToOffset(ShiftSchedulingPolicy.VietnamOffset);
                var gapMsg = StaffingNormPolicy.BuildEventStaffingGap(ev.TenDuAn, startVn, assignedCount, requiredCount);
                if (gapMsg != null)
                {
                    eventGaps.Add(new EventStaffingGapItem
                    {
                        MaDuAn = ev.MaDuAn,
                        TenDuAn = ev.TenDuAn,
                        NgayGio = startVn.ToString("dd/MM HH:mm"),
                        DaPhan = assignedCount,
                        CanThiet = requiredCount,
                        ThongDiep = gapMsg
                    });
                }
            }
            model.DanhSachSuKienThieuCaTuan = eventGaps;

            var eventCountsByDay = await LoadEventCountsInRangeAsync(weekStart, weekEnd);
            var eventsOnSelectedDate = await LoadEventsForDateAsync(model.SelectedDate);

            var weekDayOptions = new List<DinhBienDayOption>();
            for (int i = 0; i < 7; i++)
            {
                var d = weekStart.AddDays(i);
                weekDayOptions.Add(new DinhBienDayOption
                {
                    Date = d,
                    DayName = dowNames[i],
                    FormattedDate = d.ToString("dd/MM"),
                    IsSelected = d == model.SelectedDate,
                    HasCustomQuota = daysWithOverride.Contains(d),
                    EventCount = eventCountsByDay.GetValueOrDefault(d)
                });
            }

            // CHỈ HR VÀ ADMIN MỚI CÓ QUYỀN SỬA ĐỊNH BIÊN CA. QUẢN LÝ BỘ PHẬN CHỈ ĐƯỢC XEM.
            var isHrOrAdmin = !User.IsInRole("Manager") && (User.IsInRole("Admin") || User.IsInRole("HR"));

            var baseNormTuples = dinhBienTheoCa
                .Select(d => (d.MaCa, d.MaChucVu, d.MaPhongBan, d.SoNguoiToiThieu))
                .ToList();
            var dayNormTuples = dinhBienNgayTheoCa
                .Select(d => (d.MaCa, d.MaChucVu, d.MaPhongBan, d.SoNguoiToiThieu))
                .ToList();
            var eligibleEmpsOnSelectedDate = model.DanhSachNhanVien
                .Where(n => n.MaChucVu.HasValue && ContractAttendancePolicy.HasValidContractOn(n, model.SelectedDate))
                .ToList();

            model.DinhBien = new DinhBienModalViewModel
            {
                Ngay = model.SelectedDate,
                WeekStart = weekStart,
                WeekEnd = weekEnd,
                WeekDays = weekDayOptions,
                EventsOnSelectedDate = eventsOnSelectedDate,
                DanhSachCa = danhSachCaDinhBien,
                DanhSachPhongBan = danhSachPhongBan,
                ReturnWeek = weekStart.ToString("yyyy-MM-dd"),
                CoQuyenSua = isHrOrAdmin,
                Rows = rowDefs.Select(r =>
                {
                    var isDeptOwned = allChucVuById.TryGetValue(r.MaChucVu, out var cvRow)
                        && cvRow.MaPhongBan.HasValue
                        && r.MaPhongBan == cvRow.MaPhongBan;
                    return new DinhBienMatrixRow
                    {
                        MaChucVu = r.MaChucVu,
                        MaPhongBan = r.MaPhongBan,
                        TenChucVu = r.TenChucVu,
                        TenPhongBan = r.TenPhongBan,
                        MucNenTheoCa = BuildNormMapForRow(baseNormTuples, r.MaChucVu, r.MaPhongBan, isDeptOwned, caXoayIds),
                        MucNgayTheoCa = BuildNormMapForRow(dayNormTuples, r.MaChucVu, r.MaPhongBan, isDeptOwned, caXoayIds),
                        HienCoTheoCa = selectedDayShifts
                            .Where(p => caXoayIds.Contains(p.MaCa)
                                && p.TrangThai != "VANG_MAT" && p.TrangThai != "DA_HUY"
                                && p.NhanVien?.MaChucVu == r.MaChucVu
                                && (!r.MaPhongBan.HasValue || (p.NhanVien.MaPhongBan ?? p.NhanVien.ChucVu?.MaPhongBan) == r.MaPhongBan.Value))
                            .GroupBy(p => p.MaCa)
                            .ToDictionary(g => g.Key, g => g.Count()),
                        QuanSoKhaDung = eligibleEmpsOnSelectedDate.Count(e =>
                            e.MaChucVu == r.MaChucVu
                            && (!r.MaPhongBan.HasValue || (e.MaPhongBan ?? e.ChucVu?.MaPhongBan) == r.MaPhongBan.Value))
                    };
                }).ToList()
            };

            // 9. Xây dựng ma trận tuần (Weekly Matrix Rows)
            foreach (var emp in matrixEmps)
            {
                var hasActiveContract = ContractAttendancePolicy.HasValidContractDuring(emp, weekStart, weekEnd);
                var row = new PhanCaMatrixRow
                {
                    MaNhanVien = emp.MaNhanVien,
                    MaPhongBan = emp.MaPhongBan ?? 0,
                    HoTen = $"{emp.Ho} {emp.Ten}".Trim(),
                    TenPhongBan = emp.PhongBan?.TenPhongBan ?? "Khách sạn",
                    TenChucVu = emp.ChucVu?.TenChucVu ?? "Nhân viên",
                    AvatarColor = avatarColors[Math.Abs(emp.MaNhanVien.GetHashCode()) % avatarColors.Length],
                    HasActiveContract = hasActiveContract
                };

                for (int i = 0; i < 7; i++)
                {
                    var currentDate = weekStart.AddDays(i);
                    var isPast = currentDate < today;
                    var hasContractOnDate = ContractAttendancePolicy.HasValidContractOn(emp, currentDate);
                    var canAssign = User.HasPermission(PermissionCodes.AssignShifts) && !isPast && hasContractOnDate;

                    var cell = new PhanCaDayCell
                    {
                        Date = currentDate,
                        DayOfWeekName = GetDayOfWeekName(currentDate.DayOfWeek),
                        IsToday = currentDate == today,
                        CanAssign = canAssign,
                        DisabledReason = !hasContractOnDate
                            ? $"Nhân viên {row.HoTen} không có hợp đồng lao động có hiệu lực vào ngày {currentDate:dd/MM/yyyy} (hợp đồng đã hết hạn hoặc chưa ký). Vui lòng gia hạn hợp đồng."
                            : (isPast ? $"Ngày {currentDate:dd/MM/yyyy} trong quá khứ (Đã khóa)" : null),
                        Shifts = model.DanhSachPhanCa
                            .Where(p => p.MaNhanVien == emp.MaNhanVien && p.NgayLamViec == currentDate)
                            .Select(p =>
                            {
                                var hasShiftSwaps = swappedShiftsDict.TryGetValue(p.MaPhanCa, out var shiftSwapList) && shiftSwapList.Count > 0;
                                var isShiftSwapped = hasShiftSwaps && shiftSwapList!.Any(x => x.TrangThai == "DA_DUYET");
                                var hasOpenSwap = hasShiftSwaps && shiftSwapList!.Any(x => x.TrangThai == "CHO_DUYET" || x.TrangThai == "CHO_NGUOI_NHAN");
                                var shiftSwapNote = hasShiftSwaps ? shiftSwapList![0].TomTat : null;
                                return new PhanCaItemDto
                                {
                                    MaPhanCa = p.MaPhanCa,
                                    MaCa = p.MaCa,
                                    TenCa = p.CaLamViec?.TenCa ?? "Ca",
                                    GioBatDau = p.CaLamViec?.GioBatDau ?? TimeOnly.MinValue,
                                    GioKetThuc = p.CaLamViec?.GioKetThuc ?? TimeOnly.MinValue,
                                    QuaDem = p.CaLamViec?.QuaDem ?? false,
                                    LoaiCa = p.CaLamViec?.LoaiCa ?? ShiftWorkModes.XOAY_CA,
                                    SacThai = p.CaLamViec?.SacThaiCa ?? "morning",
                                    TrangThai = p.TrangThai,
                                    HasAttendance = p.ChamCong != null,
                                    IsCheckedIn = p.ChamCong != null && p.ChamCong.GioCheckIn.HasValue,
                                    GioTangCaDuKien = p.GioTangCaDuKien,
                                    GhiChuOt = p.GhiChuOt,
                                    DaDoiCa = isShiftSwapped,
                                    CoYeuCauDoiCaDangMo = hasOpenSwap,
                                    SoGiaoDichDoiCa = hasShiftSwaps ? shiftSwapList!.Count : 0,
                                    ThongTinDoiCa = shiftSwapNote
                                };
                            }).ToList()
                    };
                    row.Days.Add(cell);
                }

                model.Rows.Add(row);
            }

            try
            {
                var actor = await EventActorAsync();
                if (actor != null)
                {
                    model.CanViewEventDemand = User.HasPermission(PermissionCodes.ManageHotelEvents);
                    model.CanPublishWeek = actor.CanPublishSchedules;
                    if (model.CanViewEventDemand)
                    {
                        model.EventDemand = (await _events.ListAsync(actor,
                            HotelEventRules.ToUtc(weekStart.ToDateTime(TimeOnly.MinValue)),
                            HotelEventRules.ToUtc(weekStart.AddDays(7).ToDateTime(TimeOnly.MinValue))))
                            .Where(e => e.TinhTheoGio && e.TrangThai != "HUY").ToList();
                    }
                    model.PublishedWeek = await _events.PublishedWeekAsync(weekStart);
                }
            }
            catch (NpgsqlException ex)
            {
                _logger.LogWarning(ex, "Không thể tải nhu cầu sự kiện và công bố lịch tuần.");
                model.EventDemandUnavailable = true;
                model.CanPublishWeek = false;
            }
            return View(model);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi nạp dữ liệu phân ca cho tuần {WeekStart}.", weekStart);
            TempData["Error"] = "Không thể tải dữ liệu phân ca từ hệ thống CSDL: " + ex.Message;
            return View(model);
        }
    }

    private async Task<EventActor?> EventActorAsync()
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId)) return null;
        return await this.SearchDataAsync($"phanca:actor:{accountId}:events:{User.HasPermission(PermissionCodes.ManageHotelEvents)}:assign:{User.HasPermission(PermissionCodes.AssignShifts)}", async () =>
        {
            var account = await _context.TaiKhoans.AsNoTracking().Include(a => a.VaiTro).Include(a => a.NhanVien)
                .SingleOrDefaultAsync(a => a.MaTaiKhoan == accountId && a.TrangThai);
            var role = account?.VaiTro?.TenVaiTro.ToUpperInvariant() switch
            { "ADMIN" => "Admin", "HR" => "HR", "MANAGER" => "Manager", "IT" => "IT", _ => "" };
            return account?.NhanVien?.TrangThai != "DANG_LAM" || role == "" ? null
                : new EventActor(account.MaNhanVien, account.MaTaiKhoan, role, account.TenDangNhap,
                    User.HasPermission(PermissionCodes.ManageHotelEvents),
                    role != "Manager" && User.HasPermission(PermissionCodes.AssignShifts));
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> PublishWeek(DateOnly weekStart, long version, string? reason)
    {
        var actor = await EventActorAsync();
        if (actor?.CanPublishSchedules != true) return Forbid();
        if (!ModelState.IsValid) return BadRequest();
        try
        {
            await _events.PublishWeekAsync(actor, weekStart, version, reason);
            TempData["Success"] = "Đã công bố lịch tuần chính thức.";
        }
        catch (EventOperationException ex)
        {
            if (ex.Forbidden) return Forbid();
            TempData["Error"] = ex.Message;
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Không thể công bố lịch tuần {WeekStart}.", weekStart);
            TempData["Error"] = "Lịch tuần vừa thay đổi; tải lại trước khi công bố.";
        }
        return RedirectToAction(nameof(Index), new { week = weekStart.ToString("yyyy-MM-dd") });
    }

    /// <summary>
    /// Phân ca mới cho nhân viên (Hỗ trợ phân ca đồng thời cho nhiều nhân sự)
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> Create(CreatePhanCaInputModel input)
    {
        // KHUNG GIỜ PHÂN CA QUẢN LÝ: cổng mở từ 00:00 Thứ Năm đến 15:00 Thứ Bảy
        // hàng tuần (khớp giờ hành chính T2–T7 của HR). Sau 15:00 Thứ Bảy cổng đóng,
        // HR/Admin có 2 giờ rà soát (15:00–17:00 Thứ Bảy) rồi công bố lịch tuần lúc 17:00.
        // Ngoài khung giờ này, chỉ Admin và HR mới có quyền điều phối đột xuất.
        if (GetManagerDepartmentScope().HasValue && !ShiftSchedulingPolicy.IsManagerSchedulingWindowOpen())
        {
            TempData["Error"] = TempData["ErrorMessage"] = $"Cổng phân ca định kỳ dành cho Quản lý chỉ mở {ShiftSchedulingPolicy.ManagerWindowLabel}. Hiện tại cổng đang đóng ({ShiftSchedulingPolicy.ManagerWindowClosedPeriod}). Vui lòng liên hệ Admin hoặc HR nếu cần phân ca đột xuất.";
            if (!string.IsNullOrWhiteSpace(input.ReturnUrl) && Url.IsLocalUrl(input.ReturnUrl))
            {
                return Redirect(input.ReturnUrl);
            }
            return RedirectToAction(nameof(Index), new { week = input.NgayLamViec != default ? input.NgayLamViec.ToString("yyyy-MM-dd") : null });
        }

        var empIds = (input.DanhSachMaNhanVien ?? new List<int>())
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (empIds.Count == 0 && input.MaNhanVien > 0)
        {
            empIds.Add(input.MaNhanVien);
        }

        if (empIds.Count == 0 && Request.HasFormContentType && Request.Form.TryGetValue("DanhSachMaNhanVien", out var formEmpValues))
        {
            foreach (var val in formEmpValues)
            {
                if (int.TryParse(val, out var parsedId) && parsedId > 0)
                {
                    empIds.Add(parsedId);
                }
            }
            empIds = empIds.Distinct().ToList();
        }

        var targetDates = (input.DanhSachNgayLamViec ?? new List<DateOnly>())
            .Where(d => d != default)
            .Distinct()
            .ToList();

        if (targetDates.Count == 0 && input.NgayLamViec != default)
        {
            targetDates.Add(input.NgayLamViec);
        }

        if (targetDates.Count == 0 && Request.HasFormContentType && Request.Form.TryGetValue("DanhSachNgayLamViec", out var formDateValues))
        {
            foreach (var val in formDateValues)
            {
                if (DateOnly.TryParse(val, out var parsedDate) && parsedDate != default)
                {
                    targetDates.Add(parsedDate);
                }
            }
            targetDates = targetDates.Distinct().ToList();
        }

        if (targetDates.Count == 0)
        {
            targetDates.Add(ShiftSchedulingPolicy.VietnamToday());
        }

        if (empIds.Count == 0 || input.MaCa <= 0)
        {
            TempData["Error"] = TempData["ErrorMessage"] = "Vui lòng chọn ít nhất một nhân viên và ca làm việc hợp lệ.";
            return RedirectToAction(nameof(Index), new { week = targetDates.First().ToString("yyyy-MM-dd") });
        }

        try
        {
            var result = await WriteScheduleAsync<IActionResult?>(async () =>
            {
            var ca = await _context.CaLamViecs.FindAsync(input.MaCa);
            if (ca == null)
            {
                TempData["Error"] = TempData["ErrorMessage"] = "Không tìm thấy ca làm việc đã chọn.";
                return RedirectToAction(nameof(Index), new { week = targetDates.First().ToString("yyyy-MM-dd") });
            }

            // QUYỀN CA HÀNH CHÍNH: Quản lý bộ phận không được xếp/sửa/xóa Ca Hành chính — chỉ HR/Admin quản lý.
            var officePermConflict = ShiftSchedulingPolicy.ValidateOfficeShiftPermission(
                ca.LoaiCa, GetManagerDepartmentScope().HasValue);
            if (officePermConflict.HasConflict)
            {
                TempData["Error"] = TempData["ErrorMessage"] = officePermConflict.ThongDiep;
                return RedirectToAction(nameof(Index), new { week = targetDates.First().ToString("yyyy-MM-dd") });
            }

            // Whitelist trạng thái theo CHECK constraint của CSDL (DA_PHAN / HOAN_THANH / VANG_MAT)
            var allowedStatuses = new[] { "DA_PHAN", "HOAN_THANH", "VANG_MAT" };
            var safeStatus = !string.IsNullOrWhiteSpace(input.TrangThai) && allowedStatuses.Contains(input.TrangThai)
                ? input.TrangThai!
                : "DA_PHAN";

            // Lấy thông tin nhân viên kèm hợp đồng để kiểm tra hiệu lực phân ca, và
            // kèm chức vụ để đối chiếu chế độ làm việc với loại ca.
            var employeeMap = await _context.NhanViens
                .Include(n => n.HopDongs)
                .Include(n => n.ChucVu)
                .Where(n => empIds.Contains(n.MaNhanVien))
                .ToDictionaryAsync(n => n.MaNhanVien);

            // PHẠM VI PHÒNG BAN (PRD 3.2): Quản lý chỉ được xếp ca cho nhân sự thuộc
            // bộ phận mình. Admin và HR vẫn xếp được toàn khách sạn vì họ điều phối
            // liên bộ phận khi cao điểm. Lọc ở đây chứ không chỉ ẩn trên giao diện —
            // form có thể bị gửi lại bằng tay hoặc sửa request.
            var managerDeptId = GetManagerDepartmentScope();
            var skippedOutOfScopeCount = 0;
            if (managerDeptId.HasValue)
            {
                var inScope = employeeMap.Values
                    .Where(n => n.MaPhongBan == managerDeptId.Value)
                    .Select(n => n.MaNhanVien)
                    .ToHashSet();
                skippedOutOfScopeCount = empIds.Count(id => !inScope.Contains(id));
                empIds = empIds.Where(inScope.Contains).ToList();
            }

            if (empIds.Count == 0)
            {
                TempData["Error"] = TempData["ErrorMessage"] =
                    "Bạn chỉ được phân ca cho nhân sự thuộc phòng ban mình phụ trách.";
                return RedirectToAction(nameof(Index), new { week = targetDates.First().ToString("yyyy-MM-dd") });
            }

            // Kiểm tra số giờ tăng ca hợp lệ theo Điều 107 Bộ luật Lao động 2019 (chặn cả số âm và tổng > 12h/ngày)
            var otConflict = ShiftSchedulingPolicy.ValidateOvertime(input.GioTangCaDuKien, ca.GioLamChuan);
            if (otConflict.HasConflict)
            {
                TempData["Error"] = TempData["ErrorMessage"] = otConflict.ThongDiep;
                return RedirectToAction(nameof(Index), new { week = targetDates.First().ToString("yyyy-MM-dd") });
            }

            // Bản đồ ca đang có của từng nhân viên, nới đủ tuần lịch chứa các ngày phân ca
            // (và ít nhất ±1 ngày mỗi đầu để bắt ca đêm vắt qua ranh giới ngày/tuần).
            var minTargetDate = targetDates.Min();
            var maxTargetDate = targetDates.Max();
            var weekRangeStart = HourlyEventRules.WeekStart(minTargetDate);
            var weekRangeEnd = HourlyEventRules.WeekStart(maxTargetDate).AddDays(6);
            var rangeStart = weekRangeStart < minTargetDate.AddDays(-1) ? weekRangeStart : minTargetDate.AddDays(-1);
            var rangeEnd = weekRangeEnd > maxTargetDate.AddDays(1) ? weekRangeEnd : maxTargetDate.AddDays(1);
            var existingShiftRows = await _context.PhanCas.AsNoTracking()
                .Where(p => p.TrangThai != "DA_HUY" && empIds.Contains(p.MaNhanVien) &&
                            p.NgayLamViec >= rangeStart && p.NgayLamViec <= rangeEnd)
                .Select(p => new { p.MaNhanVien, p.NgayLamViec, p.BatDauDuKien, p.KetThucDuKien, p.GioTangCaDuKien })
                .ToListAsync();

            var shiftWindows = existingShiftRows
                .GroupBy(p => p.MaNhanVien)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => new ShiftSchedulingPolicy.ShiftWindow(x.BatDauDuKien, x.KetThucDuKien.AddHours((double)x.GioTangCaDuKien))).ToList());

            var workDatesByEmp = existingShiftRows
                .GroupBy(p => p.MaNhanVien)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => x.NgayLamViec).ToHashSet());

            // Đơn nghỉ phép đã duyệt trong khoảng ngày phân ca (không xếp ca trùng ngày nghỉ đã duyệt).
            var approvedLeaves = await _context.DonTus.AsNoTracking()
                .Where(d => empIds.Contains(d.MaNhanVien))
                .Where(ReportPolicy.ApprovedLeaveFilter(minTargetDate, maxTargetDate))
                .Select(d => new { d.MaNhanVien, d.TuNgay, d.DenNgay })
                .ToListAsync();

            var targetHolidays = await _holidayService.GetHolidaysInRangeAsync(minTargetDate, maxTargetDate);

            // Tổng giờ OT hiện có theo tháng/năm để kiểm soát trần 40h/tháng & 200h/năm (Điều 107 BLLĐ 2019).
            var monthlyOtMap = new Dictionary<(int EmpId, int Year, int Month), decimal>();
            var yearlyOtMap = new Dictionary<(int EmpId, int Year), decimal>();
            if (input.GioTangCaDuKien > 0)
            {
                var minYear = targetDates.Min(d => d.Year);
                var maxYear = targetDates.Max(d => d.Year);
                var otRows = await _context.PhanCas.AsNoTracking()
                    .Where(p => p.TrangThai != "DA_HUY" && empIds.Contains(p.MaNhanVien) &&
                                p.GioTangCaDuKien > 0 &&
                                p.NgayLamViec >= new DateOnly(minYear, 1, 1) &&
                                p.NgayLamViec <= new DateOnly(maxYear, 12, 31))
                    .Select(p => new { p.MaNhanVien, p.NgayLamViec, p.GioTangCaDuKien })
                    .ToListAsync();

                foreach (var row in otRows)
                {
                    var mKey = (row.MaNhanVien, row.NgayLamViec.Year, row.NgayLamViec.Month);
                    monthlyOtMap[mKey] = monthlyOtMap.GetValueOrDefault(mKey) + row.GioTangCaDuKien;
                    var yKey = (row.MaNhanVien, row.NgayLamViec.Year);
                    yearlyOtMap[yKey] = yearlyOtMap.GetValueOrDefault(yKey) + row.GioTangCaDuKien;
                }
            }

            int successCount = 0;
            int skippedDuplicateCount = 0;
            int skippedPastCount = 0;
            int skippedEndedCount = 0;
            int skippedNoContractCount = 0;
            int skippedApprovedLeaveCount = 0;
            int skippedOverlapCount = 0;
            int skippedRestCount = 0;
            int skippedWeeklyLimitCount = 0;
            int skippedOtCapCount = 0;
            int skippedWorkModeCount = 0;
            int skippedOfficeDayCount = 0;
            string? firstConflictMessage = null;
            var nowVn = ShiftSchedulingPolicy.VietnamNow();
            var today = DateOnly.FromDateTime(nowVn);

            foreach (var targetDate in targetDates)
            {
                // Chặn phân ca cho ngày trong quá khứ
                if (targetDate < today)
                {
                    skippedPastCount += empIds.Count;
                    continue;
                }

                // RÀNG BUỘC NGÀY LÀM VIỆC CA HÀNH CHÍNH: chỉ T2–T7, nghỉ Chủ Nhật & ngày lễ / nghỉ bù áp dụng cho Hành chính.
                string? targetHolidayName = _holidayService.IsHolidayForShift(targetDate, ca.LoaiCa, targetHolidays)
                    && targetHolidays.TryGetValue(targetDate, out var targetHolidayInfo)
                    ? targetHolidayInfo.TenNgayLe
                    : null;
                var officeDayConflict = ShiftSchedulingPolicy.ValidateOfficeShiftDay(ca.LoaiCa, targetDate, targetHolidayName);
                if (officeDayConflict.HasConflict)
                {
                    skippedOfficeDayCount += empIds.Count;
                    firstConflictMessage ??= officeDayConflict.ThongDiep;
                    continue;
                }

                var startDateTime = targetDate.ToDateTime(ca.GioBatDau);
                var endDateTime = ca.QuaDem
                    ? targetDate.AddDays(1).ToDateTime(ca.GioKetThuc)
                    : targetDate.ToDateTime(ca.GioKetThuc);

                // Nếu là ngày hôm nay, chặn phân ca đã kết thúc giờ làm
                if (targetDate == today && endDateTime <= nowVn)
                {
                    skippedEndedCount += empIds.Count;
                    continue;
                }

                foreach (var empId in empIds)
                {
                    // RÀNG BUỘC HỢP ĐỒNG: Chỉ nhân viên còn hợp đồng lao động có hiệu lực mới được phân ca
                    if (!employeeMap.TryGetValue(empId, out var emp) || !ContractAttendancePolicy.HasValidContractOn(emp, targetDate))
                    {
                        skippedNoContractCount++;
                        continue;
                    }

                    // RÀNG BUỘC ĐƠN NGHỈ PHÉP: Không phân ca trùng ngày nhân viên đã có đơn nghỉ phép được duyệt
                    if (approvedLeaves.Any(l => l.MaNhanVien == empId && l.TuNgay <= targetDate && l.DenNgay >= targetDate))
                    {
                        skippedApprovedLeaveCount++;
                        firstConflictMessage ??= $"Nhân viên {emp.HoTen} đã có đơn nghỉ phép được duyệt vào ngày {targetDate:dd/MM/yyyy}.";
                        continue;
                    }

                    // RÀNG BUỘC CHẾ ĐỘ LÀM VIỆC: người hành chính không vào ca xoay, và
                    // ngược lại. Chặn cứng như luật hợp đồng — lịch sai nghiệp vụ thì
                    // dữ liệu demo cũng sai theo.
                    var cheDoConflict = ShiftSchedulingPolicy.ValidateWorkMode(
                        emp.ChucVu?.CheDoLamViec, ca.LoaiCa, emp.ChucVu?.TenChucVu, ca.TenCa);
                    if (cheDoConflict.HasConflict)
                    {
                        skippedWorkModeCount++;
                        firstConflictMessage ??= cheDoConflict.ThongDiep;
                        continue;
                    }

                    // Kiểm tra trùng đúng mã ca trong ngày
                    var exist = await _context.PhanCas.FirstOrDefaultAsync(p =>
                        p.MaNhanVien == empId &&
                        p.NgayLamViec == targetDate &&
                        p.MaCa == input.MaCa);

                    if (exist != null && exist.TrangThai != "DA_HUY")
                    {
                        skippedDuplicateCount++;
                        continue;
                    }

                    // RÀNG BUỘC NGHỈ HÀNG TUẦN (Điều 111 BLLĐ 2019): tối đa 6 ngày làm việc/tuần lịch
                    var empWorkDates = workDatesByEmp.TryGetValue(empId, out var datesSet)
                        ? datesSet
                        : new HashSet<DateOnly>();
                    var weeklyConflict = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(empWorkDates, targetDate);
                    if (weeklyConflict.HasConflict)
                    {
                        skippedWeeklyLimitCount++;
                        firstConflictMessage ??= weeklyConflict.ThongDiep;
                        continue;
                    }

                    // RÀNG BUỘC TRẦN TĂNG CA THÁNG/NĂM (Điều 107 BLLĐ 2019: 40h/tháng, 200h/năm)
                    if (input.GioTangCaDuKien > 0)
                    {
                        var mKey = (empId, targetDate.Year, targetDate.Month);
                        var yKey = (empId, targetDate.Year);
                        var otCapConflict = ShiftSchedulingPolicy.ValidateOvertimeCaps(
                            input.GioTangCaDuKien,
                            monthlyOtMap.GetValueOrDefault(mKey),
                            yearlyOtMap.GetValueOrDefault(yKey),
                            targetDate);
                        if (otCapConflict.HasConflict)
                        {
                            skippedOtCapCount++;
                            firstConflictMessage ??= otCapConflict.ThongDiep;
                            continue;
                        }
                    }

                    var shiftStart = new DateTimeOffset(startDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
                    var shiftEnd = new DateTimeOffset(endDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
                    var shiftEndWithOt = shiftEnd.AddHours((double)input.GioTangCaDuKien);

                    // Chồng giờ + nghỉ tối thiểu 8 giờ (PRD 3.2 và 3.3). Dùng danh sách
                    // ca đã tải sẵn ở trên, nối thêm các ca vừa xếp trong cùng lượt gọi
                    // để hai ca của cùng một đợt cũng không lọt lưới.
                    var existingWindows = shiftWindows.TryGetValue(empId, out var windows)
                        ? windows
                        : new List<ShiftSchedulingPolicy.ShiftWindow>();

                    var conflict = ShiftSchedulingPolicy.ValidateAssignment(existingWindows, shiftStart, shiftEndWithOt);
                    if (conflict.HasConflict)
                    {
                        if (conflict.Kind == ShiftConflictKind.Overlap)
                        {
                            skippedOverlapCount++;
                        }
                        else
                        {
                            skippedRestCount++;
                        }

                        firstConflictMessage ??= conflict.ThongDiep;
                        continue;
                    }

                    var phanCa = exist ?? new PhanCa { MaNhanVien = empId, MaCa = input.MaCa, NgayLamViec = targetDate };
                    phanCa.BatDauDuKien = shiftStart;
                    phanCa.KetThucDuKien = shiftEnd;
                    phanCa.GioTangCaDuKien = input.GioTangCaDuKien;
                    phanCa.GhiChuOt = string.IsNullOrWhiteSpace(input.GhiChuOt) ? null : input.GhiChuOt.Trim();
                    phanCa.TrangThai = safeStatus;
                    phanCa.DaCongBo = true;
                    if (exist == null) _context.PhanCas.Add(phanCa);
                    existingWindows.Add(new ShiftSchedulingPolicy.ShiftWindow(shiftStart, shiftEndWithOt));
                    shiftWindows[empId] = existingWindows;
                    empWorkDates.Add(targetDate);
                    workDatesByEmp[empId] = empWorkDates;
                    if (input.GioTangCaDuKien > 0)
                    {
                        var mKey = (empId, targetDate.Year, targetDate.Month);
                        var yKey = (empId, targetDate.Year);
                        monthlyOtMap[mKey] = monthlyOtMap.GetValueOrDefault(mKey) + input.GioTangCaDuKien;
                        yearlyOtMap[yKey] = yearlyOtMap.GetValueOrDefault(yKey) + input.GioTangCaDuKien;
                    }
                    successCount++;
                }
            }

            if (successCount > 0)
            {
                await _context.SaveChangesAsync();
                var affectedSlots = targetDates
                    .SelectMany(d => empIds
                        .Where(id => employeeMap.TryGetValue(id, out var e) && e.MaChucVu.HasValue)
                        .Select(id => (Ngay: d, MaCa: input.MaCa, MaChucVu: employeeMap[id].MaChucVu!.Value, MaPhongBan: employeeMap[id].MaPhongBan ?? employeeMap[id].ChucVu?.MaPhongBan)))
                    .Distinct()
                    .ToList();
                var staffingWarnings = await BuildStaffingShortageWarningsAsync(affectedSlots);
                if (staffingWarnings.Count > 0)
                {
                    TempData["Warning"] = TempData["WarningMessage"] = "⚠️ Chưa đủ định biên: " + string.Join(" ", staffingWarnings.Take(3));
                }

                var datesDesc = targetDates.Count == 1
                    ? $"ngày {targetDates[0]:dd/MM/yyyy}"
                    : $"{targetDates.Count} ngày ({targetDates.Min():dd/MM} - {targetDates.Max():dd/MM})";
                var msg = $"Phân ca {ca.TenCa} ({ca.GioBatDau:HH:mm} - {ca.GioKetThuc:HH:mm}) {datesDesc} thành công cho {empIds.Count} nhân sự ({successCount} lượt)!";
                var skipReasons = new List<string>();
                if (skippedPastCount > 0) skipReasons.Add($"{skippedPastCount} lượt do ngày quá khứ");
                if (skippedEndedCount > 0) skipReasons.Add($"{skippedEndedCount} lượt do ca đã hết giờ trong hôm nay");
                if (skippedNoContractCount > 0) skipReasons.Add($"{skippedNoContractCount} lượt do hợp đồng hết hạn hoặc chưa ký");
                if (skippedApprovedLeaveCount > 0) skipReasons.Add($"{skippedApprovedLeaveCount} lượt trùng đơn nghỉ phép đã duyệt");
                if (skippedDuplicateCount > 0) skipReasons.Add($"{skippedDuplicateCount} lượt đã có ca trùng");
                if (skippedOverlapCount > 0) skipReasons.Add($"{skippedOverlapCount} lượt trùng giờ với ca khác");
                if (skippedRestCount > 0) skipReasons.Add($"{skippedRestCount} lượt nghỉ giữa ca dưới {ShiftSchedulingPolicy.MIN_REST_HOURS:0} giờ");
                if (skippedWeeklyLimitCount > 0) skipReasons.Add($"{skippedWeeklyLimitCount} lượt vượt quá {ShiftSchedulingPolicy.MAX_WEEKLY_WORK_DAYS} ngày/tuần");
                if (skippedOtCapCount > 0) skipReasons.Add($"{skippedOtCapCount} lượt vượt trần tăng ca tháng/năm");
                if (skippedWorkModeCount > 0) skipReasons.Add($"{skippedWorkModeCount} lượt lệch chế độ làm việc (hành chính ↔ ca xoay)");
                if (skippedOfficeDayCount > 0) skipReasons.Add($"{skippedOfficeDayCount} lượt Ca Hành chính rơi vào Chủ Nhật hoặc ngày lễ");
                if (skippedOutOfScopeCount > 0) skipReasons.Add($"{skippedOutOfScopeCount} lượt ngoài phòng ban phụ trách");
                if (skipReasons.Count > 0)
                {
                    msg += $" (Bỏ qua: {string.Join(", ", skipReasons)}).";
                }
                TempData["Success"] = TempData["SuccessMessage"] = msg;
            }
            else
            {
                var errors = new List<string>();
                if (skippedPastCount > 0) errors.Add("Không thể phân ca cho ngày trong quá khứ");
                if (skippedEndedCount > 0) errors.Add("Ca làm việc đã kết thúc trong ngày hôm nay");
                if (skippedNoContractCount > 0) errors.Add("Nhân viên không có hợp đồng lao động có hiệu lực (hợp đồng đã hết hạn hoặc chưa ký)");
                if (skippedApprovedLeaveCount > 0) errors.Add("Nhân viên đã có đơn nghỉ phép được duyệt trùng ngày làm việc");
                if (skippedDuplicateCount > 0) errors.Add("Tất cả các ca phân công đều đã được xếp trước đó");
                if (skippedOverlapCount > 0) errors.Add("Ca đang xếp trùng giờ với ca khác của nhân viên");
                if (skippedRestCount > 0) errors.Add($"Khoảng nghỉ giữa hai ca ngắn hơn {ShiftSchedulingPolicy.MIN_REST_HOURS:0} giờ theo {ShiftSchedulingPolicy.REST_RULE_CITATION}");
                if (skippedWeeklyLimitCount > 0) errors.Add($"Vượt quá tối đa {ShiftSchedulingPolicy.MAX_WEEKLY_WORK_DAYS} ngày làm việc/tuần theo {ShiftSchedulingPolicy.WEEKLY_REST_RULE_CITATION}");
                if (skippedOtCapCount > 0) errors.Add("Vượt quá trần tăng ca tháng/năm theo Điều 107 Bộ luật Lao động 2019");
                if (skippedWorkModeCount > 0) errors.Add("Chế độ làm việc của chức danh không khớp loại ca (giờ hành chính ↔ ca xoay 24/7)");
                if (skippedOfficeDayCount > 0) errors.Add("Ca Hành chính chỉ xếp từ Thứ Hai đến Thứ Bảy và tự động nghỉ Chủ Nhật, ngày lễ/nghỉ bù");
                if (skippedOutOfScopeCount > 0) errors.Add("Có nhân sự ngoài phòng ban bạn phụ trách");

                // Thông điệp xung đột đầu tiên nêu rõ mốc giờ để người xếp ca biết
                // phải dời ca đi đâu, thay vì chỉ báo "không hợp lệ".
                if (firstConflictMessage != null)
                {
                    errors.Add(firstConflictMessage);
                }

                TempData["Warning"] = TempData["WarningMessage"] = errors.Count > 0
                    ? string.Join(" ", errors)
                    : "Không thể tạo lượt phân ca.";
            }
                return null;
            });
            if (result != null) return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi tạo phân ca.");
            TempData["Error"] = TempData["ErrorMessage"] = "Lỗi khi lưu dữ liệu phân ca vào Supabase: " + ex.Message;
        }

        if (!string.IsNullOrWhiteSpace(input.ReturnUrl) && Url.IsLocalUrl(input.ReturnUrl))
        {
            return Redirect(input.ReturnUrl);
        }

        return RedirectToAction(nameof(Index), new { week = input.NgayLamViec.ToString("yyyy-MM-dd") });
    }

    /// <summary>
    /// Xếp ca nhanh cả tuần cho nhân viên (T2–T7 cho Ca Hành chính; T2–T6 cho ca xoay)
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> QuickWeekSchedule(int maNhanVien, int maCa, string weekStartStr)
    {
        // KHUNG GIỜ PHÂN CA QUẢN LÝ: cổng mở từ 00:00 Thứ Năm đến 15:00 Thứ Bảy.
        if (GetManagerDepartmentScope().HasValue && !ShiftSchedulingPolicy.IsManagerSchedulingWindowOpen())
        {
            TempData["Error"] = TempData["ErrorMessage"] = $"Cổng phân ca định kỳ dành cho Quản lý chỉ mở {ShiftSchedulingPolicy.ManagerWindowLabel}. Hiện tại cổng đang đóng ({ShiftSchedulingPolicy.ManagerWindowClosedPeriod}). Vui lòng liên hệ Admin hoặc HR nếu cần xếp ca đột xuất.";
            return RedirectToAction(nameof(Index), new { week = weekStartStr });
        }

        if (maNhanVien <= 0 || maCa <= 0 || !DateOnly.TryParse(weekStartStr, out var weekStart))
        {
            TempData["Error"] = TempData["ErrorMessage"] = "Thông tin xếp ca nhanh không hợp lệ.";
            return RedirectToAction(nameof(Index), new { week = weekStartStr });
        }

        try
        {
            var result = await WriteScheduleAsync<IActionResult?>(async () =>
            {
            var emp = await _context.NhanViens
                .Include(n => n.HopDongs)
                .Include(n => n.ChucVu)
                .FirstOrDefaultAsync(n => n.MaNhanVien == maNhanVien);

            if (emp == null || emp.HopDongs == null || emp.HopDongs.Count == 0)
            {
                TempData["Error"] = TempData["ErrorMessage"] = "Nhân viên chưa ký hợp đồng lao động. Vui lòng ký hợp đồng trước khi phân ca.";
                return RedirectToAction(nameof(Index), new { week = weekStartStr });
            }

            var ca = await _context.CaLamViecs.FindAsync(maCa);
            if (ca == null)
            {
                TempData["Error"] = TempData["ErrorMessage"] = "Không tìm thấy ca làm việc.";
                return RedirectToAction(nameof(Index), new { week = weekStartStr });
            }

            // QUYỀN CA HÀNH CHÍNH: Quản lý bộ phận không được xếp nhanh Ca Hành chính.
            var officePermConflict = ShiftSchedulingPolicy.ValidateOfficeShiftPermission(
                ca.LoaiCa, GetManagerDepartmentScope().HasValue);
            if (officePermConflict.HasConflict)
            {
                TempData["Error"] = TempData["ErrorMessage"] = officePermConflict.ThongDiep;
                return RedirectToAction(nameof(Index), new { week = weekStartStr });
            }

            // Nhân viên ngoài phòng ban phụ trách của quản lý thì không xếp ca được.
            var scopeDeptId = GetManagerDepartmentScope();
            if (scopeDeptId.HasValue && emp.MaPhongBan != scopeDeptId.Value)
            {
                TempData["Error"] = TempData["ErrorMessage"] = "Bạn chỉ được xếp ca cho nhân sự thuộc phòng ban mình phụ trách.";
                return RedirectToAction(nameof(Index), new { week = weekStartStr });
            }

            // Chế độ làm việc lệch loại ca thì chặn ngay từ đầu, không xếp được ngày
            // nào — báo một lần thay vì để từng ngày bị bỏ qua lặng lẽ.
            var cheDoConflict = ShiftSchedulingPolicy.ValidateWorkMode(
                emp.ChucVu?.CheDoLamViec, ca.LoaiCa, emp.ChucVu?.TenChucVu, ca.TenCa);
            if (cheDoConflict.HasConflict)
            {
                TempData["Error"] = TempData["ErrorMessage"] = cheDoConflict.ThongDiep;
                return RedirectToAction(nameof(Index), new { week = weekStartStr });
            }

            int addedCount = 0;
            int skippedPastCount = 0;
            int skippedNoContractCount = 0;
            int skippedApprovedLeaveCount = 0;
            int skippedOverlapCount = 0;
            int skippedRestCount = 0;
            int skippedWeeklyLimitCount = 0;
            int skippedOfficeDayCount = 0;
            string? firstConflictMessage = null;
            var nowVn = ShiftSchedulingPolicy.VietnamNow();
            var today = DateOnly.FromDateTime(nowVn);
            var isOfficeShift = string.Equals(ca.LoaiCa, ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase);
            var quickDaysCount = isOfficeShift ? 6 : 5;

            // Nạp sẵn lịch hiện có của nhân viên trong tuần (rộng 1 ngày mỗi đầu để
            // bắt được ca đêm của ngày kề bên vắt qua ranh giới tuần, tính cả giờ OT).
            var normalizedWeekStart = HourlyEventRules.WeekStart(weekStart);
            var existingShiftRows = await _context.PhanCas.AsNoTracking()
                .Where(p => p.TrangThai != "DA_HUY" && p.MaNhanVien == maNhanVien &&
                            p.NgayLamViec >= normalizedWeekStart.AddDays(-1) &&
                            p.NgayLamViec <= normalizedWeekStart.AddDays(7))
                .Select(p => new { p.NgayLamViec, p.BatDauDuKien, p.KetThucDuKien, p.GioTangCaDuKien })
                .ToListAsync();

            var existingWindows = existingShiftRows
                .Select(p => new ShiftSchedulingPolicy.ShiftWindow(p.BatDauDuKien, p.KetThucDuKien.AddHours((double)p.GioTangCaDuKien)))
                .ToList();

            var empWorkDates = existingShiftRows.Select(p => p.NgayLamViec).ToHashSet();

            var approvedLeaves = await _context.DonTus.AsNoTracking()
                .Where(d => d.MaNhanVien == maNhanVien)
                .Where(ReportPolicy.ApprovedLeaveFilter(weekStart, weekStart.AddDays(quickDaysCount - 1)))
                .Select(d => new { d.TuNgay, d.DenNgay })
                .ToListAsync();

            var weekHolidays = await _holidayService.GetHolidaysInRangeAsync(weekStart, weekStart.AddDays(quickDaysCount - 1));

            // Xếp từ Thứ Hai đến Thứ Bảy (6 ngày) cho Ca Hành chính, hoặc Thứ Hai đến Thứ Sáu (5 ngày) cho ca xoay
            for (int i = 0; i < quickDaysCount; i++)
            {
                var workDate = weekStart.AddDays(i);
                if (workDate < today)
                {
                    skippedPastCount++;
                    continue;
                }

                string? holidayName = _holidayService.IsHolidayForShift(workDate, ca.LoaiCa, weekHolidays)
                    && weekHolidays.TryGetValue(workDate, out var holidayInfo)
                    ? holidayInfo.TenNgayLe
                    : null;
                var officeDayConflict = ShiftSchedulingPolicy.ValidateOfficeShiftDay(ca.LoaiCa, workDate, holidayName);
                if (officeDayConflict.HasConflict)
                {
                    skippedOfficeDayCount++;
                    firstConflictMessage ??= officeDayConflict.ThongDiep;
                    continue;
                }

                // RÀNG BUỘC HỢP ĐỒNG: Chỉ xếp ca nếu hợp đồng có hiệu lực vào ngày làm việc
                if (!ContractAttendancePolicy.HasValidContractOn(emp, workDate))
                {
                    skippedNoContractCount++;
                    continue;
                }

                // RÀNG BUỘC ĐƠN NGHỈ PHÉP: Bỏ qua ngày nhân viên đã có đơn nghỉ phép được duyệt
                if (approvedLeaves.Any(l => l.TuNgay <= workDate && l.DenNgay >= workDate))
                {
                    skippedApprovedLeaveCount++;
                    firstConflictMessage ??= $"Nhân viên {emp.HoTen} đã có đơn nghỉ phép được duyệt vào ngày {workDate:dd/MM/yyyy}.";
                    continue;
                }

                var startDateTime = workDate.ToDateTime(ca.GioBatDau);
                var endDateTime = ca.QuaDem
                    ? workDate.AddDays(1).ToDateTime(ca.GioKetThuc)
                    : workDate.ToDateTime(ca.GioKetThuc);

                if (workDate == today && endDateTime <= nowVn)
                {
                    skippedPastCount++;
                    continue;
                }

                var exist = await _context.PhanCas.FirstOrDefaultAsync(p =>
                    p.MaNhanVien == maNhanVien &&
                    p.NgayLamViec == workDate &&
                    p.MaCa == maCa);

                if (exist == null || exist.TrangThai == "DA_HUY")
                {
                    // Điều 111 BLLĐ 2019: tối đa 6 ngày làm việc/tuần lịch
                    var weeklyConflict = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(empWorkDates, workDate);
                    if (weeklyConflict.HasConflict)
                    {
                        skippedWeeklyLimitCount++;
                        firstConflictMessage ??= weeklyConflict.ThongDiep;
                        continue;
                    }

                    var shiftStart = new DateTimeOffset(startDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
                    var shiftEnd = new DateTimeOffset(endDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();

                    // PRD 3.2 / 3.3: chặn trùng giờ và chặn nghỉ dưới 8 giờ.
                    var conflict = ShiftSchedulingPolicy.ValidateAssignment(existingWindows, shiftStart, shiftEnd);
                    if (conflict.HasConflict)
                    {
                        if (conflict.Kind == ShiftConflictKind.Overlap) skippedOverlapCount++;
                        else skippedRestCount++;
                        firstConflictMessage ??= conflict.ThongDiep;
                        continue;
                    }

                    var shift = exist ?? new PhanCa { MaNhanVien = maNhanVien, MaCa = maCa, NgayLamViec = workDate };
                    shift.BatDauDuKien = shiftStart;
                    shift.KetThucDuKien = shiftEnd;
                    shift.TrangThai = "DA_PHAN";
                    shift.DaCongBo = true;
                    if (exist == null) _context.PhanCas.Add(shift);
                    existingWindows.Add(new ShiftSchedulingPolicy.ShiftWindow(shiftStart, shiftEnd));
                    empWorkDates.Add(workDate);
                    addedCount++;
                }
            }

            if (addedCount > 0)
            {
                await _context.SaveChangesAsync();
                if (emp.MaChucVu.HasValue)
                {
                    var slots = Enumerable.Range(0, quickDaysCount)
                        .Select(offset => (Ngay: weekStart.AddDays(offset), MaCa: maCa, MaChucVu: emp.MaChucVu.Value, MaPhongBan: emp.MaPhongBan ?? emp.ChucVu?.MaPhongBan))
                        .ToList();
                    var staffingWarnings = await BuildStaffingShortageWarningsAsync(slots);
                    if (staffingWarnings.Count > 0)
                    {
                        TempData["Warning"] = TempData["WarningMessage"] = "⚠️ Chưa đủ định biên: " + string.Join(" ", staffingWarnings.Take(3));
                    }
                }
                var msg = $"Đã xếp ca nhanh thành công {addedCount} ngày trong tuần!";
                var skipNotes = new List<string>();
                if (skippedPastCount > 0)
                {
                    skipNotes.Add($"{skippedPastCount} ngày trong quá khứ hoặc ca đã qua giờ");
                }
                if (skippedNoContractCount > 0)
                {
                    skipNotes.Add($"{skippedNoContractCount} ngày hợp đồng hết hạn hoặc chưa có hiệu lực");
                }
                if (skippedApprovedLeaveCount > 0)
                {
                    skipNotes.Add($"{skippedApprovedLeaveCount} ngày trùng đơn nghỉ phép đã duyệt");
                }
                if (skippedOverlapCount > 0)
                {
                    skipNotes.Add($"{skippedOverlapCount} ngày trùng giờ với ca khác");
                }
                if (skippedRestCount > 0)
                {
                    skipNotes.Add($"{skippedRestCount} ngày nghỉ giữa ca dưới {ShiftSchedulingPolicy.MIN_REST_HOURS:0} giờ");
                }
                if (skippedWeeklyLimitCount > 0)
                {
                    skipNotes.Add($"{skippedWeeklyLimitCount} ngày vượt quá {ShiftSchedulingPolicy.MAX_WEEKLY_WORK_DAYS} ngày/tuần");
                }
                if (skippedOfficeDayCount > 0)
                {
                    skipNotes.Add($"{skippedOfficeDayCount} ngày nghỉ Chủ Nhật hoặc ngày lễ Hành chính");
                }
                if (skipNotes.Count > 0)
                {
                    msg += $" (Đã tự động bỏ qua: {string.Join(", ", skipNotes)}).";
                }
                TempData["Success"] = TempData["SuccessMessage"] = msg;
            }
            else
            {
                if (skippedNoContractCount > 0)
                {
                    TempData["Warning"] = TempData["WarningMessage"] = $"Không thể xếp ca nhanh vì hợp đồng của nhân viên {emp.HoTen} đã hết hạn hoặc chưa có hiệu lực trong các ngày được chọn. Vui lòng gia hạn hợp đồng.";
                }
                else if (skippedApprovedLeaveCount > 0 || skippedOverlapCount > 0 || skippedRestCount > 0 || skippedWeeklyLimitCount > 0 || skippedOfficeDayCount > 0)
                {
                    var reasons = new List<string>();
                    if (skippedOfficeDayCount > 0)
                    {
                        reasons.Add($"{skippedOfficeDayCount} ngày nghỉ Chủ Nhật hoặc ngày lễ Hành chính");
                    }
                    if (skippedApprovedLeaveCount > 0)
                    {
                        reasons.Add($"{skippedApprovedLeaveCount} ngày trùng đơn nghỉ phép đã duyệt");
                    }
                    if (skippedOverlapCount > 0)
                    {
                        reasons.Add($"{skippedOverlapCount} ngày trùng giờ với ca khác");
                    }
                    if (skippedRestCount > 0)
                    {
                        reasons.Add($"{skippedRestCount} ngày nghỉ giữa ca dưới {ShiftSchedulingPolicy.MIN_REST_HOURS:0} giờ theo {ShiftSchedulingPolicy.REST_RULE_CITATION}");
                    }
                    if (skippedWeeklyLimitCount > 0)
                    {
                        reasons.Add($"{skippedWeeklyLimitCount} ngày vượt quá {ShiftSchedulingPolicy.MAX_WEEKLY_WORK_DAYS} ngày/tuần theo {ShiftSchedulingPolicy.WEEKLY_REST_RULE_CITATION}");
                    }

                    TempData["Warning"] = TempData["WarningMessage"] =
                        $"Không xếp được ca cho {emp.HoTen}: {string.Join(", ", reasons)}."
                        + (firstConflictMessage != null ? " " + firstConflictMessage : string.Empty);
                }
                else
                {
                    TempData["Warning"] = TempData["WarningMessage"] = skippedPastCount > 0
                        ? "Không thể xếp ca nhanh do các ngày đã qua trong quá khứ hoặc ca đã hết giờ."
                        : "Nhân viên đã có lịch phân ca đầy đủ cho các ngày đã chọn.";
                }
            }
                return null;
            });
            if (result != null) return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi xếp ca nhanh.");
            TempData["Error"] = TempData["ErrorMessage"] = "Lỗi khi xếp ca nhanh: " + ex.Message;
        }

        return RedirectToAction(nameof(Index), new { week = weekStartStr });
    }

    /// <summary>
    /// Tự động phân Ca Hành chính (Thứ Hai – Thứ Bảy) cho toàn bộ nhân sự khối Hành chính trong tuần.
    /// Chỉ dành cho HR và Quản trị viên (Quản lý bộ phận bị chặn).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> AutoScheduleOfficeWeek(string? weekStartStr)
    {
        if (GetManagerDepartmentScope().HasValue || User.IsInRole("Manager"))
        {
            TempData["Error"] = TempData["ErrorMessage"] = "Chỉ HR hoặc Quản trị viên mới được chạy tự động phân Ca Hành chính (T2–T7).";
            return RedirectToAction(nameof(Index), new { week = weekStartStr });
        }

        var weekStart = DateOnly.TryParse(weekStartStr, out var parsed)
            ? HourlyEventRules.WeekStart(parsed)
            : HourlyEventRules.WeekStart(ShiftSchedulingPolicy.VietnamToday());

        try
        {
            int? actorAccountId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accId) ? accId : null;
            var actorName = User.Identity?.Name ?? "HR / Quản trị viên";

            var result = await _officeAutoScheduler.ScheduleWeekAsync(
                weekStart,
                reactivateCancelled: true,
                actorAccountId: actorAccountId,
                actorName: actorName);

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                TempData["Error"] = TempData["ErrorMessage"] = result.ErrorMessage;
            }
            else if (result.AddedCount > 0)
            {
                var notes = new List<string>();
                if (result.SkippedExistingCount > 0) notes.Add($"{result.SkippedExistingCount} lượt đã có lịch");
                if (result.SkippedHolidayCount > 0) notes.Add($"{result.SkippedHolidayCount} lượt nghỉ lễ");
                if (result.SkippedLeaveCount > 0) notes.Add($"{result.SkippedLeaveCount} lượt nghỉ phép đã duyệt");
                if (result.SkippedPastOrEndedCount > 0) notes.Add($"{result.SkippedPastOrEndedCount} lượt ngày quá khứ/đã qua giờ");
                if (result.SkippedNoContractCount > 0) notes.Add($"{result.SkippedNoContractCount} lượt hết hạn hợp đồng");
                if (result.SkippedConflictCount > 0) notes.Add($"{result.SkippedConflictCount} lượt xung đột lịch");

                var detail = notes.Count > 0 ? $" (Bỏ qua: {string.Join(", ", notes)})." : ".";
                TempData["Success"] = TempData["SuccessMessage"] =
                    $"Đã tự động phân {result.AddedCount} lượt {result.OfficeShiftName ?? "Ca Hành chính"} (T2–T7) tuần {result.WeekStart:dd/MM}–{result.WeekStart.AddDays(5):dd/MM/yyyy} cho {result.EligibleEmployeeCount} nhân sự khối Hành chính{detail}";
            }
            else
            {
                TempData["Warning"] = TempData["WarningMessage"] =
                    result.EligibleEmployeeCount == 0
                        ? "Không có nhân sự khối Hành chính đang làm việc để tự động phân ca."
                        : $"Tuần {result.WeekStart:dd/MM}–{result.WeekStart.AddDays(5):dd/MM/yyyy} không cần bổ sung thêm Ca Hành chính (đã đủ lịch hoặc rơi vào ngày quá khứ/lễ/nghỉ phép).";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi tự động phân Ca Hành chính tuần {WeekStart}.", weekStart);
            TempData["Error"] = TempData["ErrorMessage"] = "Lỗi khi tự động phân Ca Hành chính: " + ex.Message;
        }

        return RedirectToAction(nameof(Index), new { week = weekStart.ToString("yyyy-MM-dd") });
    }

    /// <summary>
    /// Xóa lượt phân ca
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> Delete(int id, string? returnWeek, string? changeReason)
    {
        // KHUNG GIỜ PHÂN CA QUẢN LÝ: cổng mở từ 00:00 Thứ Năm đến 15:00 Thứ Bảy.
        if (GetManagerDepartmentScope().HasValue && !ShiftSchedulingPolicy.IsManagerSchedulingWindowOpen())
        {
            TempData["Error"] = TempData["ErrorMessage"] = $"Cổng điều chỉnh phân ca dành cho Quản lý chỉ mở {ShiftSchedulingPolicy.ManagerWindowLabel}. Hiện tại cổng đang đóng ({ShiftSchedulingPolicy.ManagerWindowClosedPeriod}). Vui lòng liên hệ Admin hoặc HR nếu cần hủy ca đột xuất.";
            return RedirectToAction(nameof(Index), new { week = returnWeek });
        }

        try
        {
            var result = await WriteScheduleAsync<IActionResult?>(async () =>
            {
            var phanCa = await _context.PhanCas
                .Include(p => p.ChamCong)
                .Include(p => p.NhanVien)
                .Include(p => p.CaLamViec)
                .FirstOrDefaultAsync(p => p.MaPhanCa == id);

            if (phanCa != null)
            {
                // PHẠM VI BỘ PHẬN: mã phân ca đến từ form, không phải từ danh sách đã
                // lọc — thiếu bước này thì Quản lý bộ phận A vẫn xoá được ca của bộ
                // phận B bằng cách sửa id. Kiểm tra theo nhân sự của ca, không theo
                // bộ phận trên URL.
                var phamViXoaId = GetManagerDepartmentScope();
                if (phamViXoaId.HasValue && phanCa.NhanVien?.MaPhongBan != phamViXoaId.Value)
                {
                    TempData["Error"] = TempData["ErrorMessage"] = "Bạn chỉ được hủy ca trực của nhân sự thuộc phòng ban mình phụ trách.";
                    return RedirectToAction(nameof(Index), new { week = returnWeek });
                }

                // QUYỀN CA HÀNH CHÍNH: Quản lý bộ phận không được hủy Ca Hành chính.
                var officeDelConflict = ShiftSchedulingPolicy.ValidateOfficeShiftPermission(
                    phanCa.CaLamViec?.LoaiCa, phamViXoaId.HasValue);
                if (officeDelConflict.HasConflict)
                {
                    TempData["Error"] = TempData["ErrorMessage"] = officeDelConflict.ThongDiep;
                    return RedirectToAction(nameof(Index), new { week = returnWeek });
                }
                var today = ShiftSchedulingPolicy.VietnamToday();
                if (phanCa.NgayLamViec < today)
                {
                    TempData["Error"] = TempData["ErrorMessage"] = "Không thể hủy phân ca của ngày trong quá khứ.";
                    return RedirectToAction(nameof(Index), new { week = returnWeek });
                }

                if (phanCa.ChamCong != null && phanCa.ChamCong.GioCheckIn.HasValue)
                {
                    TempData["Error"] = TempData["ErrorMessage"] = "Không thể hủy phân ca vì nhân viên đã quẹt thẻ chấm công cho ca này.";
                    return RedirectToAction(nameof(Index), new { week = returnWeek });
                }

                    await CancelSourceShiftsAsync([phanCa], changeReason);
                await _context.SaveChangesAsync();
                    if (phanCa.NhanVien?.MaChucVu is int posId)
                    {
                        var warnings = await BuildStaffingShortageWarningsAsync([(phanCa.NgayLamViec, phanCa.MaCa, posId, phanCa.NhanVien.MaPhongBan)]);
                        if (warnings.Count > 0)
                        {
                            TempData["Warning"] = TempData["WarningMessage"] = "⚠️ Hủy ca làm thiếu định biên: " + warnings[0];
                        }
                    }
                    TempData["Success"] = TempData["SuccessMessage"] = "Đã hủy lượt phân ca thành công!";
            }
                return null;
            });
            if (result != null) return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi xóa phân ca.");
            TempData["Error"] = TempData["ErrorMessage"] = "Không thể xóa phân ca: " + ex.Message;
        }

        return RedirectToAction(nameof(Index), new { week = returnWeek });
    }

    /// <summary>
    /// Lưu lưới định biên ca (PRD 3.5).
    ///
    /// <para>
    /// Một lần lưu có thể ghi cả ba loại thay đổi trên cùng lưới: thêm ô mới, đổi
    /// số ô đã có, và xoá ô (khi người dùng nhập 0 hoặc để trống). Vì vậy mỗi
    /// ô phải được xử lý theo đúng ý người nhập chứ không phải "ghi đè toàn bộ":
    /// xoá nhầm một ô mức nền sẽ làm cả tháng mất cảnh báo ở ô đó.
    /// </para>
    ///
    /// <para>
    /// <paramref name="input"/>.<see cref="DinhBienSaveInput.Ngay"/> rỗng là lưu
    /// mức nền vào <c>dinh_bien_ca</c>; có ngày là lưu mức riêng vào
    /// <c>dinh_bien_ngay</c>. Hai bảng có cùng ràng buộc <c>so_nguoi &gt;= 1</c>
    /// nên số 0 luôn được hiểu là DELETE.
    /// </para>
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> SaveDinhBien(DinhBienSaveInput input)
    {
        var returnUrl = Url.Action(nameof(Index), new { week = input.ReturnWeek, openDinhBienModal = true });

        // CHỈ HR VÀ ADMIN MỚI CÓ QUYỀN THIẾT LẬP ĐỊNH BIÊN CA. QUẢN LÝ BỘ PHẬN CHỈ ĐƯỢC XEM.
        var isHrOrAdmin = !User.IsInRole("Manager") && (User.IsInRole("Admin") || User.IsInRole("HR"));
        if (!isHrOrAdmin)
        {
            TempData["Error"] = "Chỉ Quản trị viên (Admin) và Phòng Nhân sự (HR) mới có quyền thiết lập định biên ca. Quản lý bộ phận chỉ có quyền xem.";
            return SafeRedirect(returnUrl);
        }

        DateOnly? ngayApDung = null;
        if (!string.IsNullOrWhiteSpace(input.Ngay))
        {
            if (!DateOnly.TryParse(input.Ngay, out var parsed))
            {
                TempData["Error"] = "Ngày áp dụng định biên không hợp lệ.";
                return SafeRedirect(returnUrl);
            }
            ngayApDung = parsed;
        }

        // 1. Chặn thiết lập/sửa định biên riêng cho ngày trong quá khứ
        var today = ShiftSchedulingPolicy.VietnamToday();
        var dateCheck = StaffingNormPolicy.ValidateDate(ngayApDung, today);
        if (!dateCheck.IsValid)
        {
            TempData["Error"] = dateCheck.Message;
            return SafeRedirect(returnUrl);
        }

        // 2. Chặn giá trị âm hoặc vượt trần hợp lý trước khi lọc
        foreach (var rawCell in input.Cells)
        {
            var valueCheck = StaffingNormPolicy.ValidateCellValue(rawCell.SoNguoi);
            if (!valueCheck.IsValid)
            {
                TempData["Error"] = valueCheck.Message;
                return SafeRedirect(returnUrl);
            }
        }

        // 3. Mã ca / chức vụ phải tồn tại thật. Chỉ chấp nhận ca xoay 24/7 và chức vụ xoay ca.
        var hopLeCa = (await _context.CaLamViecs.AsNoTracking()
            .Where(c => c.LoaiCa != ShiftWorkModes.HANH_CHINH)
            .Select(c => c.MaCa).ToListAsync()).ToHashSet();
        var chucVuMap = await _context.ChucVus.AsNoTracking()
            .ToDictionaryAsync(c => c.MaChucVu);

        // Bộ phận gửi lên phải tồn tại thật; null là hợp lệ (dùng chung mọi bộ phận).
        var phongBanMap = await _context.PhongBans.AsNoTracking()
            .ToDictionaryAsync(p => p.MaPhongBan, p => p.TenPhongBan);

        var cells = input.Cells
            .Where(c => hopLeCa.Contains(c.MaCa)
                && chucVuMap.ContainsKey(c.MaChucVu)
                && (c.MaPhongBan == null || phongBanMap.ContainsKey(c.MaPhongBan.Value)))
            .GroupBy(c => new { c.MaCa, c.MaChucVu, c.MaPhongBan })
            .Select(g => g.Last())
            .ToList();

        if (cells.Count == 0)
        {
            TempData["Warning"] = "Không có ô định biên nào cần lưu.";
            return SafeRedirect(returnUrl);
        }

        // Chặn cứng chức vụ hành chính không được thiết lập định biên 3 ca xoay 24/7
        foreach (var cell in cells.Where(c => c.SoNguoi > 0))
        {
            var cv = chucVuMap[cell.MaChucVu];
            var modeCheck = StaffingNormPolicy.ValidatePositionWorkMode(cv.CheDoLamViec, cv.TenChucVu);
            if (!modeCheck.IsValid)
            {
                TempData["Error"] = modeCheck.Message;
                return SafeRedirect(returnUrl);
            }
        }

        // 4. Kiểm tra tính khả thi so với quân số khả dụng thực tế (1 ca <= quân số và tổng các ca/ngày <= quân số)
        var checkDate = ngayApDung ?? today;
        var activeEmployees = await _context.NhanViens.AsNoTracking()
            .Include(n => n.HopDongs)
            .Include(n => n.ChucVu)
            .Where(n => n.TrangThai == "DANG_LAM" && n.MaChucVu.HasValue)
            .ToListAsync();
        var eligibleEmployees = activeEmployees
            .Where(n => ContractAttendancePolicy.HasValidContractOn(n, checkDate))
            .ToList();

        var existingBaseline = await DocDinhBienCaAsync();
        var existingDaily = ngayApDung.HasValue ? await DocDinhBienNgayAsync(ngayApDung.Value) : new List<DinhBienNgay>();

        var affectedPositions = cells
            .Where(c => c.SoNguoi > 0)
            .Select(c => (c.MaChucVu, c.MaPhongBan))
            .Distinct()
            .ToList();

        foreach (var (maChucVu, maPhongBan) in affectedPositions)
        {
            var isDeptOwned = chucVuMap.TryGetValue(maChucVu, out var cvRow)
                && cvRow.MaPhongBan.HasValue
                && maPhongBan == cvRow.MaPhongBan;
            var availableHeadcount = eligibleEmployees.Count(e =>
                e.MaChucVu == maChucVu &&
                (!maPhongBan.HasValue || (e.MaPhongBan ?? e.ChucVu?.MaPhongBan) == maPhongBan.Value));

            var effectivePerShift = new Dictionary<int, int>();
            foreach (var maCa in hopLeCa)
            {
                var incoming = cells.FirstOrDefault(c => c.MaCa == maCa && c.MaChucVu == maChucVu && c.MaPhongBan == maPhongBan);
                var baseVal = existingBaseline.FirstOrDefault(b => b.MaCa == maCa && b.MaChucVu == maChucVu && b.MaPhongBan == maPhongBan)?.SoNguoiToiThieu
                    ?? (isDeptOwned ? existingBaseline.FirstOrDefault(b => b.MaCa == maCa && b.MaChucVu == maChucVu && b.MaPhongBan == null)?.SoNguoiToiThieu : null)
                    ?? 0;
                var dayVal = ngayApDung.HasValue
                    ? (existingDaily.FirstOrDefault(d => d.MaCa == maCa && d.MaChucVu == maChucVu && d.MaPhongBan == maPhongBan)?.SoNguoiToiThieu
                        ?? (isDeptOwned ? existingDaily.FirstOrDefault(d => d.MaCa == maCa && d.MaChucVu == maChucVu && d.MaPhongBan == null)?.SoNguoiToiThieu : null))
                    : null;

                int quota;
                if (incoming != null)
                {
                    quota = (ngayApDung.HasValue && incoming.SoNguoi == 0) ? baseVal : incoming.SoNguoi;
                }
                else if (ngayApDung.HasValue)
                {
                    quota = dayVal ?? baseVal;
                }
                else
                {
                    quota = baseVal;
                }

                if (quota > 0) effectivePerShift[maCa] = quota;
            }

            var maxSingle = effectivePerShift.Count > 0 ? effectivePerShift.Values.Max() : 0;
            var dailyTotal = effectivePerShift.Values.Sum();
            var deptName = maPhongBan.HasValue && phongBanMap.TryGetValue(maPhongBan.Value, out var dn) ? dn : "Toàn khách sạn";
            var feasibility = StaffingNormPolicy.ValidateFeasibility(
                maxSingle, dailyTotal, availableHeadcount, chucVuMap[maChucVu].TenChucVu, deptName);
            if (!feasibility.IsValid)
            {
                TempData["Error"] = feasibility.Message;
                return SafeRedirect(returnUrl);
            }
        }

        try
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                if (ngayApDung is null)
                {
                    await UpsertDinhBienMucNenAsync(cells, chucVuMap);
                }
                else
                {
                    await UpsertDinhBienNgayAsync(ngayApDung.Value, cells, chucVuMap);
                }

                // Ghi nhật ký quản trị (Audit Log) cho mọi thay đổi định biên
                var actorName = User.Identity?.Name ?? "Quản trị viên";
                var reasonText = string.IsNullOrWhiteSpace(input.LyDo) ? null : input.LyDo.Trim();
                if (reasonText?.Length > 500) reasonText = reasonText[..500];
                _context.NhatKyQuanTris.Add(new NhatKyQuanTri
                {
                    MaTaiKhoanThucHien = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accId) ? accId : null,
                    TenNguoiThucHien = actorName.Length > 100 ? actorName[..100] : actorName,
                    TenTaiKhoanBiTacDong = ngayApDung.HasValue ? $"DINH-BIEN-{ngayApDung.Value:yyyy-MM-dd}" : "DINH-BIEN-CHUNG",
                    HanhDong = "CAP_NHAT_DINH_BIEN",
                    NoiDung = ngayApDung.HasValue
                        ? $"Cập nhật định biên riêng ngày {ngayApDung.Value:dd/MM/yyyy} ({cells.Count} ô)."
                        : $"Cập nhật định biên mức chuẩn chung ({cells.Count} ô).",
                    LyDo = reasonText
                });
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });

            // Nếu lưu định biên riêng ngày và ngày đó đang có sự kiện điều động nhân sự từ ca trực, cảnh báo kiểm tra lại quân số nguồn
            if (ngayApDung.HasValue)
            {
                var eventsOnDay = await LoadEventsForDateAsync(ngayApDung.Value);
                var pulledFromShifts = eventsOnDay.Sum(e => e.DieuDongTuCaTruc);
                if (eventsOnDay.Count > 0 && pulledFromShifts > 0)
                {
                    TempData["Warning"] = $"Lưu ý: Ngày {ngayApDung.Value:dd/MM/yyyy} đang có {eventsOnDay.Count} sự kiện đã điều động {pulledFromShifts} nhân sự từ ca trực. Vui lòng rà soát lại lịch trực để bảo đảm bộ phận nguồn đủ định biên mới.";
                }
            }

            TempData["Success"] = ngayApDung is null
                ? $"Đã cập nhật định biên chung cho {cells.Count} ô."
                : $"Đã cập nhật định biên riêng ngày {ngayApDung:dd/MM/yyyy} cho {cells.Count} ô.";
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            _logger.LogError(ex, "Bảng dinh_bien_ngay chưa tồn tại khi lưu định biên theo ngày.");
            TempData["Error"] = MissingDinhBienNgayMessage;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedColumn)
        {
            _logger.LogError(ex, "Cột ma_phong_ban chưa có khi lưu định biên — chưa chạy migration 20261026.");
            TempData["Error"] = MissingDinhBienBoPhanMessage;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UndefinedTable })
        {
            // SaveChanges bọc lỗi Postgres trong DbUpdateException, nên phải soi cả
            // lớp trong — nếu không, lỗi "chưa chạy migration" sẽ hiện thành thông
            // báo chung chung "kiểm tra lại số người tối thiểu", dẫn người dùng đi sai hướng.
            _logger.LogError(ex, "Bảng dinh_bien_ngay chưa tồn tại khi lưu định biên theo ngày.");
            TempData["Error"] = MissingDinhBienNgayMessage;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UndefinedColumn })
        {
            _logger.LogError(ex, "Cột ma_phong_ban chưa có khi lưu định biên — chưa chạy migration 20261026.");
            TempData["Error"] = MissingDinhBienBoPhanMessage;
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Không thể lưu định biên ca.");
            TempData["Error"] = "Không thể lưu định biên. Vui lòng kiểm tra lại số người tối thiểu.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi không xác định khi lưu định biên ca.");
            TempData["Error"] = "Lỗi khi lưu định biên: " + ex.Message;
        }

        return SafeRedirect(returnUrl);
    }

    /// <summary>
    /// API đọc dữ liệu định biên riêng và số nhân sự thực tế theo từng ô ca × chức vụ × bộ phận
    /// của một ngày được chọn (phục vụ chuyển ngày tức thì trong popup định biên ca).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetDinhBienNgayAjax(string ngay)
    {
        if (!DateOnly.TryParse(ngay, out var parsedDate))
        {
            return Json(new { success = false, message = "Ngày áp dụng không hợp lệ." });
        }

        var dinhBienNgay = await DocDinhBienNgayAsync(parsedDate);
        var phamViId = GetManagerDepartmentScope();

        // Chỉ xét các ca trực xoay 24/7 và chức vụ xoay ca, loại bỏ ca/chức vụ hành chính
        var caXoayIds = (await _context.CaLamViecs.AsNoTracking()
            .Where(c => c.LoaiCa != ShiftWorkModes.HANH_CHINH)
            .Select(c => c.MaCa).ToListAsync()).ToHashSet();
        var chucVuMap = await _context.ChucVus.AsNoTracking()
            .ToDictionaryAsync(c => c.MaChucVu);

        var shiftsQuery = _context.PhanCas.AsNoTracking()
            .Include(p => p.NhanVien)
                .ThenInclude(n => n!.ChucVu)
            .Where(p => p.NgayLamViec == parsedDate && p.TrangThai != "VANG_MAT" && p.TrangThai != "DA_HUY" && caXoayIds.Contains(p.MaCa));

        if (phamViId.HasValue)
        {
            shiftsQuery = shiftsQuery.Where(p => p.NhanVien != null && (p.NhanVien.MaPhongBan ?? p.NhanVien.ChucVu!.MaPhongBan) == phamViId.Value);
        }

        var shiftsInDay = await shiftsQuery.ToListAsync();

        // Chuẩn hóa bộ phận cho chức vụ gắn cứng bộ phận (legacy ma_phong_ban = NULL → cv.MaPhongBan)
        var resolvedDayOverrides = new Dictionary<(int MaCa, int MaChucVu, int? MaPhongBan), int>();
        foreach (var d in dinhBienNgay.Where(d => caXoayIds.Contains(d.MaCa) && d.SoNguoiToiThieu > 0))
        {
            if (chucVuMap.TryGetValue(d.MaChucVu, out var cv)
                && !StaffingNormPolicy.ValidatePositionWorkMode(cv.CheDoLamViec, cv.TenChucVu).IsValid)
            {
                continue;
            }

            var targetDept = chucVuMap.TryGetValue(d.MaChucVu, out var cvInfo) && cvInfo.MaPhongBan.HasValue
                ? cvInfo.MaPhongBan
                : d.MaPhongBan;
            if (phamViId.HasValue && targetDept != phamViId.Value) continue;

            var key = (d.MaCa, d.MaChucVu, targetDept);
            // Ưu tiên dòng khớp chính xác bộ phận ghi đè lên dòng legacy NULL
            if (!resolvedDayOverrides.ContainsKey(key) || d.MaPhongBan == targetDept)
            {
                resolvedDayOverrides[key] = d.SoNguoiToiThieu;
            }
        }

        var items = resolvedDayOverrides.Select(kv => new
        {
            maCa = kv.Key.MaCa,
            maChucVu = kv.Key.MaChucVu,
            maPhongBan = kv.Key.MaPhongBan,
            mucNgay = kv.Value
        }).ToList();

        var hienCoDept = shiftsInDay
            .Where(p => p.NhanVien?.MaChucVu != null)
            .GroupBy(p => new
            {
                p.MaCa,
                MaChucVu = p.NhanVien!.MaChucVu!.Value,
                MaPhongBan = (int?)(p.NhanVien.MaPhongBan ?? p.NhanVien.ChucVu?.MaPhongBan)
            })
            .Select(g => new
            {
                maCa = g.Key.MaCa,
                maChucVu = g.Key.MaChucVu,
                maPhongBan = g.Key.MaPhongBan,
                soLuong = g.Count()
            })
            .ToList();

        // Bổ sung tổng toàn khách sạn (maPhongBan = null) cho các dòng chức danh dùng chung
        var hienCoGlobal = !phamViId.HasValue
            ? shiftsInDay
                .Where(p => p.NhanVien?.MaChucVu != null
                    && chucVuMap.TryGetValue(p.NhanVien.MaChucVu.Value, out var cv)
                    && !cv.MaPhongBan.HasValue)
                .GroupBy(p => new { p.MaCa, MaChucVu = p.NhanVien!.MaChucVu!.Value })
                .Select(g => new
                {
                    maCa = g.Key.MaCa,
                    maChucVu = g.Key.MaChucVu,
                    maPhongBan = (int?)null,
                    soLuong = g.Count()
                })
                .ToList()
            : [];

        var hienCo = hienCoDept.Concat(hienCoGlobal).ToList();

        // Tính lại quân số khả dụng tại ngày đang chọn để khớp với ràng buộc khả thi khi lưu
        var eligibleEmpsQuery = _context.NhanViens.AsNoTracking()
            .Include(n => n.HopDongs)
            .Include(n => n.ChucVu)
            .Where(n => n.TrangThai == "DANG_LAM" && n.MaChucVu.HasValue);
        if (phamViId.HasValue)
        {
            eligibleEmpsQuery = eligibleEmpsQuery.Where(n => (n.MaPhongBan ?? n.ChucVu!.MaPhongBan) == phamViId.Value);
        }
        var eligibleEmps = (await eligibleEmpsQuery.ToListAsync())
            .Where(n => ContractAttendancePolicy.HasValidContractOn(n, parsedDate))
            .ToList();

        var quanSoDept = eligibleEmps
            .GroupBy(e => new { MaChucVu = e.MaChucVu!.Value, MaPhongBan = (int?)(e.MaPhongBan ?? e.ChucVu?.MaPhongBan) })
            .Select(g => new { maChucVu = g.Key.MaChucVu, maPhongBan = g.Key.MaPhongBan, soLuong = g.Count() })
            .ToList();
        var quanSoGlobal = !phamViId.HasValue
            ? eligibleEmps
                .Where(e => chucVuMap.TryGetValue(e.MaChucVu!.Value, out var cv) && !cv.MaPhongBan.HasValue)
                .GroupBy(e => e.MaChucVu!.Value)
                .Select(g => new { maChucVu = g.Key, maPhongBan = (int?)null, soLuong = g.Count() })
                .ToList()
            : [];
        var quanSoKhaDung = quanSoDept.Concat(quanSoGlobal).ToList();

        var suKiens = await LoadEventsForDateAsync(parsedDate);

        return Json(new
        {
            success = true,
            ngay = parsedDate.ToString("yyyy-MM-dd"),
            ngayHienThi = parsedDate.ToString("dd/MM/yyyy"),
            dinhBienNgay = items,
            hienCo = hienCo,
            quanSoKhaDung = quanSoKhaDung,
            suKiens = suKiens.Select(e => new
            {
                maDuAn = e.MaDuAn,
                tenDuAn = e.TenDuAn,
                diaDiem = e.DiaDiem,
                khungGio = e.KhungGio,
                trangThai = e.TrangThai,
                soKhachDuKien = e.SoKhachDuKien,
                tongNhuCau = e.TongNhuCau,
                daDieuDong = e.DaDieuDong,
                dieuDongTuCaTruc = e.DieuDongTuCaTruc,
                conThieuSuKien = e.ConThieuSuKien
            })
        });
    }

    /// <summary>
    /// API nạp sổ nhật ký chấm công cá nhân trực tiếp khi bấm vào nhân viên trên Ma trận phân ca
    /// (không cần chuyển sang trang Nhật ký chấm công).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetEmployeeAttendanceJournalAjax(int maNhanVien, string? fromDate, string? toDate)
    {
        if (maNhanVien <= 0)
        {
            return Json(new { success = false, message = "Mã nhân viên không hợp lệ." });
        }

        var emp = await _context.NhanViens.AsNoTracking()
            .Include(n => n.PhongBan)
            .Include(n => n.ChucVu)
            .FirstOrDefaultAsync(n => n.MaNhanVien == maNhanVien);

        if (emp == null)
        {
            return Json(new { success = false, message = "Không tìm thấy hồ sơ nhân viên." });
        }

        // Phạm vi phòng ban: Quản lý chỉ được xem sổ chấm công của nhân sự thuộc bộ phận mình phụ trách.
        var managerDeptId = GetManagerDepartmentScope();
        if (managerDeptId.HasValue && emp.MaPhongBan != managerDeptId.Value)
        {
            return Json(new { success = false, message = "Bạn chỉ được xem sổ nhật ký chấm công của nhân sự thuộc phòng ban mình phụ trách." });
        }

        var todayVn = ShiftSchedulingPolicy.VietnamToday();
        var start = DateOnly.TryParse(fromDate, out var parsedFrom) ? parsedFrom : HourlyEventRules.WeekStart(todayVn);
        var end = DateOnly.TryParse(toDate, out var parsedTo) ? parsedTo : start.AddDays(6);
        if (end < start) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 92) end = start.AddDays(92);

        var shifts = await _context.PhanCas.AsNoTracking()
            .Include(p => p.CaLamViec)
            .Include(p => p.ChamCong)
            .Where(p => p.MaNhanVien == maNhanVien &&
                        p.TrangThai != "DA_HUY" &&
                        p.NgayLamViec >= start &&
                        p.NgayLamViec <= end)
            .OrderByDescending(p => p.NgayLamViec)
            .ThenBy(p => p.BatDauDuKien)
            .ToListAsync();

        var approvedLeaves = await _context.DonTus.AsNoTracking()
            .Where(d => d.MaNhanVien == maNhanVien)
            .Where(ReportPolicy.ApprovedLeaveFilter(start, end))
            .Select(d => new { d.TuNgay, d.DenNgay, TenLoai = d.LoaiDon != null ? d.LoaiDon.TenLoaiDon : "Nghỉ phép" })
            .ToListAsync();

        var shiftIds = shifts.Select(s => s.MaPhanCa).ToList();
        var explanationsByShift = shiftIds.Count == 0
            ? new Dictionary<int, (int MaGiaiTrinh, string TrangThai, string LyDo)>()
            : (await _context.GiaiTrinhChamCongs.AsNoTracking()
                .Where(g => shiftIds.Contains(g.MaPhanCa))
                .OrderByDescending(g => g.NgayGui)
                .Select(g => new { g.MaPhanCa, g.MaGiaiTrinh, g.TrangThai, g.LyDo })
                .ToListAsync())
                .GroupBy(g => g.MaPhanCa)
                .ToDictionary(g => g.Key, g => (g.First().MaGiaiTrinh, g.First().TrangThai, g.First().LyDo));

        var vnOffset = ShiftSchedulingPolicy.VietnamOffset;
        var nowUtc = DateTimeOffset.UtcNow;

        int soDungGio = 0, soDiTre = 0, soVeSom = 0, soVangMat = 0, soNghiPhep = 0;
        double tongGioLam = 0d;
        decimal tongGioOt = 0m;

        var rows = shifts.Select(p =>
        {
            var c = p.ChamCong;
            var matchedLeave = approvedLeaves.FirstOrDefault(l => l.TuNgay <= p.NgayLamViec && l.DenNgay >= p.NgayLamViec);

            string status;
            if (c != null && c.GioCheckIn.HasValue)
            {
                status = !c.GioCheckOut.HasValue
                    ? "DANG_LAM"
                    : (!string.IsNullOrEmpty(c.TrangThai) ? c.TrangThai : AttendanceCalculator.STATUS_DUNG_GIO);
            }
            else if (c != null && !string.IsNullOrEmpty(c.TrangThai))
            {
                status = c.TrangThai;
            }
            else if (p.TrangThai == "VANG_MAT")
            {
                status = matchedLeave != null ? "NGHI_DA_DUYET" : AttendanceCalculator.STATUS_VANG;
            }
            else if (p.KetThucDuKien < nowUtc)
            {
                status = matchedLeave != null ? "NGHI_DA_DUYET" : AttendanceCalculator.STATUS_VANG;
            }
            else if (p.BatDauDuKien <= nowUtc && nowUtc <= p.KetThucDuKien)
            {
                status = "CHUA_CHECKIN";
            }
            else
            {
                status = "CHUA_DEN_GIO";
            }

            if (status == AttendanceCalculator.STATUS_DUNG_GIO) soDungGio++;
            else if (status == AttendanceCalculator.STATUS_DI_TRE) soDiTre++;
            else if (status == AttendanceCalculator.STATUS_VE_SOM) soVeSom++;
            else if (status == AttendanceCalculator.STATUS_TRE_VA_SOM) { soDiTre++; soVeSom++; }
            else if (status == AttendanceCalculator.STATUS_VANG) soVangMat++;
            else if (status == "NGHI_DA_DUYET") soNghiPhep++;

            double? actualHours = null;
            if (c?.GioCheckIn.HasValue == true && c.GioCheckOut.HasValue)
            {
                actualHours = Math.Round((c.GioCheckOut.Value - c.GioCheckIn.Value).TotalHours, 2);
                tongGioLam += actualHours.Value;
            }
            tongGioOt += c?.GioTangCaOt ?? 0m;

            var hasExp = explanationsByShift.TryGetValue(p.MaPhanCa, out var exp);
            var fullTenCa = p.CaLamViec?.TenCa ?? $"Ca #{p.MaCa}";
            var shortTenCa = fullTenCa.Contains('(') ? fullTenCa[..fullTenCa.IndexOf('(')].Trim() : fullTenCa;

            return new
            {
                maPhanCa = p.MaPhanCa,
                ngayLamViec = p.NgayLamViec.ToString("dd/MM/yyyy"),
                thuTrongTuan = GetDayOfWeekName(p.NgayLamViec.DayOfWeek),
                tenCa = shortTenCa,
                khungGioCa = p.CaLamViec != null
                    ? $"{p.CaLamViec.GioBatDau:HH\\:mm} – {p.CaLamViec.GioKetThuc:HH\\:mm}"
                    : $"{p.BatDauDuKien.ToOffset(vnOffset):HH\\:mm} – {p.KetThucDuKien.ToOffset(vnOffset):HH\\:mm}",
                gioCheckIn = c?.GioCheckIn?.ToOffset(vnOffset).ToString("HH:mm"),
                gioCheckOut = c?.GioCheckOut?.ToOffset(vnOffset).ToString("HH:mm"),
                soGioThucTe = actualHours,
                phutDiTre = c?.PhutDiTre ?? 0,
                phutVeSom = c?.PhutVeSom ?? 0,
                gioTangCaDuKien = p.GioTangCaDuKien,
                gioTangCaOt = c?.GioTangCaOt ?? 0m,
                phuongThuc = c?.PhuongThucCheckIn,
                trangThai = status,
                tenNghiPhep = matchedLeave?.TenLoai,
                giaiTrinhTrangThai = hasExp ? exp.TrangThai : null,
                giaiTrinhMa = hasExp ? (int?)exp.MaGiaiTrinh : null
            };
        }).ToList();

        return Json(new
        {
            success = true,
            employee = new
            {
                maNhanVien = emp.MaNhanVien,
                hoTen = emp.HoTen,
                tenPhongBan = emp.PhongBan?.TenPhongBan ?? "Khách sạn",
                tenChucVu = emp.ChucVu?.TenChucVu ?? "Nhân viên"
            },
            range = new
            {
                fromDate = start.ToString("yyyy-MM-dd"),
                toDate = end.ToString("yyyy-MM-dd"),
                label = $"{start:dd/MM/yyyy} – {end:dd/MM/yyyy}"
            },
            summary = new
            {
                tongCa = rows.Count,
                soDungGio,
                soDiTre,
                soVeSom,
                soVangMat,
                soNghiPhep,
                tongGioLamThucTe = Math.Round(tongGioLam, 1),
                tongGioOt = Math.Round(tongGioOt, 1)
            },
            items = rows
        });
    }

    /// <summary>
    /// API nạp nhanh danh sách nhân viên đang làm ở ca trùng sự kiện (và nhân viên rảnh cùng bộ phận)
    /// khi bấm "Phân ca ngay" / "Gán SK" trong tab Nhu cầu sự kiện mà không cần mở lưới phân ca.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetEventQuickStaffAjax(int maDuAn, string? deptCode)
    {
        if (maDuAn <= 0)
        {
            return Json(new { success = false, message = "Mã sự kiện không hợp lệ." });
        }

        var ev = await _context.DuAns.AsNoTracking()
            .Include(d => d.NhuCaus)
            .Include(d => d.PhanCongs).ThenInclude(p => p.NhanVien)
            .FirstOrDefaultAsync(d => d.MaDuAn == maDuAn);

        if (ev == null)
        {
            return Json(new { success = false, message = "Không tìm thấy sự kiện." });
        }

        var vnOffset = ShiftSchedulingPolicy.VietnamOffset;
        var eventStart = ev.NgayBatDau;
        var eventEnd = ev.KetThucThucTe is { } actualEnd && actualEnd < ev.NgayKetThuc ? actualEnd : ev.NgayKetThuc;
        var startVn = eventStart.ToOffset(vnOffset);
        var endVn = eventEnd.ToOffset(vnOffset);
        var eventDate = DateOnly.FromDateTime(startVn.DateTime);

        var activeNeeds = (ev.NhuCaus.Any(n => !n.LaMau) ? ev.NhuCaus.Where(n => !n.LaMau) : ev.NhuCaus).ToList();
        var targetDeptCode = !string.IsNullOrWhiteSpace(deptCode)
            ? deptCode.Trim().ToUpperInvariant()
            : activeNeeds.FirstOrDefault()?.MaPhongBan ?? HotelEventRules.GetAllowedDepartments(ev.LoaiDuAn).FirstOrDefault() ?? "";

        var deptNeeds = activeNeeds.Where(n => string.Equals(n.MaPhongBan, targetDeptCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var activeAssignments = ev.PhanCongs
            .Where(p => p.TrangThaiThamGia is not ("HUY_PHAN_CONG" or "DA_HUY"))
            .ToList();

        // Danh sách vai trò cho bộ phận này (ưu tiên theo NhuCauSuKien, bổ sung danh mục chuẩn nếu chưa khai báo)
        var roleItems = new List<object>();
        if (deptNeeds.Count > 0)
        {
            foreach (var n in deptNeeds)
            {
                var assignedForRole = activeAssignments.Count(p =>
                    (p.MaPhongBanSuKien ?? HotelEventRules.ResolveDepartmentCode(p.NhanVien)) == n.MaPhongBan &&
                    HotelEventRoleRules.Matches(n.VaiTro, p.VaiTroDuAn));
                roleItems.Add(new
                {
                    vaiTro = n.VaiTro,
                    daGan = assignedForRole,
                    canThiet = n.SoNguoi,
                    conThieu = Math.Max(0, n.SoNguoi - assignedForRole)
                });
            }
        }
        else
        {
            foreach (var r in HotelEventRoleRules.GetRoles(ev.LoaiDuAn, targetDeptCode, ev.SoKhachDuKien))
            {
                var assignedForRole = activeAssignments.Count(p =>
                    (p.MaPhongBanSuKien ?? HotelEventRules.ResolveDepartmentCode(p.NhanVien)) == targetDeptCode &&
                    HotelEventRoleRules.Matches(r.Name, p.VaiTroDuAn));
                roleItems.Add(new
                {
                    vaiTro = r.Name,
                    daGan = assignedForRole,
                    canThiet = r.RequiredCount,
                    conThieu = Math.Max(0, r.RequiredCount - assignedForRole)
                });
            }
        }

        // Tìm ca mẫu trùng giờ nhất với sự kiện (ưu tiên ca xoay 24/7 có độ phủ giờ lớn nhất)
        var allShiftsCatalog = await _context.CaLamViecs.AsNoTracking()
            .Where(c => c.LoaiCa != ShiftWorkModes.HANH_CHINH)
            .OrderBy(c => c.GioBatDau)
            .ToListAsync();

        var suggestedShift = allShiftsCatalog
            .Select(c =>
            {
                var cStart = new DateTimeOffset(eventDate.ToDateTime(c.GioBatDau), vnOffset).ToUniversalTime();
                var cEnd = new DateTimeOffset((c.QuaDem ? eventDate.AddDays(1) : eventDate).ToDateTime(c.GioKetThuc), vnOffset).ToUniversalTime();
                var ov = HourlyEventRules.Intersect(eventStart, eventEnd, cStart, cEnd);
                var hours = ov.HasValue ? (ov.Value.End - ov.Value.Start).TotalHours : 0d;
                return new { Ca = c, OverlapHours = hours, Start = cStart, End = cEnd };
            })
            .OrderByDescending(x => x.OverlapHours)
            .FirstOrDefault();

        // Nạp nhân sự thuộc bộ phận đang làm việc & có hợp đồng hiệu lực vào ngày sự kiện
        var allEmps = await _context.NhanViens.AsNoTracking()
            .Include(n => n.PhongBan)
            .Include(n => n.ChucVu)
            .Include(n => n.HopDongs)
            .Where(n => n.TrangThai == "DANG_LAM")
            .OrderBy(n => n.Ho).ThenBy(n => n.Ten)
            .ToListAsync();

        var deptEmps = allEmps
            .Where(e => string.Equals(HotelEventRules.ResolveDepartmentCode(e), targetDeptCode, StringComparison.OrdinalIgnoreCase))
            .Where(e => ContractAttendancePolicy.HasValidContractOn(e, eventDate))
            .ToList();

        var deptEmpIds = deptEmps.Select(e => e.MaNhanVien).ToList();
        var weekStart = HourlyEventRules.WeekStart(eventDate);
        var weekEnd = weekStart.AddDays(6);

        var deptShiftsWeek = await _context.PhanCas.AsNoTracking()
            .Include(p => p.CaLamViec)
            .Where(p => deptEmpIds.Contains(p.MaNhanVien) &&
                        p.TrangThai != "DA_HUY" && p.TrangThai != "VANG_MAT" &&
                        p.NgayLamViec >= weekStart.AddDays(-1) && p.NgayLamViec <= weekEnd.AddDays(1))
            .ToListAsync();

        var approvedLeaves = await _context.DonTus.AsNoTracking()
            .Where(d => deptEmpIds.Contains(d.MaNhanVien))
            .Where(ReportPolicy.ApprovedLeaveFilter(eventDate, eventDate))
            .Select(d => d.MaNhanVien)
            .Distinct()
            .ToListAsync();
        var leaveSet = approvedLeaves.ToHashSet();

        var otherEventAssignments = await _context.PhanCongDuAns.AsNoTracking()
            .Where(p => deptEmpIds.Contains(p.MaNhanVien) &&
                        p.MaDuAn != ev.MaDuAn &&
                        p.TrangThaiThamGia != "HUY_PHAN_CONG" &&
                        p.DuAn != null && p.DuAn.TrangThai != "HUY" &&
                        p.BatDau < eventEnd && p.KetThuc > eventStart)
            .Select(p => p.MaNhanVien)
            .Distinct()
            .ToListAsync();
        var busyOtherEventSet = otherEventAssignments.ToHashSet();

        var onShiftStaff = new List<object>();
        var freeStaff = new List<object>();

        foreach (var emp in deptEmps)
        {
            if (leaveSet.Contains(emp.MaNhanVien)) continue;

            var empWeekShifts = deptShiftsWeek.Where(s => s.MaNhanVien == emp.MaNhanVien).ToList();
            var overlappingShift = empWeekShifts.FirstOrDefault(s => HotelEventRules.Overlaps(s.BatDauDuKien, s.KetThucDuKien, eventStart, eventEnd));
            var existingAssignment = activeAssignments.FirstOrDefault(p => p.MaNhanVien == emp.MaNhanVien);

            if (overlappingShift != null)
            {
                var ov = HourlyEventRules.Intersect(eventStart, eventEnd, overlappingShift.BatDauDuKien, overlappingShift.KetThucDuKien);
                var overlapLabel = ov.HasValue
                    ? $"{ov.Value.Start.ToOffset(vnOffset):HH:mm}–{ov.Value.End.ToOffset(vnOffset):HH:mm}"
                    : "";
                var busyOther = busyOtherEventSet.Contains(emp.MaNhanVien);
                onShiftStaff.Add(new
                {
                    maNhanVien = emp.MaNhanVien,
                    hoTen = emp.HoTen,
                    tenChucVu = emp.ChucVu?.TenChucVu ?? "Nhân viên",
                    maPhanCa = overlappingShift.MaPhanCa,
                    maCa = overlappingShift.MaCa,
                    tenCa = overlappingShift.CaLamViec?.TenCa ?? $"Ca #{overlappingShift.MaCa}",
                    khungGioCa = $"{overlappingShift.BatDauDuKien.ToOffset(vnOffset):HH:mm}–{overlappingShift.KetThucDuKien.ToOffset(vnOffset):HH:mm}",
                    overlapLabel,
                    daGanSuKien = existingAssignment != null,
                    vaiTroDaGan = existingAssignment?.VaiTroDuAn,
                    coTheGan = existingAssignment == null && !busyOther && overlappingShift.DaCongBo,
                    lyDo = existingAssignment != null
                        ? $"Đã gán ({existingAssignment.VaiTroDuAn})"
                        : (busyOther ? "Đang trùng sự kiện khác" : (!overlappingShift.DaCongBo ? "Ca chưa công bố" : null))
                });
            }
            else if (suggestedShift != null && !empWeekShifts.Any(s => s.NgayLamViec == eventDate))
            {
                // Nhân sự chưa có ca ngày đó — kiểm tra nhanh điều kiện xếp ca gợi ý
                var isAdminPos = string.Equals(emp.ChucVu?.CheDoLamViec, ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase);
                if (isAdminPos) continue;

                var weekDates = empWeekShifts.Where(s => s.NgayLamViec >= weekStart && s.NgayLamViec <= weekEnd).Select(s => s.NgayLamViec);
                var weeklyCheck = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(weekDates, eventDate);
                var windows = empWeekShifts.Select(s => new ShiftSchedulingPolicy.ShiftWindow(s.BatDauDuKien, s.KetThucDuKienKemOt));
                var restCheck = ShiftSchedulingPolicy.ValidateAssignment(windows, suggestedShift.Start, suggestedShift.End);
                var busyOther = busyOtherEventSet.Contains(emp.MaNhanVien);

                var canQuickSchedule = !weeklyCheck.HasConflict && !restCheck.HasConflict && !busyOther;
                var reason = busyOther ? "Trùng sự kiện khác"
                    : (weeklyCheck.HasConflict ? "Đã đủ 6 ngày/tuần"
                    : (restCheck.HasConflict ? "Không đủ 8h nghỉ giữa ca" : null));

                freeStaff.Add(new
                {
                    maNhanVien = emp.MaNhanVien,
                    hoTen = emp.HoTen,
                    tenChucVu = emp.ChucVu?.TenChucVu ?? "Nhân viên",
                    coTheXep = canQuickSchedule,
                    lyDo = reason
                });
            }
        }

        return Json(new
        {
            success = true,
            suKien = new
            {
                maDuAn = ev.MaDuAn,
                tenDuAn = ev.TenDuAn,
                ngay = eventDate.ToString("yyyy-MM-dd"),
                ngayHienThi = eventDate.ToString("dd/MM/yyyy"),
                khungGio = $"{startVn:HH:mm} – {endVn:HH:mm}",
                deptCode = targetDeptCode,
                deptLabel = HotelEventRules.DepartmentLabels.GetValueOrDefault(targetDeptCode, targetDeptCode),
                version = ev.Version
            },
            caGoiY = suggestedShift == null ? null : new
            {
                maCa = suggestedShift.Ca.MaCa,
                tenCa = suggestedShift.Ca.TenCa,
                khungGio = $"{suggestedShift.Ca.GioBatDau:HH\\:mm}–{suggestedShift.Ca.GioKetThuc:HH\\:mm}"
            },
            roles = roleItems,
            onShiftStaff,
            freeStaff
        });
    }

    /// <summary>
    /// API 1 chạm từ popup "Phân ca ngay" trong tab Nhu cầu sự kiện:
    /// gán thẳng nhân viên đang trực ca vào sự kiện (hoặc tự tạo ca trùng giờ rồi gán luôn)
    /// mà không cần mở lưới phân ca hay chuyển sang trang Sự kiện.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> QuickAssignEventStaffAjax([FromBody] QuickAssignEventStaffInput? input)
    {
        if (input == null || input.MaDuAn <= 0 || input.MaNhanVien <= 0 || string.IsNullOrWhiteSpace(input.VaiTro))
        {
            return Json(new { success = false, message = "Vui lòng chọn đầy đủ nhân viên và vai trò sự kiện." });
        }

        var actor = await EventActorAsync();
        if (actor == null || !actor.CanManageEvents)
        {
            return Json(new { success = false, message = "Bạn không có quyền phân công nhân sự cho sự kiện." });
        }

        var ev = await _context.DuAns.AsNoTracking().FirstOrDefaultAsync(d => d.MaDuAn == input.MaDuAn);
        if (ev == null)
        {
            return Json(new { success = false, message = "Không tìm thấy sự kiện." });
        }

        var vnOffset = ShiftSchedulingPolicy.VietnamOffset;
        var eventStart = ev.NgayBatDau;
        var eventEnd = ev.KetThucThucTe is { } actualEnd && actualEnd < ev.NgayKetThuc ? actualEnd : ev.NgayKetThuc;
        var eventDate = DateOnly.FromDateTime(eventStart.ToOffset(vnOffset).DateTime);
        int? shiftId = input.MaPhanCa;

        try
        {
            // Nếu nhân viên chưa có ca (xếp nhanh từ danh sách rảnh), tự tạo ca trùng giờ trước rồi gán sự kiện
            if (!shiftId.HasValue || shiftId.Value <= 0)
            {
                if (!input.MaCa.HasValue || input.MaCa.Value <= 0)
                {
                    return Json(new { success = false, message = "Không xác định được ca làm việc phù hợp để xếp cho nhân viên." });
                }

                var todayVn = ShiftSchedulingPolicy.VietnamToday();
                if (eventDate < todayVn)
                {
                    return Json(new { success = false, message = "Không thể xếp ca mới cho ngày trong quá khứ." });
                }

                shiftId = await WriteScheduleAsync(async () =>
                {
                    var emp = await _context.NhanViens
                        .Include(n => n.HopDongs)
                        .Include(n => n.ChucVu)
                        .FirstOrDefaultAsync(n => n.MaNhanVien == input.MaNhanVien);
                    var ca = await _context.CaLamViecs.FindAsync(input.MaCa.Value);
                    if (emp == null || ca == null)
                        throw new InvalidOperationException("Không tìm thấy nhân viên hoặc ca làm việc.");

                    var contractCheck = ContractAttendancePolicy.ValidateSchedulingContract(emp, eventDate);
                    if (!contractCheck.IsAllowed)
                        throw new InvalidOperationException(contractCheck.ErrorMessage ?? "Nhân viên không có hợp đồng hiệu lực.");

                    var modeCheck = ShiftSchedulingPolicy.ValidateWorkMode(emp.ChucVu?.CheDoLamViec, ca.LoaiCa, emp.ChucVu?.TenChucVu, ca.TenCa);
                    if (modeCheck.HasConflict)
                        throw new InvalidOperationException(modeCheck.ThongDiep!);

                    var hasLeave = await _context.DonTus.AsNoTracking()
                        .Where(d => d.MaNhanVien == emp.MaNhanVien)
                        .Where(ReportPolicy.ApprovedLeaveFilter(eventDate, eventDate))
                        .AnyAsync();
                    if (hasLeave)
                        throw new InvalidOperationException($"Nhân viên {emp.HoTen} đang có đơn nghỉ phép đã duyệt ngày {eventDate:dd/MM/yyyy}.");

                    var sStart = new DateTimeOffset(eventDate.ToDateTime(ca.GioBatDau), vnOffset).ToUniversalTime();
                    var sEnd = new DateTimeOffset((ca.QuaDem ? eventDate.AddDays(1) : eventDate).ToDateTime(ca.GioKetThuc), vnOffset).ToUniversalTime();

                    var weekStart = HourlyEventRules.WeekStart(eventDate);
                    var existingShifts = await _context.PhanCas.AsNoTracking()
                        .Where(p => p.MaNhanVien == emp.MaNhanVien && p.TrangThai != "DA_HUY" &&
                                    p.NgayLamViec >= weekStart.AddDays(-1) && p.NgayLamViec <= weekStart.AddDays(7))
                        .ToListAsync();

                    var weeklyCheck = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(existingShifts.Select(p => p.NgayLamViec), eventDate);
                    if (weeklyCheck.HasConflict)
                        throw new InvalidOperationException(weeklyCheck.ThongDiep!);

                    var restCheck = ShiftSchedulingPolicy.ValidateAssignment(
                        existingShifts.Select(p => new ShiftSchedulingPolicy.ShiftWindow(p.BatDauDuKien, p.KetThucDuKienKemOt)),
                        sStart, sEnd);
                    if (restCheck.HasConflict)
                        throw new InvalidOperationException(restCheck.ThongDiep!);

                    var newShift = new PhanCa
                    {
                        MaNhanVien = emp.MaNhanVien,
                        MaCa = ca.MaCa,
                        NgayLamViec = eventDate,
                        BatDauDuKien = sStart,
                        KetThucDuKien = sEnd,
                        GioTangCaDuKien = 0m,
                        TrangThai = "DA_PHAN",
                        DaCongBo = true
                    };
                    _context.PhanCas.Add(newShift);
                    await _context.SaveChangesAsync();
                    return newShift.MaPhanCa;
                });
            }

            // Gán nhân viên vào sự kiện thông qua HotelEventService để áp dụng 100% quy tắc sự kiện & định biên nguồn
            var startLocal = eventStart.ToOffset(vnOffset).DateTime;
            var endLocal = eventEnd.ToOffset(vnOffset).DateTime;
            var latestVersion = await _context.DuAns.AsNoTracking()
                .Where(d => d.MaDuAn == ev.MaDuAn)
                .Select(d => d.Version)
                .SingleAsync();

            await _events.AssignManyAsync(actor, ev.MaDuAn, latestVersion,
            [
                new EventAssignmentInput
                {
                    Version = latestVersion,
                    EmployeeId = input.MaNhanVien,
                    Role = input.VaiTro.Trim(),
                    OtherRole = null,
                    Allowance = 0m,
                    Start = startLocal,
                    End = endLocal,
                    ShiftId = shiftId
                }
            ]);

            return Json(new
            {
                success = true,
                maPhanCa = shiftId,
                message = "Đã xếp ca & gán nhân sự vào sự kiện thành công!"
            });
        }
        catch (EventOperationException ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi gán nhanh nhân sự sự kiện #{MaDuAn}.", input.MaDuAn);
            return Json(new { success = false, message = "Không thể gán nhân sự sự kiện: " + ex.Message });
        }
    }

    /// <summary>
    /// Đọc mức định biên nền, chịu được trường hợp CSDL chưa có cột <c>ma_phong_ban</c>
    /// (migration 20261026 chưa chạy). Khi đó trả về danh sách rỗng thay vì làm sập
    /// màn phân ca — cảnh báo thiếu định biên tạm ẩn, lịch vẫn dùng được bình thường.
    /// </summary>
    private async Task<List<DinhBienCa>> DocDinhBienCaAsync()
    {
        return await this.SearchDataAsync("phanca:dinhbien:baseline", async () =>
        {
            try
            {
                return await _context.DinhBienCas.AsNoTracking()
                    .Include(d => d.ChucVu)
                    .Include(d => d.PhongBan)
                    .ToListAsync();
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                _logger.LogWarning(ex, "Bảng dinh_bien_ca chưa tồn tại — bỏ qua đối chiếu định biên.");
                return new List<DinhBienCa>();
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedColumn)
            {
                _logger.LogWarning(ex, "Cột ma_phong_ban chưa có trên dinh_bien_ca — chưa chạy migration 20261026.");
                return new List<DinhBienCa>();
            }
        });
    }

    /// <summary>
    /// Đọc mức định biên riêng của một ngày, chịu được cả trường hợp bảng chưa tồn
    /// tại (migration 20261021 chưa chạy) lẫn cột bộ phận chưa có (20261026).
    /// </summary>
    private async Task<List<DinhBienNgay>> DocDinhBienNgayAsync(DateOnly ngay)
    {
        return await this.SearchDataAsync($"phanca:dinhbien:day:{ngay:yyyyMMdd}", async () =>
        {
            try
            {
                return await _context.DinhBienNgays.AsNoTracking()
                    .Include(d => d.ChucVu)
                    .Include(d => d.PhongBan)
                    .Where(d => d.Ngay == ngay)
                    .ToListAsync();
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                _logger.LogWarning(ex, "Bảng dinh_bien_ngay chưa tồn tại — chỉ dùng mức định biên chung.");
                return new List<DinhBienNgay>();
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedColumn)
            {
                _logger.LogWarning(ex, "Cột ma_phong_ban chưa có trên dinh_bien_ngay — chưa chạy migration 20261026.");
                return new List<DinhBienNgay>();
            }
        });
    }

    /// <summary>
    /// Gom mức định biên theo mã ca cho một dòng chức vụ × bộ phận.
    /// Chức danh gắn cứng bộ phận sẽ lấy thêm fallback từ các dòng cũ lưu <c>ma_phong_ban = NULL</c>
    /// và luôn ưu tiên dòng khớp chính xác bộ phận nếu cả hai cùng tồn tại.
    /// </summary>
    private static Dictionary<int, int> BuildNormMapForRow(
        IEnumerable<(int MaCa, int MaChucVu, int? MaPhongBan, int SoNguoiToiThieu)> norms,
        int maChucVu,
        int? rowPhongBan,
        bool isDeptOwnedPosition,
        HashSet<int> validShiftIds)
    {
        var result = new Dictionary<int, int>();
        if (isDeptOwnedPosition)
        {
            foreach (var n in norms.Where(d => validShiftIds.Contains(d.MaCa) && d.MaChucVu == maChucVu && d.MaPhongBan == null && d.SoNguoiToiThieu > 0))
            {
                result[n.MaCa] = n.SoNguoiToiThieu;
            }
        }
        foreach (var n in norms.Where(d => validShiftIds.Contains(d.MaCa) && d.MaChucVu == maChucVu && d.MaPhongBan == rowPhongBan && d.SoNguoiToiThieu > 0))
        {
            result[n.MaCa] = n.SoNguoiToiThieu;
        }
        return result;
    }

    /// <summary>
    /// Ghi mức nền vào <c>dinh_bien_ca</c>: số &gt;= 1 là upsert, 0 là xoá dòng.
    /// Với chức danh gắn cứng bộ phận, đồng thời dọn/chuẩn hóa dòng cũ <c>ma_phong_ban = NULL</c>
    /// để tránh nhân đôi định biên.
    /// </summary>
    private async Task UpsertDinhBienMucNenAsync(
        List<DinhBienCellInput> cells,
        IReadOnlyDictionary<int, ChucVu> chucVuMap)
    {
        var maCaCanXuLy = cells.Select(c => c.MaCa).Distinct().ToList();
        var hienCo = await _context.DinhBienCas
            .Where(d => maCaCanXuLy.Contains(d.MaCa))
            .ToListAsync();

        foreach (var cell in cells)
        {
            var isDeptOwned = chucVuMap.TryGetValue(cell.MaChucVu, out var cv)
                && cv.MaPhongBan.HasValue
                && cell.MaPhongBan == cv.MaPhongBan;

            var dong = hienCo.FirstOrDefault(d => d.MaCa == cell.MaCa
                && d.MaChucVu == cell.MaChucVu
                && d.MaPhongBan == cell.MaPhongBan);
            var legacyDong = isDeptOwned
                ? hienCo.FirstOrDefault(d => d.MaCa == cell.MaCa && d.MaChucVu == cell.MaChucVu && d.MaPhongBan == null)
                : null;

            if (cell.SoNguoi <= 0)
            {
                if (dong is not null) _context.DinhBienCas.Remove(dong);
                if (legacyDong is not null) _context.DinhBienCas.Remove(legacyDong);
                continue;
            }

            if (dong is not null)
            {
                dong.SoNguoiToiThieu = cell.SoNguoi;
                if (legacyDong is not null) _context.DinhBienCas.Remove(legacyDong);
            }
            else if (legacyDong is not null)
            {
                legacyDong.MaPhongBan = cell.MaPhongBan;
                legacyDong.SoNguoiToiThieu = cell.SoNguoi;
            }
            else
            {
                _context.DinhBienCas.Add(new DinhBienCa
                {
                    MaCa = cell.MaCa,
                    MaChucVu = cell.MaChucVu,
                    MaPhongBan = cell.MaPhongBan,
                    SoNguoiToiThieu = cell.SoNguoi
                });
            }
        }

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ghi mức riêng của một ngày vào <c>dinh_bien_ngay</c>: số &gt;= 1 là upsert,
    /// 0 hoặc trùng đúng mức nền <c>dinh_bien_ca</c> thì xoá dòng đè thừa để quay về mức nền.
    /// </summary>
    private async Task UpsertDinhBienNgayAsync(
        DateOnly ngay,
        List<DinhBienCellInput> cells,
        IReadOnlyDictionary<int, ChucVu> chucVuMap)
    {
        var hienCo = await _context.DinhBienNgays
            .Where(d => d.Ngay == ngay)
            .ToListAsync();
        var maCaCanXuLy = cells.Select(c => c.MaCa).Distinct().ToList();
        var mucNen = await _context.DinhBienCas.AsNoTracking()
            .Where(b => maCaCanXuLy.Contains(b.MaCa))
            .ToListAsync();

        foreach (var cell in cells)
        {
            var isDeptOwned = chucVuMap.TryGetValue(cell.MaChucVu, out var cv)
                && cv.MaPhongBan.HasValue
                && cell.MaPhongBan == cv.MaPhongBan;

            var dong = hienCo.FirstOrDefault(d => d.MaCa == cell.MaCa
                && d.MaChucVu == cell.MaChucVu
                && d.MaPhongBan == cell.MaPhongBan);
            var legacyDong = isDeptOwned
                ? hienCo.FirstOrDefault(d => d.MaCa == cell.MaCa && d.MaChucVu == cell.MaChucVu && d.MaPhongBan == null)
                : null;

            var nen = mucNen.FirstOrDefault(b => b.MaCa == cell.MaCa
                && b.MaChucVu == cell.MaChucVu
                && b.MaPhongBan == cell.MaPhongBan)?.SoNguoiToiThieu
                ?? (isDeptOwned
                    ? mucNen.FirstOrDefault(b => b.MaCa == cell.MaCa && b.MaChucVu == cell.MaChucVu && b.MaPhongBan == null)?.SoNguoiToiThieu
                    : null)
                ?? 0;

            if (cell.SoNguoi <= 0 || (nen > 0 && cell.SoNguoi == nen))
            {
                if (dong is not null) _context.DinhBienNgays.Remove(dong);
                if (legacyDong is not null) _context.DinhBienNgays.Remove(legacyDong);
                continue;
            }

            if (dong is not null)
            {
                dong.SoNguoiToiThieu = cell.SoNguoi;
                if (legacyDong is not null) _context.DinhBienNgays.Remove(legacyDong);
            }
            else if (legacyDong is not null)
            {
                legacyDong.MaPhongBan = cell.MaPhongBan;
                legacyDong.SoNguoiToiThieu = cell.SoNguoi;
            }
            else
            {
                _context.DinhBienNgays.Add(new DinhBienNgay
                {
                    Ngay = ngay,
                    MaCa = cell.MaCa,
                    MaChucVu = cell.MaChucVu,
                    MaPhongBan = cell.MaPhongBan,
                    SoNguoiToiThieu = cell.SoNguoi
                });
            }
        }

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Nạp danh sách sự kiện khách sạn diễn ra trong một ngày (giờ VN UTC+7) để popup Định biên ngày
    /// tự động cảnh báo cần tăng cường định biên / điều thêm nhân sự.
    /// </summary>
    private async Task<List<DinhBienDayEventItem>> LoadEventsForDateAsync(DateOnly ngay)
    {
        var dayStartUtc = new DateTimeOffset(ngay.ToDateTime(TimeOnly.MinValue), ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
        var dayEndUtc = new DateTimeOffset(ngay.AddDays(1).ToDateTime(TimeOnly.MinValue), ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();

        var events = await _context.DuAns.AsNoTracking()
            .Include(d => d.NhuCaus)
            .Include(d => d.PhanCongs)
            .Where(d => d.TrangThai != "HUY" && d.NgayBatDau < dayEndUtc && d.NgayKetThuc > dayStartUtc)
            .OrderBy(d => d.NgayBatDau)
            .ToListAsync();

        return events.Select(e =>
        {
            var startVn = e.NgayBatDau.ToOffset(ShiftSchedulingPolicy.VietnamOffset);
            var endVn = e.NgayKetThuc.ToOffset(ShiftSchedulingPolicy.VietnamOffset);
            var activeAssignments = e.PhanCongs.Where(p => p.TrangThaiThamGia != "HUY_PHAN_CONG").ToList();
            return new DinhBienDayEventItem
            {
                MaDuAn = e.MaDuAn,
                TenDuAn = e.TenDuAn,
                DiaDiem = e.DiaDiem,
                KhungGio = $"{startVn:HH:mm} – {endVn:HH:mm}",
                TrangThai = e.TrangThai,
                SoKhachDuKien = e.SoKhachDuKien,
                TongNhuCau = e.NhuCaus.Sum(n => n.SoNguoi),
                DaDieuDong = activeAssignments.Select(p => p.MaNhanVien).Distinct().Count(),
                DieuDongTuCaTruc = activeAssignments.Where(p => p.MaPhanCa.HasValue).Select(p => p.MaNhanVien).Distinct().Count()
            };
        }).ToList();
    }

    /// <summary>
    /// Đếm số sự kiện đang hoạt động theo từng ngày trong tuần (giờ VN UTC+7) để gắn huy hiệu trên thanh chọn ngày.
    /// </summary>
    private async Task<Dictionary<DateOnly, int>> LoadEventCountsInRangeAsync(DateOnly weekStart, DateOnly weekEnd)
    {
        var rangeStartUtc = new DateTimeOffset(weekStart.ToDateTime(TimeOnly.MinValue), ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
        var rangeEndUtc = new DateTimeOffset(weekEnd.AddDays(1).ToDateTime(TimeOnly.MinValue), ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();

        var events = await _context.DuAns.AsNoTracking()
            .Where(d => d.TrangThai != "HUY" && d.NgayBatDau < rangeEndUtc && d.NgayKetThuc > rangeStartUtc)
            .Select(d => new { d.NgayBatDau, d.NgayKetThuc })
            .ToListAsync();

        var counts = new Dictionary<DateOnly, int>();
        for (var d = weekStart; d <= weekEnd; d = d.AddDays(1))
        {
            var dStart = new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
            var dEnd = new DateTimeOffset(d.AddDays(1).ToDateTime(TimeOnly.MinValue), ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
            var c = events.Count(e => e.NgayBatDau < dEnd && e.NgayKetThuc > dStart);
            if (c > 0) counts[d] = c;
        }
        return counts;
    }

    /// <summary>
    /// Đối chiếu các ô (Ngày × Ca × Chức vụ × Bộ phận) vừa thao tác phân/hủy ca với định biên hiệu lực
    /// (ưu tiên Định biên ngày, sau đó Định biên chung) và trả về danh sách cảnh báo nếu chưa đủ người.
    /// </summary>
    private async Task<List<string>> BuildStaffingShortageWarningsAsync(
        IEnumerable<(DateOnly Ngay, int MaCa, int MaChucVu, int? MaPhongBan)> targets)
    {
        var slotList = targets.Distinct().ToList();
        if (slotList.Count == 0) return new List<string>();

        var dates = slotList.Select(s => s.Ngay).Distinct().ToList();
        var shiftIds = slotList.Select(s => s.MaCa).Distinct().ToList();
        var posIds = slotList.Select(s => s.MaChucVu).Distinct().ToList();

        var baseNorms = await _context.DinhBienCas.AsNoTracking()
            .Where(b => shiftIds.Contains(b.MaCa) && posIds.Contains(b.MaChucVu))
            .ToListAsync();
        var dayNorms = await _context.DinhBienNgays.AsNoTracking()
            .Where(d => dates.Contains(d.Ngay) && shiftIds.Contains(d.MaCa) && posIds.Contains(d.MaChucVu))
            .ToListAsync();

        if (baseNorms.Count == 0 && dayNorms.Count == 0) return new List<string>();

        var shiftNames = await _context.CaLamViecs.AsNoTracking()
            .Where(c => shiftIds.Contains(c.MaCa))
            .ToDictionaryAsync(c => c.MaCa, c => c.TenCa);
        var posNames = await _context.ChucVus.AsNoTracking()
            .Where(c => posIds.Contains(c.MaChucVu))
            .ToDictionaryAsync(c => c.MaChucVu, c => c.TenChucVu);

        var activeShifts = await _context.PhanCas.AsNoTracking()
            .Include(p => p.NhanVien)
            .Where(p => dates.Contains(p.NgayLamViec) && shiftIds.Contains(p.MaCa) &&
                        p.TrangThai != "DA_HUY" && p.TrangThai != "VANG_MAT" &&
                        p.NhanVien != null && p.NhanVien.MaChucVu.HasValue && posIds.Contains(p.NhanVien.MaChucVu.Value))
            .Select(p => new
            {
                p.NgayLamViec,
                p.MaCa,
                p.MaNhanVien,
                MaChucVu = p.NhanVien!.MaChucVu!.Value,
                MaPhongBan = p.NhanVien.MaPhongBan
            })
            .ToListAsync();

        var warnings = new List<string>();
        foreach (var slot in slotList)
        {
            var dayDept = slot.MaPhongBan.HasValue
                ? dayNorms.FirstOrDefault(d => d.Ngay == slot.Ngay && d.MaCa == slot.MaCa && d.MaChucVu == slot.MaChucVu && d.MaPhongBan == slot.MaPhongBan)?.SoNguoiToiThieu
                : null;
            var baseDept = slot.MaPhongBan.HasValue
                ? baseNorms.FirstOrDefault(b => b.MaCa == slot.MaCa && b.MaChucVu == slot.MaChucVu && b.MaPhongBan == slot.MaPhongBan)?.SoNguoiToiThieu
                : null;
            var dayGlobal = dayNorms.FirstOrDefault(d => d.Ngay == slot.Ngay && d.MaCa == slot.MaCa && d.MaChucVu == slot.MaChucVu && d.MaPhongBan == null)?.SoNguoiToiThieu;
            var baseGlobal = baseNorms.FirstOrDefault(b => b.MaCa == slot.MaCa && b.MaChucVu == slot.MaChucVu && b.MaPhongBan == null)?.SoNguoiToiThieu;

            var (quota, isDayOverride) = StaffingNormPolicy.ResolveEffectiveQuota(dayDept, baseDept, dayGlobal, baseGlobal);
            if (quota <= 0) continue;

            var isDeptScoped = (dayDept is > 0) || (baseDept is > 0);
            var scheduledCount = activeShifts
                .Where(s => s.NgayLamViec == slot.Ngay && s.MaCa == slot.MaCa && s.MaChucVu == slot.MaChucVu &&
                            (!isDeptScoped || s.MaPhongBan == slot.MaPhongBan))
                .Select(s => s.MaNhanVien)
                .Distinct()
                .Count();

            var warning = StaffingNormPolicy.BuildShortageWarning(
                scheduledCount,
                quota,
                isDayOverride,
                shiftNames.GetValueOrDefault(slot.MaCa, $"Ca #{slot.MaCa}"),
                posNames.GetValueOrDefault(slot.MaChucVu, $"Chức vụ #{slot.MaChucVu}"),
                slot.Ngay);

            if (warning != null) warnings.Add(warning);
        }

        return warnings;
    }

    /// <summary>
    /// Chuyển hướng về URL nội bộ, rơi về Index nếu URL rỗng hoặc không hợp lệ.
    /// </summary>
    private IActionResult SafeRedirect(string? url) =>
        string.IsNullOrWhiteSpace(url) || !Url.IsLocalUrl(url)
            ? RedirectToAction(nameof(Index))
            : LocalRedirect(url);

    /// <summary>
    /// API gán nhanh / đổi ca / xóa ca trực tiếp trên cuốn lịch ma trận (In-Place Ajax)
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.AssignShifts)]
    public async Task<IActionResult> QuickAssignAjax([FromBody] QuickAssignAjaxModel? input)
    {
        if (input == null || !ModelState.IsValid || input.MaNhanVien <= 0 || !DateOnly.TryParse(input.NgayLamViec, out var targetDate))
        {
            return Json(new { success = false, message = "Thông tin nhân viên hoặc ngày làm việc không hợp lệ." });
        }

        var nowVn = ShiftSchedulingPolicy.VietnamNow();
        var today = DateOnly.FromDateTime(nowVn);
        if (targetDate < today)
        {
            return Json(new { success = false, message = "Không thể phân ca hoặc sửa ca cho ngày trong quá khứ." });
        }

        // KHUNG GIỜ PHÂN CA QUẢN LÝ: cổng mở từ 00:00 Thứ Năm đến 15:00 Thứ Bảy.
        if (GetManagerDepartmentScope().HasValue && !ShiftSchedulingPolicy.IsManagerSchedulingWindowOpen())
        {
            return Json(new { success = false, message = $"Cổng phân ca định kỳ dành cho Quản lý chỉ mở {ShiftSchedulingPolicy.ManagerWindowLabel}. Hiện tại cổng đang đóng ({ShiftSchedulingPolicy.ManagerWindowClosedPeriod}). Vui lòng liên hệ Admin hoặc HR nếu cần điều phối đột xuất." });
        }

        try
        {
            return await WriteScheduleAsync<IActionResult>(async () =>
            {
            var emp = await _context.NhanViens
                .Include(n => n.HopDongs)
                .Include(n => n.ChucVu)
                .FirstOrDefaultAsync(n => n.MaNhanVien == input.MaNhanVien);

            if (emp == null)
            {
                return Json(new { success = false, message = "Không tìm thấy thông tin nhân viên." });
            }

            // PRD 3.1: quản lý chỉ xếp ca trong phòng ban mình phụ trách.
            var scopeDeptId = GetManagerDepartmentScope();
            if (scopeDeptId.HasValue && emp.MaPhongBan != scopeDeptId.Value)
            {
                return Json(new { success = false, message = "Bạn chỉ được xếp ca cho nhân sự thuộc phòng ban mình phụ trách." });
            }

            // 1. Chế độ xóa ca (MaCa <= 0)
            if (input.MaCa <= 0)
            {
                var oldShifts = await _context.PhanCas
                    .Include(p => p.ChamCong)
                    .Include(p => p.CaLamViec)
                    .Where(p => p.MaNhanVien == input.MaNhanVien && p.NgayLamViec == targetDate)
                    .ToListAsync();

                if (scopeDeptId.HasValue && oldShifts.Any(p => p.TrangThai != "DA_HUY" &&
                    string.Equals(p.CaLamViec?.LoaiCa, ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase)))
                {
                    var officeDelConflict = ShiftSchedulingPolicy.ValidateOfficeShiftPermission(ShiftWorkModes.HANH_CHINH, true);
                    return Json(new { success = false, message = officeDelConflict.ThongDiep });
                }

                if (oldShifts.Any(p => p.ChamCong != null && p.ChamCong.GioCheckIn.HasValue))
                {
                    return Json(new { success = false, message = "Không thể xóa ca vì nhân viên đã quẹt thẻ chấm công." });
                }

                string? removeStaffingWarning = null;
                var removedIds = oldShifts.Select(s => s.MaPhanCa).ToList();
                if (oldShifts.Count != 0)
                {
                    var removedShiftIds = oldShifts.Where(s => s.TrangThai != "DA_HUY").Select(s => s.MaCa).Distinct().ToList();
                    await CancelSourceShiftsAsync(oldShifts, input.ChangeReason, isQuickRemove: true);
                    await _context.SaveChangesAsync();
                    if (emp.MaChucVu.HasValue && removedShiftIds.Count > 0)
                    {
                        var warnings = await BuildStaffingShortageWarningsAsync(
                            removedShiftIds.Select(cid => (targetDate, cid, emp.MaChucVu.Value, emp.MaPhongBan ?? emp.ChucVu?.MaPhongBan)));
                        if (warnings.Count > 0)
                        {
                            removeStaffingWarning = "⚠️ Xóa ca làm thiếu định biên: " + string.Join(" ", warnings);
                        }
                    }
                }

                var removeSnapshot = await BuildLiveStaffingSnapshotAsync(targetDate, scopeDeptId);
                return Json(new
                {
                    success = true,
                    action = "removed",
                    maNhanVien = input.MaNhanVien,
                    ngayLamViec = input.NgayLamViec,
                    removedMaPhanCas = removedIds,
                    staffingWarning = removeStaffingWarning,
                    staffingSnapshot = removeSnapshot
                });
            }

            // 2. Chế độ gán hoặc đổi ca
            // RÀNG BUỘC HỢP ĐỒNG: Kiểm tra hiệu lực hợp đồng của nhân viên vào ngày làm việc
            var contractValidation = ContractAttendancePolicy.ValidateSchedulingContract(emp, targetDate);
            if (!contractValidation.IsAllowed)
            {
                return Json(new
                {
                    success = false,
                    message = contractValidation.ErrorMessage ?? $"Nhân viên {emp.HoTen} không có hợp đồng lao động có hiệu lực vào ngày {targetDate:dd/MM/yyyy}. Vui lòng gia hạn hợp đồng trước khi phân ca."
                });
            }

            var ca = await _context.CaLamViecs.FindAsync(input.MaCa);
            if (ca == null)
            {
                return Json(new { success = false, message = "Không tìm thấy ca làm việc đã chọn." });
            }

            // QUYỀN CA HÀNH CHÍNH: chỉ HR/Admin được xếp hoặc chỉnh sửa Ca Hành chính.
            var officePermConflict = ShiftSchedulingPolicy.ValidateOfficeShiftPermission(ca.LoaiCa, scopeDeptId.HasValue);
            if (officePermConflict.HasConflict)
            {
                return Json(new { success = false, message = officePermConflict.ThongDiep });
            }

            // NGÀY LÀM VIỆC CA HÀNH CHÍNH: chỉ T2–T7, chặn Chủ Nhật và ngày lễ / nghỉ bù áp dụng cho Hành chính.
            var targetHolidays = await _holidayService.GetHolidaysInRangeAsync(targetDate, targetDate);
            string? holidayName = _holidayService.IsHolidayForShift(targetDate, ca.LoaiCa, targetHolidays)
                && targetHolidays.TryGetValue(targetDate, out var holidayInfo)
                ? holidayInfo.TenNgayLe
                : null;
            var officeDayConflict = ShiftSchedulingPolicy.ValidateOfficeShiftDay(ca.LoaiCa, targetDate, holidayName);
            if (officeDayConflict.HasConflict)
            {
                return Json(new { success = false, message = officeDayConflict.ThongDiep });
            }

            // Chặn cứng lệch chế độ làm việc. Kéo thả trên lưới ma trận là đường
            // dễ lách nhất — người dùng chỉ thấy icon ca rồi thả, không đọc lại
            // chức danh.
            var cheDoConflict = ShiftSchedulingPolicy.ValidateWorkMode(
                emp.ChucVu?.CheDoLamViec, ca.LoaiCa, emp.ChucVu?.TenChucVu, ca.TenCa);
            if (cheDoConflict.HasConflict)
            {
                return Json(new { success = false, message = cheDoConflict.ThongDiep });
            }

            // RÀNG BUỘC ĐƠN NGHỈ PHÉP: Chặn phân ca trùng ngày nhân viên đã có đơn nghỉ phép được duyệt
            var hasApprovedLeave = await _context.DonTus.AsNoTracking()
                .Where(d => d.MaNhanVien == input.MaNhanVien)
                .Where(ReportPolicy.ApprovedLeaveFilter(targetDate, targetDate))
                .AnyAsync();
            if (hasApprovedLeave)
            {
                return Json(new { success = false, message = $"Nhân viên {emp.HoTen} đã có đơn nghỉ phép được duyệt vào ngày {targetDate:dd/MM/yyyy}, không thể phân ca." });
            }

            var startDateTime = targetDate.ToDateTime(ca.GioBatDau);
            var endDateTime = ca.QuaDem
                ? targetDate.AddDays(1).ToDateTime(ca.GioKetThuc)
                : targetDate.ToDateTime(ca.GioKetThuc);

            if (targetDate == today && endDateTime <= nowVn)
            {
                return Json(new { success = false, message = $"Ca {ca.TenCa} ({ca.GioBatDau:HH:mm} - {ca.GioKetThuc:HH:mm}) đã kết thúc trong ngày hôm nay, không thể xếp ca mới." });
            }

            // Xóa ca cũ cùng ngày của nhân viên này nếu đã có (trừ khi đã có chấm công)
            var existing = await _context.PhanCas
                .Include(p => p.ChamCong)
                .Include(p => p.CaLamViec)
                .Where(p => p.MaNhanVien == input.MaNhanVien && p.NgayLamViec == targetDate)
                .ToListAsync();

            if (scopeDeptId.HasValue && existing.Any(p => p.TrangThai != "DA_HUY" &&
                string.Equals(p.CaLamViec?.LoaiCa, ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase)))
            {
                var officeReplaceConflict = ShiftSchedulingPolicy.ValidateOfficeShiftPermission(ShiftWorkModes.HANH_CHINH, true);
                return Json(new { success = false, message = officeReplaceConflict.ThongDiep });
            }

            if (existing.Any(p => p.ChamCong != null && p.ChamCong.GioCheckIn.HasValue))
            {
                return Json(new { success = false, message = "Không thể đổi ca vì nhân viên đã quẹt thẻ chấm công cho ca hiện tại." });
            }

            // Kiểm tra số giờ tăng ca hợp lệ trong ngày (chặn cả số âm và tổng > 12h/ngày theo ca.GioLamChuan)
            var otConflict = ShiftSchedulingPolicy.ValidateOvertime(input.GioTangCaDuKien, ca.GioLamChuan);
            if (otConflict.HasConflict)
            {
                return Json(new { success = false, message = otConflict.ThongDiep });
            }

            // RÀNG BUỘC NGHỈ HÀNG TUẦN (Điều 111 BLLĐ 2019): tối đa 6 ngày làm việc/tuần lịch
            var weekStart = HourlyEventRules.WeekStart(targetDate);
            var weekEnd = weekStart.AddDays(6);
            var otherWorkDatesInWeek = await _context.PhanCas.AsNoTracking()
                .Where(p => p.TrangThai != "DA_HUY" && p.MaNhanVien == input.MaNhanVien &&
                            p.NgayLamViec != targetDate &&
                            p.NgayLamViec >= weekStart && p.NgayLamViec <= weekEnd)
                .Select(p => p.NgayLamViec)
                .Distinct()
                .ToListAsync();
            var weeklyConflict = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(otherWorkDatesInWeek, targetDate);
            if (weeklyConflict.HasConflict)
            {
                return Json(new { success = false, message = weeklyConflict.ThongDiep });
            }

            // RÀNG BUỘC TRẦN TĂNG CA THÁNG/NĂM (Điều 107 BLLĐ 2019: 40h/tháng, 200h/năm)
            if (input.GioTangCaDuKien > 0)
            {
                var yearStart = new DateOnly(targetDate.Year, 1, 1);
                var yearEnd = new DateOnly(targetDate.Year, 12, 31);
                var otherOtRows = await _context.PhanCas.AsNoTracking()
                    .Where(p => p.TrangThai != "DA_HUY" && p.MaNhanVien == input.MaNhanVien &&
                                p.NgayLamViec != targetDate &&
                                p.GioTangCaDuKien > 0 &&
                                p.NgayLamViec >= yearStart && p.NgayLamViec <= yearEnd)
                    .Select(p => new { p.NgayLamViec.Month, p.GioTangCaDuKien })
                    .ToListAsync();
                var existingMonthOt = otherOtRows.Where(r => r.Month == targetDate.Month).Sum(r => r.GioTangCaDuKien);
                var existingYearOt = otherOtRows.Sum(r => r.GioTangCaDuKien);
                var otCapConflict = ShiftSchedulingPolicy.ValidateOvertimeCaps(
                    input.GioTangCaDuKien, existingMonthOt, existingYearOt, targetDate);
                if (otCapConflict.HasConflict)
                {
                    return Json(new { success = false, message = otCapConflict.ThongDiep });
                }
            }

            var shiftStart = new DateTimeOffset(startDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
            var shiftEnd = new DateTimeOffset(endDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
            var shiftEndWithOt = shiftEnd.AddHours((double)input.GioTangCaDuKien);
            var activeShifts = existing.Where(p => p.TrangThai != "DA_HUY").ToList();
            var sameSource = activeShifts.Count == 1 && activeShifts[0].MaCa == input.MaCa
                && activeShifts[0].BatDauDuKien == shiftStart && activeShifts[0].KetThucDuKien == shiftEnd
                && activeShifts[0].GioTangCaDuKien == input.GioTangCaDuKien;

            // PRD 3.2 / 3.3: kiểm tra trùng giờ & nghỉ 8h TRƯỚC khi hủy ca cũ để tránh
            // chạy set_config / báo thiếu lý do đổi ca khi ca mới vốn đã vi phạm khung giờ.
            var otherWindowsRaw = await _context.PhanCas.AsNoTracking()
                    .Where(p => p.TrangThai != "DA_HUY" && p.MaNhanVien == input.MaNhanVien &&
                                p.NgayLamViec != targetDate &&
                                p.NgayLamViec >= targetDate.AddDays(-2) &&
                                p.NgayLamViec <= targetDate.AddDays(2))
                    .Select(p => new { p.BatDauDuKien, p.KetThucDuKien, p.GioTangCaDuKien })
                    .ToListAsync();
            var otherWindows = otherWindowsRaw
                .Select(p => new ShiftSchedulingPolicy.ShiftWindow(p.BatDauDuKien, p.KetThucDuKien.AddHours((double)p.GioTangCaDuKien)));

            var conflict = ShiftSchedulingPolicy.ValidateAssignment(otherWindows, shiftStart, shiftEndWithOt);
            if (conflict.HasConflict)
            {
                return Json(new { success = false, message = conflict.ThongDiep });
            }

            if (!sameSource && existing.Count != 0)
                await CancelSourceShiftsAsync(existing, input.ChangeReason, isQuickRemove: false);

            var phanCa = (sameSource ? activeShifts[0] : existing.FirstOrDefault(p => p.MaCa == input.MaCa && p.TrangThai == "DA_HUY"))
                ?? new PhanCa { MaNhanVien = input.MaNhanVien, MaCa = input.MaCa, NgayLamViec = targetDate };
            phanCa.BatDauDuKien = shiftStart;
            phanCa.KetThucDuKien = shiftEnd;
            phanCa.GioTangCaDuKien = input.GioTangCaDuKien;
            phanCa.GhiChuOt = string.IsNullOrWhiteSpace(input.GhiChuOt) ? null : input.GhiChuOt.Trim();
            phanCa.TrangThai = "DA_PHAN";
            phanCa.DaCongBo = true;
            if (phanCa.MaPhanCa == 0) _context.PhanCas.Add(phanCa);
            else _context.Entry(phanCa).State = EntityState.Modified;
            await _context.SaveChangesAsync();

            string? assignStaffingWarning = null;
            if (emp.MaChucVu.HasValue)
            {
                var affectedShiftIds = existing.Where(s => s.TrangThai != "DA_HUY").Select(s => s.MaCa).Append(ca.MaCa).Distinct();
                var warnings = await BuildStaffingShortageWarningsAsync(
                    affectedShiftIds.Select(cid => (targetDate, cid, emp.MaChucVu.Value, emp.MaPhongBan ?? emp.ChucVu?.MaPhongBan)));
                if (warnings.Count > 0)
                {
                    assignStaffingWarning = "⚠️ Lưu ý định biên: " + string.Join(" ", warnings);
                }
            }

            var assignSnapshot = await BuildLiveStaffingSnapshotAsync(targetDate, scopeDeptId);
            var tenPhongBanEmp = emp.MaPhongBan.HasValue
                ? await _context.PhongBans.AsNoTracking().Where(pb => pb.MaPhongBan == emp.MaPhongBan.Value).Select(pb => pb.TenPhongBan).FirstOrDefaultAsync()
                : null;

            return Json(new
            {
                success = true,
                action = "assigned",
                maPhanCa = phanCa.MaPhanCa,
                maNhanVien = input.MaNhanVien,
                hoTen = $"{emp.Ho} {emp.Ten}".Trim(),
                maChucVu = emp.MaChucVu,
                tenChucVu = emp.ChucVu?.TenChucVu ?? "Nhân viên",
                maPhongBan = emp.MaPhongBan,
                tenPhongBan = tenPhongBanEmp ?? "Khách sạn",
                ngayLamViec = input.NgayLamViec,
                maCa = ca.MaCa,
                tenCa = ca.TenCa,
                gioBatDau = ca.GioBatDau.ToString("HH:mm"),
                gioKetThuc = ca.GioKetThuc.ToString("HH:mm"),
                quaDem = ca.QuaDem,
                gioTangCaDuKien = phanCa.GioTangCaDuKien,
                ghiChuOt = phanCa.GhiChuOt,
                coTangCa = phanCa.CoTangCa,
                // Trả về loại ca + sắc thái để JS chọn đúng màu thẻ: trước đây ca
                // hành chính (không có "Sáng"/"Chiều"/"Đêm" trong tên) bị tô như ca sáng.
                loaiCa = ca.LoaiCa,
                sacThai = ca.SacThaiCa,
                staffingWarning = assignStaffingWarning,
                staffingSnapshot = assignSnapshot
            });
            });
        }
        catch (ShiftChangeReasonRequiredException ex)
        {
            return Json(new { success = false, requiresReason = true, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi gán nhanh ca trực cho nhân viên {MaNhanVien} ngày {NgayLamViec}", input.MaNhanVien, input.NgayLamViec);
            return Json(new { success = false, message = "Lỗi khi lưu dữ liệu vào CSDL: " + ex.Message });
        }
    }

    private async Task<object> BuildLiveStaffingSnapshotAsync(DateOnly targetDate, int? scopeDeptId)
    {
        var weekStart = HourlyEventRules.WeekStart(targetDate);
        var weekEnd = weekStart.AddDays(6);

        var dinhBienCa = await DocDinhBienCaAsync();
        var dinhBienNgayRows = await _context.DinhBienNgays.AsNoTracking()
            .Where(d => d.Ngay >= weekStart && d.Ngay <= weekEnd)
            .ToListAsync();

        var weekShifts = await _context.PhanCas.AsNoTracking()
            .Include(p => p.NhanVien)
            .Where(p => p.NgayLamViec >= weekStart && p.NgayLamViec <= weekEnd && p.TrangThai != "DA_HUY" && p.TrangThai != "VANG_MAT")
            .ToListAsync();

        var scheduledBySlot = weekShifts
            .Where(s => s.NhanVien?.MaChucVu != null)
            .GroupBy(s => (s.NgayLamViec, s.MaCa, MaChucVu: s.NhanVien!.MaChucVu!.Value, MaPhongBan: s.NhanVien.MaPhongBan))
            .ToDictionary(g => g.Key, g => g.Select(x => x.MaNhanVien).Distinct().Count());

        var allCas = await _context.CaLamViecs.AsNoTracking().ToListAsync();
        var caNameById = allCas.ToDictionary(c => c.MaCa, c => c.TenCa);
        var caXoayIds = allCas.Where(c => c.LoaiCa != ShiftWorkModes.HANH_CHINH).Select(c => c.MaCa).ToHashSet();
        var cvById = await _context.ChucVus.AsNoTracking()
            .ToDictionaryAsync(c => c.MaChucVu);
        var scopedChucVuIds = scopeDeptId.HasValue
            ? (await _context.NhanViens.AsNoTracking()
                .Where(n => n.MaPhongBan == scopeDeptId.Value && n.TrangThai == "DANG_LAM" && n.MaChucVu.HasValue)
                .Select(n => n.MaChucVu!.Value)
                .Distinct()
                .ToListAsync()).ToHashSet()
            : new HashSet<int>();

        var allWeekShortages = new List<string>();
        var scopedWeekShortages = new List<string>();
        var scopedWeekMissingHeads = 0;
        var targetDateShortageShifts = new HashSet<int>();

        if (dinhBienCa.Count > 0 || dinhBienNgayRows.Count > 0)
        {
            for (int i = 0; i < 7; i++)
            {
                var d = weekStart.AddDays(i);
                var dayOverrides = dinhBienNgayRows
                    .Where(x => x.Ngay == d && caXoayIds.Contains(x.MaCa))
                    .ToList();
                var keys = dinhBienCa
                    .Where(b => caXoayIds.Contains(b.MaCa))
                    .Select(b => (b.MaCa, b.MaChucVu, MaPhongBan: cvById.TryGetValue(b.MaChucVu, out var cv) && cv.MaPhongBan.HasValue ? cv.MaPhongBan : b.MaPhongBan))
                    .Concat(dayOverrides.Select(o => (o.MaCa, o.MaChucVu, MaPhongBan: cvById.TryGetValue(o.MaChucVu, out var cv) && cv.MaPhongBan.HasValue ? cv.MaPhongBan : o.MaPhongBan)))
                    .Distinct();

                foreach (var (maCa, maChucVu, maPhongBan) in keys)
                {
                    var cvInfo = cvById.GetValueOrDefault(maChucVu);
                    if (cvInfo != null && !StaffingNormPolicy.ValidatePositionWorkMode(cvInfo.CheDoLamViec, cvInfo.TenChucVu).IsValid)
                    {
                        continue;
                    }

                    var isDeptOwned = cvInfo?.MaPhongBan.HasValue == true && maPhongBan == cvInfo.MaPhongBan;
                    var dayOv = dayOverrides.FirstOrDefault(o => o.MaCa == maCa && o.MaChucVu == maChucVu && o.MaPhongBan == maPhongBan)
                        ?? (isDeptOwned ? dayOverrides.FirstOrDefault(o => o.MaCa == maCa && o.MaChucVu == maChucVu && o.MaPhongBan == null) : null);
                    var baseN = dinhBienCa.FirstOrDefault(b => b.MaCa == maCa && b.MaChucVu == maChucVu && b.MaPhongBan == maPhongBan)
                        ?? (isDeptOwned ? dinhBienCa.FirstOrDefault(b => b.MaCa == maCa && b.MaChucVu == maChucVu && b.MaPhongBan == null) : null);
                    var required = dayOv?.SoNguoiToiThieu ?? baseN?.SoNguoiToiThieu ?? 0;
                    if (required <= 0) continue;

                    var actual = maPhongBan.HasValue
                        ? scheduledBySlot.GetValueOrDefault((d, maCa, maChucVu, maPhongBan))
                        : scheduledBySlot.Where(kv => kv.Key.NgayLamViec == d && kv.Key.MaCa == maCa && kv.Key.MaChucVu == maChucVu).Sum(kv => kv.Value);

                    if (actual < required)
                    {
                        var tenCa = caNameById.GetValueOrDefault(maCa, $"Ca #{maCa}");
                        var tenCv = cvInfo?.TenChucVu ?? $"CV #{maChucVu}";
                        var label = $"{d:dd/MM} · {tenCa} · {tenCv}: {actual}/{required} người";
                        allWeekShortages.Add(label);

                        var effectiveDept = maPhongBan ?? cvInfo?.MaPhongBan;
                        var inScope = !scopeDeptId.HasValue
                            || effectiveDept == scopeDeptId.Value
                            || (!maPhongBan.HasValue && cvInfo?.MaPhongBan == null && scopedChucVuIds.Contains(maChucVu));
                        if (inScope)
                        {
                            scopedWeekShortages.Add(label);
                            scopedWeekMissingHeads += (required - actual);
                            if (d == targetDate)
                            {
                                targetDateShortageShifts.Add(maCa);
                            }
                        }
                    }
                }
            }
        }

        var scopedWeekShifts = scopeDeptId.HasValue
            ? weekShifts.Where(p => p.NhanVien?.MaPhongBan == scopeDeptId.Value).ToList()
            : weekShifts;

        return new
        {
            weekStart = weekStart.ToString("yyyy-MM-dd"),
            weekLabel = $"{weekStart:dd/MM} – {weekEnd:dd/MM}",
            targetDate = targetDate.ToString("yyyy-MM-dd"),
            targetDayShiftCount = scopedWeekShifts.Count(p => p.NgayLamViec == targetDate),
            totalWeekShifts = scopedWeekShifts.Count,
            targetDateShortageShiftCount = targetDateShortageShifts.Count,
            totalWeekShortages = allWeekShortages.Count,
            scopedWeekMissingHeads,
            scopedWeekShortages,
            allWeekShortages,
            isScoped = scopeDeptId.HasValue
        };
    }

    private Task<T> WriteScheduleAsync<T>(Func<Task<T>> operation) =>
        _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _context.ChangeTracker.Clear();
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2026101509)");
            var result = await operation();
            await transaction.CommitAsync();
            return result;
        });

    private async Task CancelSourceShiftsAsync(IReadOnlyList<PhanCa> shifts, string? reason, bool isQuickRemove = false)
    {
        var active = shifts.Where(s => s.TrangThai != "DA_HUY").ToList();
        if (active.Count == 0) return;

        var ids = active.Select(s => s.MaPhanCa).ToList();
        var referenced = await _context.PhanCongDuAns.Where(p => p.MaPhanCa.HasValue && ids.Contains(p.MaPhanCa.Value))
            .Select(p => p.MaPhanCa!.Value).Distinct().ToListAsync();

        reason = reason?.Trim();
        if (referenced.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            {
                throw new ShiftChangeReasonRequiredException(
                    "Ca trực này đang gắn với phân công sự kiện — vui lòng nhập lý do hủy / đổi ca (tối đa 500 ký tự) để hệ thống ghi nhận và yêu cầu xác nhận lại sự kiện.");
            }
        }
        else if (string.IsNullOrWhiteSpace(reason))
        {
            reason = isQuickRemove ? "Xóa ca nhanh trên ma trận phân ca" : "Đổi ca nhanh trên ma trận phân ca";
        }
        else if (reason.Length > 500)
        {
            reason = reason[..500];
        }

        await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.shift_change_reason', {reason}, true)");
        foreach (var shift in active)
        {
            if (referenced.Contains(shift.MaPhanCa)) shift.TrangThai = "DA_HUY";
            else _context.PhanCas.Remove(shift);
        }
        var name = User.Identity?.Name ?? "Người xếp ca";
        _context.NhatKyQuanTris.Add(new NhatKyQuanTri {
            MaTaiKhoanThucHien = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId) ? accountId : null,
            TenNguoiThucHien = name.Length > 100 ? name[..100] : name,
            TenTaiKhoanBiTacDong = "LICH-CA", HanhDong = "HUY_DOI_CA",
            NoiDung = "Hủy / thay thế ca #" + string.Join(", #", ids) + (referenced.Count > 0 ? "; giữ ca có lịch sử sự kiện." : "."), LyDo = reason
        });
    }

    /// <summary>
    /// Phạm vi phòng ban mà người đang đăng nhập được phép xếp ca (PRD 3.1).
    ///
    /// Chỉ là lớp gọi mỏng sang <see cref="DepartmentScope.GetManagedDepartmentScope"/>
    /// — quy tắc nằm ở một chỗ duy nhất dùng chung với Chấm công, Giải trình và
    /// Yêu cầu đổi ca, để sửa phân quyền không phải sửa bốn bản sao.
    /// </summary>
    private int? GetManagerDepartmentScope() => User.GetManagedDepartmentScope();

    private static string GetDayOfWeekName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Thứ Hai",
        DayOfWeek.Tuesday => "Thứ Ba",
        DayOfWeek.Wednesday => "Thứ Tư",
        DayOfWeek.Thursday => "Thứ Năm",
        DayOfWeek.Friday => "Thứ Sáu",
        DayOfWeek.Saturday => "Thứ Bảy",
        DayOfWeek.Sunday => "Chủ Nhật",
        _ => ""
    };
}
