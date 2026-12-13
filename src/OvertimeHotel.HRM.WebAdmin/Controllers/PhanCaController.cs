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
public partial class PhanCaController : Controller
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

    // Hàm nạp dữ liệu chính từ CSDL (Load DB) cho trang Phân ca:
    // đọc phòng ban, ca làm việc, nhân viên, lịch phân ca 42 ngày, đổi ca, sự kiện gắn ca và định biên.
    // Tài khoản Manager tự động bị khóa dữ liệu theo bộ phận phụ trách qua GetManagerDepartmentScope().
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

            // Tải các phân công sự kiện gắn với các ca trực trong lưới (nhận diện trực tiếp trên Ma trận, Agenda, Hôm nay & Danh sách)
            var allGridShiftIds = allGridPhanCas.Select(p => p.MaPhanCa).Distinct().ToList();
            var allGridEmpIds = allGridPhanCas.Select(p => p.MaNhanVien).Distinct().ToList();
            var gridRangeStartUtc = HotelEventRules.ToUtc(gridStart.ToDateTime(TimeOnly.MinValue));
            var gridRangeEndUtc = HotelEventRules.ToUtc(gridEnd.AddDays(2).ToDateTime(TimeOnly.MinValue));
            var eventDetailsByPhanCa = new Dictionary<int, List<ShiftEventDetailItem>>();

            if (allGridShiftIds.Count > 0)
            {
                var eventAssignments = await _context.PhanCongDuAns.AsNoTracking()
                    .Include(p => p.DuAn)
                    .Where(p => p.TrangThaiThamGia != "HUY_PHAN_CONG"
                                && p.TrangThaiThamGia != "DA_HUY"
                                && p.DuAn != null
                                && p.DuAn.TrangThai != "HUY"
                                && ((p.MaPhanCa.HasValue && allGridShiftIds.Contains(p.MaPhanCa.Value))
                                    || (!p.MaPhanCa.HasValue && allGridEmpIds.Contains(p.MaNhanVien)
                                        && p.BatDau < gridRangeEndUtc && p.KetThuc > gridRangeStartUtc)))
                    .OrderBy(p => p.BatDau)
                    .ToListAsync();

                var nowForEventLock = DateTimeOffset.UtcNow;
                var vnTz = ShiftSchedulingPolicy.VietnamOffset;
                var shiftsByEmployee = allGridPhanCas
                    .GroupBy(s => s.MaNhanVien)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var pc in eventAssignments)
                {
                    var ev = pc.DuAn!;
                    var evEndEff = HotelEventRules.EffectiveEnd(ev);
                    var evStartVn = ev.NgayBatDau.ToOffset(vnTz);
                    var evEndVn = evEndEff.ToOffset(vnTz);
                    var pcStartVn = pc.BatDau.ToOffset(vnTz);
                    var pcEndVn = pc.KetThuc.ToOffset(vnTz);
                    var isEvLocked = HotelEventRules.IsEventLockedForStaffing(ev, nowForEventLock);
                    var detailItem = new ShiftEventDetailItem
                    {
                        MaPhanCong = pc.MaPhanCong,
                        MaDuAn = ev.MaDuAn,
                        MaSuKienCode = $"SK-{ev.MaDuAn:D4}",
                        TenDuAn = ev.TenDuAn,
                        LoaiDuAn = HotelEventRules.TypeLabels.GetValueOrDefault(ev.LoaiDuAn, ev.LoaiDuAn),
                        TrangThaiSuKien = ev.TrangThai,
                        TrangThaiSuKienLabel = HotelEventRules.StatusLabels.GetValueOrDefault(ev.TrangThai, ev.TrangThai),
                        DiaDiem = HotelEventRules.VenueLabel(ev.DiaDiem),
                        VaiTroDuAn = pc.VaiTroDuAn,
                        NhiemVuCuThe = pc.NhiemVuCuThe,
                        KhungGioSuKien = evStartVn.Date == evEndVn.Date
                            ? $"{evStartVn:HH:mm}–{evEndVn:HH:mm} {evStartVn:dd/MM/yyyy}"
                            : $"{evStartVn:dd/MM HH:mm}–{evEndVn:dd/MM HH:mm}",
                        KhungGioThamGia = pcStartVn.Date == pcEndVn.Date
                            ? $"{pcStartVn:HH:mm}–{pcEndVn:HH:mm} {pcStartVn:dd/MM}"
                            : $"{pcStartVn:dd/MM HH:mm}–{pcEndVn:dd/MM HH:mm}",
                        DaKhoa = isEvLocked,
                        LyDoKhoa = isEvLocked ? HotelEventRules.GetStaffingLockReason(ev, nowForEventLock) : null,
                        ChiTietUrl = $"/SuKien/Details/{ev.MaDuAn}?tab=staff"
                    };

                    if (pc.MaPhanCa.HasValue && allGridShiftIds.Contains(pc.MaPhanCa.Value))
                    {
                        if (!eventDetailsByPhanCa.TryGetValue(pc.MaPhanCa.Value, out var list))
                        {
                            list = new List<ShiftEventDetailItem>();
                            eventDetailsByPhanCa[pc.MaPhanCa.Value] = list;
                        }
                        if (!list.Any(x => x.MaPhanCong == detailItem.MaPhanCong))
                        {
                            list.Add(detailItem);
                        }
                    }
                    else if (shiftsByEmployee.TryGetValue(pc.MaNhanVien, out var empShifts))
                    {
                        foreach (var sh in empShifts.Where(s => HotelEventRules.Overlaps(s.BatDauDuKien, s.KetThucDuKien, pc.BatDau, pc.KetThuc)))
                        {
                            if (!eventDetailsByPhanCa.TryGetValue(sh.MaPhanCa, out var list))
                            {
                                list = new List<ShiftEventDetailItem>();
                                eventDetailsByPhanCa[sh.MaPhanCa] = list;
                            }
                            if (!list.Any(x => x.MaPhanCong == detailItem.MaPhanCong))
                            {
                                list.Add(detailItem);
                            }
                        }
                    }
                }
            }
            model.ShiftEventDetailsByPhanCa = eventDetailsByPhanCa;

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
                    var hasShiftEvents = eventDetailsByPhanCa.TryGetValue(p.MaPhanCa, out var agendaEventList) && agendaEventList.Count > 0;
                    var primaryAgendaEv = hasShiftEvents ? agendaEventList![0] : null;
                    var agendaEvTooltip = hasShiftEvents
                        ? string.Join(" | ", agendaEventList!.Select(e => $"{e.MaSuKienCode}: {e.TenDuAn} ({e.VaiTroDuAn}, {e.KhungGioThamGia})"))
                        : null;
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
                        ThongTinDoiCa = swapNote,
                        CoSuKien = hasShiftEvents,
                        SoSuKien = hasShiftEvents ? agendaEventList!.Count : 0,
                        TenSuKienNgan = primaryAgendaEv?.TenDuAn,
                        ThongTinSuKien = agendaEvTooltip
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
            var nowEventGapUtc = DateTimeOffset.UtcNow;
            var activeWeekEvents = await _context.DuAns.AsNoTracking()
                .Include(d => d.NhuCaus)
                .Include(d => d.PhanCongs)
                .Where(d => (d.TrangThai == "LEN_KE_HOACH" || d.TrangThai == "DANG_DIEN_RA") &&
                            (d.KetThucThucTe ?? d.NgayKetThuc) > nowEventGapUtc &&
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
                                var hasShiftEvents = eventDetailsByPhanCa.TryGetValue(p.MaPhanCa, out var shiftEventList) && shiftEventList.Count > 0;
                                var primaryShiftEv = hasShiftEvents ? shiftEventList![0] : null;
                                var shiftEventTooltip = hasShiftEvents
                                    ? string.Join(" | ", shiftEventList!.Select(e => $"{e.MaSuKienCode}: {e.TenDuAn} ({e.VaiTroDuAn}, {e.KhungGioThamGia})"))
                                    : null;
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
                                    ThongTinDoiCa = shiftSwapNote,
                                    CoSuKien = hasShiftEvents,
                                    SoSuKien = hasShiftEvents ? shiftEventList!.Count : 0,
                                    TenSuKienNgan = primaryShiftEv?.TenDuAn,
                                    ThongTinSuKien = shiftEventTooltip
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

    // Hàm công bố lịch tuần chính thức (chỉ HR/Admin), kiểm tra đủ định biên và sự kiện trước khi chốt tuần.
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
    /// Chuyển hướng về URL nội bộ, rơi về Index nếu URL rỗng hoặc không hợp lệ.
    /// </summary>
    private IActionResult SafeRedirect(string? url) =>
        string.IsNullOrWhiteSpace(url) || !Url.IsLocalUrl(url)
            ? RedirectToAction(nameof(Index))
            : LocalRedirect(url);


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
