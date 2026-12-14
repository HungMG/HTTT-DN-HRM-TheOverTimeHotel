using OvertimeHotel.HRM.WebAdmin.Services;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.Core.Policies;
using OvertimeHotel.HRM.Core.Utilities;
using Microsoft.EntityFrameworkCore;
using OvertimeHotel.HRM.Core.Services;
using OvertimeHotel.HRM.Data.Context;
using OvertimeHotel.HRM.Data.Services;
using OvertimeHotel.HRM.WebAdmin.Models;
using OvertimeHotel.HRM.WebAdmin.Security;

namespace OvertimeHotel.HRM.WebAdmin.Controllers;

[Authorize]
public class BangLuongController(
    IPayrollCalculationService payrollService,
    IHolidayCalendarService holidayService,
    MonthEndEventAcceptanceReminderService eventReminderService,
    AppDbContext context,
    ILogger<BangLuongController> logger) : Controller
{
    private readonly IPayrollCalculationService _payrollService = payrollService;
    private readonly IHolidayCalendarService _holidayService = holidayService;
    private readonly MonthEndEventAcceptanceReminderService _eventReminderService = eventReminderService;
    private readonly AppDbContext _context = context;
    private readonly ILogger<BangLuongController> _logger = logger;

    private int? CurrentUserId =>
        int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;

    private string CurrentUserName =>
        User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "Người dùng";

    // Ban Giám Đốc / Sếp có thẩm quyền phê duyệt bảng lương
    private bool IsBoss => PayrollAuthorization.CanApprove(User);

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var action = context.ActionDescriptor.RouteValues["action"];
        if (!PayrollAuthorization.CanAccess(User, action))
            context.Result = Forbid();
        base.OnActionExecuting(context);
    }

    private bool IsHR => PayrollAuthorization.CanManage(User);

    private int? CurrentEmployeeId() => _context.TaiKhoans.AsNoTracking().Where(a => a.MaTaiKhoan == CurrentUserId && a.TrangThai).Select(a => (int?)a.MaNhanVien).FirstOrDefault();

    private Task<int?> CurrentDepartmentIdAsync() => _context.TaiKhoans.AsNoTracking()
        .Where(a => a.MaTaiKhoan == CurrentUserId && a.TrangThai)
        .Select(a => a.NhanVien != null ? a.NhanVien.MaPhongBan : null).FirstOrDefaultAsync();

    [HttpGet]
    public async Task<IActionResult> Index(int? thang, int? nam, string? keyword, string? department)
    {
        var targetThang = thang ?? DateTime.Today.Month;
        var targetNam = nam ?? DateTime.Today.Year;

        var periods = await this.SearchDataAsync("payroll:periods", () => _payrollService.GetAllPeriodsAsync());
        var currentPeriod = await this.SearchDataAsync($"payroll:period:{targetNam}:{targetThang}",
            () => _payrollService.GetPeriodWithDetailsAsync(targetThang, targetNam));

        if (currentPeriod == null && IsHR)
        {
            currentPeriod = await _payrollService.GetOrCreatePeriodAsync(targetThang, targetNam);
            currentPeriod = await this.SearchDataAsync($"payroll:period:{targetNam}:{targetThang}",
                () => _payrollService.GetPeriodWithDetailsAsync(targetThang, targetNam));
        }

        var query = currentPeriod?.PhieuLuongs.AsEnumerable() ?? [];
        if (User.IsInRole("Manager"))
        {
            var managerEmployeeId = CurrentEmployeeId();
            query = query.Where(p => ManagerPayrollAccess.CanView(User, managerEmployeeId, p.MaNhanVien, p.TrangThai, currentPeriod?.NgayDuyet != null));
        }

        var departments = query
            .Select(p => p.NhanVien?.PhongBan?.TenPhongBan)
            .Where(d => !string.IsNullOrEmpty(d))
            .Distinct()
            .OrderBy(d => d)
            .Cast<string>()
            .ToList();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLowerInvariant();
            query = query.Where(p =>
                (p.NhanVien != null && p.NhanVien.HoTen.ToLowerInvariant().Contains(term)) ||
                $"NV{p.MaNhanVien:D4}".ToLowerInvariant().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(department))
        {
            query = query.Where(p => p.NhanVien?.PhongBan?.TenPhongBan == department);
        }

        var periodStatus = currentPeriod?.TrangThai ?? SalaryConstants.PERIOD_OPEN;
        var isLocked = periodStatus == SalaryConstants.PERIOD_LOCKED;
        var isApproved = !isLocked && (currentPeriod?.NgayDuyet != null || periodStatus == "DA_DUYET");
        var isPendingApproval = !isLocked && !isApproved && currentPeriod?.NgayGuiDuyet != null && currentPeriod?.NgayDuyet == null && string.IsNullOrEmpty(currentPeriod?.LyDoTuChoi);
        var isDraftReview = !isLocked && !isPendingApproval && !isApproved &&
            (periodStatus == SalaryConstants.PERIOD_DRAFT_REVIEW || currentPeriod?.NgayPhatHanhNhap != null);
        var isOpenOrDraft = !isLocked && !isPendingApproval && !isApproved;

        var showPayrollData = User.HasPermission(PermissionCodes.ViewPayroll);

        var rows = showPayrollData ? query.Select(p => new PhieuLuongRowViewModel
        {
            MaPhieuLuong = p.MaPhieuLuong,
            MaNhanVien = p.MaNhanVien,
            HoTen = p.NhanVien != null ? p.NhanVien.HoTen : "N/A",
            PhongBan = p.NhanVien != null && p.NhanVien.PhongBan != null ? p.NhanVien.PhongBan.TenPhongBan : "N/A",
            ChucVu = p.NhanVien != null && p.NhanVien.ChucVu != null ? p.NhanVien.ChucVu.TenChucVu : "N/A",
            LuongCoBan = p.LuongCoBan,
            NgayCongThucTe = p.NgayCongThucTe,
            TienLuongCong = p.TienLuongCong,
            TienTangCa = p.TienTangCa,
            TongPhuCap = p.TongPhuCap,
            TongThuong = p.TongThuong,
            TienSuKien = p.ChiTietPhieuLuongs
                .Where(d => (d.LoaiKhoan == "PHU_CAP" && d.TenKhoanLuu.StartsWith("Phụ cấp sự kiện"))
                         || (d.LoaiKhoan == "THUONG" && (d.TenKhoanLuu.StartsWith("Thưởng sự kiện")
                                                      || d.TenKhoanLuu.StartsWith("Tiền sự kiện")
                                                      || d.TenKhoanLuu.StartsWith("Thưởng Tiệc cưới")
                                                      || d.TenKhoanLuu.StartsWith("Thưởng Đoàn VIP")
                                                      || d.TenKhoanLuu.StartsWith("Thưởng Gala Dinner")
                                                      || d.TenKhoanLuu.StartsWith("Thưởng MICE")
                                                      || d.TenKhoanLuu.StartsWith("Thưởng Festival")
                                                      || d.TenKhoanLuu.StartsWith("Thưởng dự án")
                                                      || (d.GhiChu != null && d.GhiChu.Contains("phân công"))
                                                      || (d.GhiChu != null && d.GhiChu.Contains("Quyết toán sự kiện")))))
                .Sum(d => (decimal?)d.SoTien) ?? 0m,
            TongKhauTru = p.TongKhauTru,
            ThucNhan = p.ThucNhan,
            TrangThai = p.TrangThai
        }).OrderBy(r => r.PhongBan).ThenBy(r => r.HoTen).ToList() : [];

        var unacceptedEvents = IsHR
            ? await _eventReminderService.GetUnacceptedForMonthAsync(targetNam, targetThang)
            : [];

        var periodFrom = currentPeriod?.TuNgay ?? new DateOnly(targetNam, targetThang, 1);
        var periodTo = currentPeriod?.DenNgay ?? new DateOnly(targetNam, targetThang, DateTime.DaysInMonth(targetNam, targetThang));
        var pendingExplanations = IsHR
            ? await _context.GiaiTrinhChamCongs.AsNoTracking()
                .Where(g => (g.TrangThai == AttendancePayrollPolicy.EXPLANATION_PENDING_MANAGER
                          || g.TrangThai == AttendancePayrollPolicy.EXPLANATION_PENDING_HR)
                         && g.PhanCa != null
                         && g.PhanCa.TrangThai != AttendancePayrollPolicy.SHIFT_CANCELLED
                         && g.PhanCa.NgayLamViec >= periodFrom
                         && g.PhanCa.NgayLamViec <= periodTo)
                .OrderBy(g => g.PhanCa!.NgayLamViec)
                .ThenBy(g => g.MaGiaiTrinh)
                .Select(g => new PendingExplanationWarningItem(
                    g.MaGiaiTrinh,
                    g.MaPhanCa,
                    g.NhanVien != null ? (g.NhanVien.Ho + " " + g.NhanVien.Ten).Trim() : $"NV #{g.MaNhanVien}",
                    g.PhanCa!.NgayLamViec,
                    g.TrangThai,
                    g.TrangThai == AttendancePayrollPolicy.EXPLANATION_PENDING_MANAGER ? "Chờ Quản lý" : "Chờ HR"))
                .ToListAsync()
            : [];

        var model = new BangLuongIndexViewModel
        {
            SelectedThang = targetThang,
            SelectedNam = targetNam,
            CurrentPeriod = currentPeriod,
            Periods = periods,
            Items = rows,
            SearchKeyword = keyword,
            DepartmentFilter = department,
            Departments = departments,
            CanCalculate = IsHR && !isLocked && !isPendingApproval && !isApproved && unacceptedEvents.Count == 0,
            CanPublishDraft = IsHR && !isLocked && !isPendingApproval && !isApproved && query.Any() && unacceptedEvents.Count == 0,
            IsReviewingDraft = isDraftReview,
            HanPhanHoi = currentPeriod?.HanPhanHoiNhap,
            NgayPhatHanhNhap = currentPeriod?.NgayPhatHanhNhap,
            NguoiPhatHanhNhap = currentPeriod?.NguoiPhatHanhNhap,
            CanSubmitApproval = IsHR && isOpenOrDraft && currentPeriod?.NgayPhatHanhNhap != null && query.Any() && unacceptedEvents.Count == 0 && pendingExplanations.Count == 0,
            CanApprove = IsBoss && isPendingApproval,
            CanLock = IsHR && isApproved,
            CanPublishAndExport = IsHR && isLocked,
            IsHR = IsHR,
            IsAdminOrBoss = IsBoss,
            ShowPayrollData = showPayrollData,
            SuccessMessage = TempData["Success"]?.ToString(),
            ErrorMessage = TempData["Error"]?.ToString(),
            UnacceptedEvents = unacceptedEvents,
            PendingExplanations = pendingExplanations
        };

        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Calculate(int thang, int nam)
    {
        if (!IsHR)
        {
            TempData["Error"] = "Chỉ tài khoản Nhân sự (HR) mới có quyền chạy tính toán bảng lương nháp.";
            return RedirectToAction(nameof(Index), new { thang, nam });
        }

        try
        {
            var unaccepted = await _eventReminderService.GetUnacceptedForMonthAsync(nam, thang);
            if (unaccepted.Count > 0)
            {
                TempData["Error"] = $"Không thể tính lương tháng {thang:D2}/{nam} vì còn {unaccepted.Count} sự kiện chưa nghiệm thu. Vui lòng nghiệm thu đầy đủ trước khi tính lương.";
                return RedirectToAction(nameof(Index), new { thang, nam });
            }

            await _payrollService.CalculatePayrollAsync(thang, nam, CurrentUserName, CurrentUserId);
            TempData["Success"] = $"Đã chạy tính toán tự động bảng lương tháng {thang:D2}/{nam} thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi tính lương kỳ {Thang}/{Nam}", thang, nam);
            TempData["Error"] = $"Không thể tính lương: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang, nam });
    }

    [HttpGet]
    public async Task<IActionResult> Detail(int id)
    {
        var (error, model) = await BuildPhieuLuongDetailAsync(id);
        if (error != null) return error;

        return View(model!);
    }

    /// <summary>
    /// Thân phiếu lương rời, phục vụ popup nhiều tab nạp tại chỗ ở trang danh sách
    /// (không dựng lại header/sidebar — đúng nguyên tắc Zero Full-Page Reload).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> DetailPartial(int id)
    {
        var (error, model) = await BuildPhieuLuongDetailAsync(id);
        if (error != null) return error;

        return PartialView("_PayslipDetailBody", model!);
    }

    /// <summary>
    /// Dựng model phiếu lương dùng chung cho cả trang riêng và popup.
    /// Trả về (null, model) khi thành công; ngược lại trả về ActionResult lỗi/điều hướng.
    /// </summary>
    private async Task<(IActionResult? Error, PhieuLuongDetailViewModel? Model)> BuildPhieuLuongDetailAsync(int id)
    {
        var payslip = await _payrollService.GetPayslipDetailAsync(id);
        if (payslip == null) return (NotFound(), null);

        if (User.IsInRole("Manager") && !ManagerPayrollAccess.CanView(User, CurrentEmployeeId(), payslip.MaNhanVien, payslip.TrangThai, payslip.KyLuong?.NgayDuyet != null))
            return (Forbid(), null);

        var ky = payslip.KyLuong;
        var periodStatus = ky?.TrangThai ?? SalaryConstants.PERIOD_OPEN;

        var isLockedPeriod = periodStatus == SalaryConstants.PERIOD_LOCKED;
        var isPendingOrApproved = isLockedPeriod || (ky?.NgayGuiDuyet != null && string.IsNullOrEmpty(ky?.LyDoTuChoi));
        if (!User.HasPermission(PermissionCodes.ViewPayroll) && !isPendingOrApproved)
        {
            TempData["Error"] = $"Bảng lương tháng {ky?.Thang:D2}/{ky?.Nam} đang ở giai đoạn rà soát nội bộ của bộ phận HR. Ban Giám Đốc chỉ xem chi tiết sau khi HR bấm 'Gửi duyệt'.";
            return (RedirectToAction(nameof(Index), new { thang = ky?.Thang, nam = ky?.Nam }), null);
        }

        var nv = payslip.NhanVien;
        var details = payslip.ChiTietPhieuLuongs.ToList();

        var overtimeItems = details
            .Where(d => d.LoaiKhoan == "TANG_CA")
            .Select(d => new ChiTietKhoanItemViewModel
            {
                MaChiTiet = d.MaChiTiet,
                LoaiKhoan = d.LoaiKhoan ?? d.LoaiKhoanLuu,
                TenKhoan = d.TenKhoanLuu,
                SoTien = d.SoTien,
                GhiChu = d.GhiChu,
                CanDelete = false
            }).ToList();

        var nightItem = details.FirstOrDefault(d => d.MaLoaiOt == 4);
        var mealItem = details.FirstOrDefault(d => d.MaPhuCap == 1);
        var holidayItem = details.FirstOrDefault(d =>
            d.LoaiKhoan == "PHU_CAP" && (d.MaLoaiOt == 3 || d.TenKhoanLuu.StartsWith("Phụ cấp đi làm ngày Lễ")));

        var eventDetailIds = details.Select(d => d.MaChiTiet).Where(idVal => idVal > 0).ToList();
        var eventIdByDetailId = new Dictionary<int, int>();
        if (eventDetailIds.Count > 0)
        {
            var settlementEvents = await _context.QuyetToanSuKiens.AsNoTracking()
                .Where(q => q.MaChiTiet.HasValue && eventDetailIds.Contains(q.MaChiTiet.Value))
                .Select(q => new { MaChiTiet = q.MaChiTiet!.Value, q.MaDuAn })
                .ToListAsync();
            foreach (var s in settlementEvents)
                eventIdByDetailId.TryAdd(s.MaChiTiet, s.MaDuAn);

            var assignmentEvents = await _context.PhanCongDuAns.AsNoTracking()
                .Where(p => p.MaChiTiet.HasValue && eventDetailIds.Contains(p.MaChiTiet.Value))
                .Select(p => new { MaChiTiet = p.MaChiTiet!.Value, p.MaDuAn })
                .ToListAsync();
            foreach (var a in assignmentEvents)
                eventIdByDetailId.TryAdd(a.MaChiTiet, a.MaDuAn);
        }

        static int? ResolveEventId(ChiTietPhieuLuong d, IReadOnlyDictionary<int, int> map)
        {
            if (map.TryGetValue(d.MaChiTiet, out var id)) return id;
            var match = System.Text.RegularExpressions.Regex.Match(
                $"{d.TenKhoanLuu} {d.GhiChu}",
                @"SK-(\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success && int.TryParse(match.Groups[1].Value, out var parsed) ? parsed : null;
        }

        var eventItems = details
            .Where(d => (d.LoaiKhoan == "PHU_CAP" && d.TenKhoanLuu.StartsWith("Phụ cấp sự kiện"))
                     || (d.LoaiKhoan == "THUONG" && (d.TenKhoanLuu.StartsWith("Thưởng sự kiện")
                                                  || d.TenKhoanLuu.StartsWith("Tiền sự kiện")
                                                  || d.TenKhoanLuu.StartsWith("Thưởng Tiệc cưới")
                                                  || d.TenKhoanLuu.StartsWith("Thưởng Đoàn VIP")
                                                  || d.TenKhoanLuu.StartsWith("Thưởng Gala Dinner")
                                                  || d.TenKhoanLuu.StartsWith("Thưởng MICE")
                                                  || d.TenKhoanLuu.StartsWith("Thưởng Festival")
                                                  || d.TenKhoanLuu.StartsWith("Thưởng dự án")
                                                  || d.GhiChu?.Contains("phân công") == true
                                                  || d.GhiChu?.Contains("Quyết toán sự kiện") == true)))
            .Select(d => new ChiTietKhoanItemViewModel
            {
                MaChiTiet = d.MaChiTiet,
                MaDuAn = ResolveEventId(d, eventIdByDetailId),
                LoaiKhoan = d.LoaiKhoan ?? d.LoaiKhoanLuu,
                TenKhoan = d.TenKhoanLuu,
                SoTien = d.SoTien,
                GhiChu = d.GhiChu,
                CanDelete = false
            }).ToList();

        var otherAllowances = details
            .Where(d => d.LoaiKhoan == "PHU_CAP" && d != nightItem && d != mealItem && d != holidayItem && !eventItems.Any(e => e.MaChiTiet == d.MaChiTiet))
            .Select(d => new ChiTietKhoanItemViewModel
            {
                MaChiTiet = d.MaChiTiet,
                LoaiKhoan = d.LoaiKhoan ?? d.LoaiKhoanLuu,
                TenKhoan = d.TenKhoanLuu,
                SoTien = d.SoTien,
                GhiChu = d.GhiChu,
                CanDelete = d.MaPhuCap == null // Cho phép xóa nếu là dòng điều chỉnh thủ công
            }).ToList();

        var bonusItems = details
            .Where(d => d.LoaiKhoan == "THUONG" && !eventItems.Any(e => e.MaChiTiet == d.MaChiTiet))
            .Select(d => new ChiTietKhoanItemViewModel
            {
                MaChiTiet = d.MaChiTiet,
                LoaiKhoan = d.LoaiKhoan ?? d.LoaiKhoanLuu,
                TenKhoan = d.TenKhoanLuu,
                SoTien = d.SoTien,
                GhiChu = d.GhiChu,
                CanDelete = d.MaKhoan == null
            }).ToList();

        var insuranceDetail = details.FirstOrDefault(d => d.MaKhoanTru == 1)?.ChiTietTruBaoHiems.FirstOrDefault();
        InsuranceDetailViewModel? insuranceVm = null;
        if (insuranceDetail != null)
        {
            insuranceVm = new InsuranceDetailViewModel
            {
                LuongDongBaoHiem = insuranceDetail.LuongDongBaoHiem,
                TyLeBhxh = insuranceDetail.TyLeBhxh,
                TienBhxh = insuranceDetail.TienBhxh,
                TyLeBhyt = insuranceDetail.TyLeBhyt,
                TienBhyt = insuranceDetail.TienBhyt,
                TyLeBhtn = insuranceDetail.TyLeBhtn,
                TienBhtn = insuranceDetail.TienBhtn,
                TongBaoHiem = insuranceDetail.TongBaoHiem
            };
        }

        var fineDetail = details.FirstOrDefault(d => d.MaKhoanTru == 5);
        var violationItems = fineDetail?.ChiTietTruViPhamTamUngs.Select(v => new FineViolationItemViewModel
        {
            LoaiTru = v.LoaiTru,
            SoPhutViPham = v.SoPhutViPham,
            SoTienTru = v.SoTienTru,
            LyDoChiTiet = v.LyDoChiTiet
        }).ToList() ?? [];

        var taxDetail = details.FirstOrDefault(d => d.MaKhoanTru == 4)?.ChiTietTruThueTncns.FirstOrDefault();
        TaxDetailViewModel? taxVm = null;
        if (taxDetail != null)
        {
            taxVm = new TaxDetailViewModel
            {
                ThuNhapChiuThue = taxDetail.ThuNhapChiuThue,
                GiamTruBanThan = taxDetail.GiamTruBanThan,
                SoNguoiPhuThuoc = taxDetail.SoNguoiPhuThuoc,
                GiamTruPhuThuoc = taxDetail.GiamTruPhuThuoc,
                ThuNhapTinhThue = taxDetail.ThuNhapTinhThue,
                TienThue = taxDetail.TienThue
            };
        }

        var advanceItems = details
            .Where(d => d.LoaiKhoan == "KHAU_TRU" && d.MaKhoanTru != 1 && d.MaKhoanTru != 4 && d.MaKhoanTru != 5)
            .Select(d => new ChiTietKhoanItemViewModel
            {
                MaChiTiet = d.MaChiTiet,
                LoaiKhoan = d.LoaiKhoan ?? d.LoaiKhoanLuu,
                TenKhoan = d.TenKhoanLuu,
                SoTien = d.SoTien,
                GhiChu = d.GhiChu,
                CanDelete = true
            }).ToList();

        // 1. Phân loại vi phạm giờ giấc & kỷ luật
        var lateItems = violationItems.Where(v => v.LoaiTru == "DI_TRE").ToList();
        var earlyItems = violationItems.Where(v => v.LoaiTru == "VE_SOM").ToList();
        var missItems = violationItems.Where(v => v.LoaiTru == "KY_LUAT" || v.LyDoChiTiet.Contains("Bỏ ca")).ToList();

        int soLanDiMuon = lateItems.Count;
        int tongPhutDiMuon = lateItems.Sum(v => v.SoPhutViPham);
        int soLanVeSom = earlyItems.Count;
        int tongPhutVeSom = earlyItems.Sum(v => v.SoPhutViPham);
        int soCaBo = missItems.Count;

        // 2. Nạp dữ liệu phân ca & đơn từ chấm công thực tế trong kỳ
        decimal ngayDiLam = 0;
        decimal ngayNghiPhep = 0;
        decimal ngayNghiKhongLuong = 0;
        decimal tongGioOt = 0;
        decimal gioOtThuong = 0;
        decimal gioOtCuoiTuan = 0;
        decimal gioOtNgayLe = 0;
        var overtimeShiftDetails = new List<OvertimeShiftDetailItemViewModel>();
        var nightShiftDetails = new List<NightShiftDetailItemViewModel>();
        var holidayShiftDetails = new List<HolidayShiftDetailItemViewModel>();
        var donGiaNgay = payslip.LuongCoBan > 0 ? (payslip.LuongCoBan / 26m) : 0m;
        var donGiaGio = donGiaNgay > 0 ? (donGiaNgay / 8m) : 0m;
        var holidayOtRate = await _context.CauHinhTangCas.AsNoTracking()
            .Where(x => x.MaLoaiOt == 3 && x.HeSo > 0)
            .Select(x => (decimal?)x.HeSo)
            .FirstOrDefaultAsync() ?? SalaryConstants.OVERTIME_HOLIDAY_RATE;
        var heSoPhuTroiLe = Math.Max(0m, holidayOtRate - 1.0m);

        if (ky != null)
        {
            var empShifts = await _context.PhanCas
                .AsNoTracking()
                .Include(s => s.CaLamViec)
                .Include(s => s.ChamCong)
                .Where(s => s.MaNhanVien == payslip.MaNhanVien
                         && s.NgayLamViec >= ky.TuNgay
                         && s.NgayLamViec <= ky.DenNgay)
                .ToListAsync();

            var empLeaves = await _context.DonTus
                .AsNoTracking()
                .Include(r => r.LoaiDon)
                .Where(r => r.MaNhanVien == payslip.MaNhanVien
                         && r.TrangThai == "DA_DUYET"
                         && r.TuNgay <= ky.DenNgay
                         && r.DenNgay >= ky.TuNgay)
                .ToListAsync();

            if (empShifts.Count > 0)
            {
                var summary = AttendanceSummaryCalculator.Calculate(
                    payslip.MaNhanVien, nv?.HoTen ?? "", ky.TuNgay, ky.DenNgay, empShifts,
                    empLeaves.Where(r => r.LoaiDon?.CoHuongLuong == true));

                ngayDiLam = (decimal)summary.WorkedDays;
                ngayNghiPhep = (decimal)summary.PaidLeaveDays;

                var unpaidRequests = empLeaves.Where(r => r.LoaiDon?.CoHuongLuong == false).ToList();
                foreach (var r in unpaidRequests)
                {
                    var start = Math.Max(ky.TuNgay.DayNumber, r.TuNgay.DayNumber);
                    var end = Math.Min(ky.DenNgay.DayNumber, r.DenNgay.DayNumber);
                    if (end >= start) ngayNghiKhongLuong += (end - start + 1);
                }

                if (soCaBo == 0)
                {
                    var nowUtc = DateTimeOffset.UtcNow;
                    var today = DateOnly.FromDateTime(DateTime.Today);
                    soCaBo = empShifts.Count(s =>
                    {
                        var hasApprovedLeave = empLeaves.Any(l => l.TuNgay <= s.NgayLamViec && l.DenNgay >= s.NgayLamViec);
                        return AttendancePayrollPolicy.IsUnexcusedAbsence(s, hasApprovedLeave, ky.DenNgay, nowUtc, today);
                    });
                }

                var periodHolidays = await _holidayService.GetHolidaysInRangeAsync(ky.TuNgay, ky.DenNgay);

                foreach (var s in empShifts.Where(s => s.ChamCong is { GioTangCaOt: > 0 }).OrderBy(s => s.NgayLamViec))
                {
                    var ot = s.ChamCong!.GioTangCaOt;
                    tongGioOt += ot;
                    string loaiOt;
                    decimal heSo;
                    if (_holidayService.IsHolidayForShift(s.NgayLamViec, s.CaLamViec?.LoaiCa ?? nv?.ChucVu?.CheDoLamViec, periodHolidays))
                    {
                        gioOtNgayLe += ot;
                        loaiOt = "Làm thêm ngày Lễ, Tết";
                        heSo = holidayOtRate;
                    }
                    else if (s.NgayLamViec.DayOfWeek == DayOfWeek.Sunday)
                    {
                        gioOtCuoiTuan += ot;
                        loaiOt = "Làm thêm ngày nghỉ tuần";
                        heSo = 2.0m;
                    }
                    else
                    {
                        gioOtThuong += ot;
                        loaiOt = "Làm thêm ngày thường";
                        heSo = 1.5m;
                    }

                    var thanhTien = Math.Round(ot * donGiaGio * heSo, MidpointRounding.AwayFromZero);
                    overtimeShiftDetails.Add(new OvertimeShiftDetailItemViewModel
                    {
                        NgayLamViec = s.NgayLamViec,
                        TenCa = s.CaLamViec?.TenCa ?? "Ca làm việc",
                        GioBatDau = s.CaLamViec?.GioBatDau,
                        GioKetThuc = s.CaLamViec?.GioKetThuc,
                        SoGioOt = ot,
                        LoaiOt = loaiOt,
                        HeSo = heSo,
                        DonGiaGio = donGiaGio,
                        ThanhTien = thanhTien,
                        GioCheckIn = s.ChamCong.GioCheckIn,
                        GioCheckOut = s.ChamCong.GioCheckOut,
                        GhiChu = s.GhiChuOt
                    });
                }

                var nightShifts = empShifts.Where(s =>
                    (s.CaLamViec is { QuaDem: true } ||
                     (s.CaLamViec?.TenCa != null && s.CaLamViec.TenCa.Contains("đêm", StringComparison.OrdinalIgnoreCase)) ||
                     (s.CaLamViec != null && s.CaLamViec.GioBatDau >= new TimeOnly(21, 0))) &&
                    ((s.ChamCong != null && s.ChamCong.GioCheckIn != null && s.ChamCong.GioCheckOut != null) ||
                     (s.ChamCong != null && (s.ChamCong.TrangThai == "CO_MAT" || s.ChamCong.TrangThai == "DUNG_GIO" || s.ChamCong.TrangThai == "DI_TRE")))
                ).OrderBy(s => s.NgayLamViec);

                foreach (var s in nightShifts)
                {
                    var gioChuan = s.CaLamViec?.GioLamChuan ?? 8m;
                    var thanhTien = Math.Round(gioChuan * donGiaGio * 0.30m, MidpointRounding.AwayFromZero);
                    nightShiftDetails.Add(new NightShiftDetailItemViewModel
                    {
                        NgayLamViec = s.NgayLamViec,
                        TenCa = s.CaLamViec?.TenCa ?? "Ca đêm",
                        GioBatDau = s.CaLamViec?.GioBatDau,
                        GioKetThuc = s.CaLamViec?.GioKetThuc,
                        GioChuan = gioChuan,
                        TyLePhuCap = 30m,
                        DonGiaGio = donGiaGio,
                        ThanhTien = thanhTien,
                        GioCheckIn = s.ChamCong?.GioCheckIn,
                        GioCheckOut = s.ChamCong?.GioCheckOut
                    });
                }

                foreach (var s in empShifts
                    .Where(s => _holidayService.IsHolidayForShift(s.NgayLamViec, s.CaLamViec?.LoaiCa ?? nv?.ChucVu?.CheDoLamViec, periodHolidays)
                        && s.ChamCong is { GioCheckIn: not null, GioCheckOut: not null })
                    .OrderBy(s => s.NgayLamViec)
                    .ThenBy(s => s.BatDauDuKien))
                {
                    var gioChuan = s.CaLamViec?.GioLamChuan ?? 8m;
                    var thanhTien = Math.Round(gioChuan * donGiaGio * heSoPhuTroiLe, MidpointRounding.AwayFromZero);
                    var tenNgayLe = periodHolidays.TryGetValue(s.NgayLamViec, out var holInfo)
                        ? holInfo.TenNgayLe
                        : "Ngày Lễ, Tết";
                    holidayShiftDetails.Add(new HolidayShiftDetailItemViewModel
                    {
                        NgayLamViec = s.NgayLamViec,
                        TenNgayLe = tenNgayLe,
                        TenCa = s.CaLamViec?.TenCa ?? "Ca làm việc",
                        GioBatDau = s.CaLamViec?.GioBatDau,
                        GioKetThuc = s.CaLamViec?.GioKetThuc,
                        GioChuan = gioChuan,
                        HeSoPhuTroi = heSoPhuTroiLe,
                        DonGiaGio = donGiaGio,
                        ThanhTien = thanhTien,
                        GioCheckIn = s.ChamCong!.GioCheckIn,
                        GioCheckOut = s.ChamCong.GioCheckOut
                    });
                }
            }
            else
            {
                ngayDiLam = payslip.NgayCongThucTe;
            }
        }
        else
        {
            ngayDiLam = payslip.NgayCongThucTe;
        }

        if (ngayDiLam == 0 && ngayNghiPhep == 0 && payslip.NgayCongThucTe > 0)
        {
            ngayDiLam = payslip.NgayCongThucTe;
        }

        // Bổ sung phân tích giờ OT từ ghi chú nếu bảng ca chưa có chi tiết
        if (tongGioOt == 0 && overtimeItems.Count > 0)
        {
            foreach (var ot in overtimeItems)
            {
                if (!string.IsNullOrEmpty(ot.GhiChu))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(ot.GhiChu, @"([\d\.,]+)\s*giờ");
                    if (match.Success && decimal.TryParse(match.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var hours))
                    {
                        tongGioOt += hours;
                        if (ot.TenKhoan.Contains("Lễ") || ot.TenKhoan.Contains("Tết")) gioOtNgayLe += hours;
                        else if (ot.TenKhoan.Contains("nghỉ") || ot.TenKhoan.Contains("tuần")) gioOtCuoiTuan += hours;
                        else gioOtThuong += hours;
                    }
                }
            }
        }

        var model = new PhieuLuongDetailViewModel
        {
            MaPhieuLuong = payslip.MaPhieuLuong,
            MaNhanVien = payslip.MaNhanVien,
            HoTen = nv?.HoTen ?? "N/A",
            PhongBan = nv?.PhongBan?.TenPhongBan ?? "N/A",
            ChucVu = nv?.ChucVu?.TenChucVu ?? "N/A",
            Email = nv?.EmailCongVu ?? "N/A",
            DienThoai = nv?.DienThoai ?? "N/A",
            Thang = ky?.Thang ?? 0,
            Nam = ky?.Nam ?? 0,
            TuNgay = ky?.TuNgay ?? DateOnly.MinValue,
            DenNgay = ky?.DenNgay ?? DateOnly.MinValue,
            TrangThai = payslip.TrangThai,
            PeriodStatus = ky?.TrangThai ?? SalaryConstants.PERIOD_OPEN,
            LuongCoBan = payslip.LuongCoBan,
            NgayCongThucTe = payslip.NgayCongThucTe,
            NgayDiLam = ngayDiLam,
            NgayNghiPhep = ngayNghiPhep,
            NgayNghiKhongLuong = ngayNghiKhongLuong,
            SoCaBo = soCaBo,
            TongGioOt = tongGioOt,
            GioOtThuong = gioOtThuong,
            GioOtCuoiTuan = gioOtCuoiTuan,
            GioOtNgayLe = gioOtNgayLe,
            SoLanDiMuon = soLanDiMuon,
            TongPhutDiMuon = tongPhutDiMuon,
            SoLanVeSom = soLanVeSom,
            TongPhutVeSom = tongPhutVeSom,
            TienLuongCong = payslip.TienLuongCong,
            OvertimeItems = overtimeItems,
            OvertimeShiftDetails = overtimeShiftDetails,
            TienTangCa = payslip.TienTangCa,
            NightShiftItem = nightItem != null ? new ChiTietKhoanItemViewModel
            {
                MaChiTiet = nightItem.MaChiTiet,
                LoaiKhoan = nightItem.LoaiKhoan ?? nightItem.LoaiKhoanLuu,
                TenKhoan = nightItem.TenKhoanLuu,
                SoTien = nightItem.SoTien,
                GhiChu = nightItem.GhiChu
            } : null,
            NightShiftDetails = nightShiftDetails,
            MealAllowanceItem = mealItem != null ? new ChiTietKhoanItemViewModel
            {
                MaChiTiet = mealItem.MaChiTiet,
                LoaiKhoan = mealItem.LoaiKhoan ?? mealItem.LoaiKhoanLuu,
                TenKhoan = mealItem.TenKhoanLuu,
                SoTien = mealItem.SoTien,
                GhiChu = mealItem.GhiChu
            } : null,
            HolidayWorkItem = holidayItem != null ? new ChiTietKhoanItemViewModel
            {
                MaChiTiet = holidayItem.MaChiTiet,
                LoaiKhoan = holidayItem.LoaiKhoan ?? holidayItem.LoaiKhoanLuu,
                TenKhoan = holidayItem.TenKhoanLuu,
                SoTien = holidayItem.SoTien,
                GhiChu = holidayItem.GhiChu
            } : null,
            HolidayShiftDetails = holidayShiftDetails,
            OtherAllowances = otherAllowances,
            EventAllowances = eventItems,
            EventSettlementDetails = await BuildEventSettlementDetailsAsync(payslip.MaNhanVien, eventItems),
            TongPhuCap = payslip.TongPhuCap,
            BonusItems = bonusItems,
            TongThuong = payslip.TongThuong,
            Insurance = insuranceVm,
            Violations = violationItems,
            TongTienPhat = fineDetail?.SoTien ?? 0m,
            Tax = taxVm,
            AdvanceItems = advanceItems,
            TongKhauTru = payslip.TongKhauTru,
            ThucNhan = payslip.ThucNhan,
            ThucNhanBangChu = VietnameseNumberToWords.ConvertToWords(payslip.ThucNhan),
            AvailablePeriods = await LoadAvailablePeriodsAsync(payslip.MaNhanVien),
            AdjustInput = new AdjustSalaryItemInput { MaPhieuLuong = payslip.MaPhieuLuong },
            CanEdit = IsHR && ky != null && ky.TrangThai != SalaryConstants.PERIOD_LOCKED && ky.TrangThai != "DA_DUYET"
                && !ky.NgayGuiDuyet.HasValue && !ky.NgayDuyet.HasValue,
            IsHR = IsHR,
            SuccessMessage = TempData["Success"]?.ToString(),
            ErrorMessage = TempData["Error"]?.ToString()
        };

        return (null, model);
    }

    private async Task<List<EventSettlementDetailItemViewModel>> BuildEventSettlementDetailsAsync(
        int maNhanVien,
        List<ChiTietKhoanItemViewModel> eventItems)
    {
        if (eventItems.Count == 0) return [];

        var detailIds = eventItems.Select(e => e.MaChiTiet).Where(id => id > 0).Distinct().ToList();

        var settlements = detailIds.Count > 0
            ? await _context.QuyetToanSuKiens.AsNoTracking()
                .Include(q => q.DuAn)
                .Where(q => q.MaChiTiet.HasValue && detailIds.Contains(q.MaChiTiet.Value))
                .ToListAsync()
            : [];
        var settlementByDetailId = settlements
            .Where(q => q.MaChiTiet.HasValue)
            .GroupBy(q => q.MaChiTiet!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var eventIds = eventItems
            .Select(e => e.MaDuAn)
            .Concat(settlements.Select(s => (int?)s.MaDuAn))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var eventsById = eventIds.Count > 0
            ? await _context.DuAns.AsNoTracking()
                .Where(d => eventIds.Contains(d.MaDuAn))
                .ToDictionaryAsync(d => d.MaDuAn)
            : new Dictionary<int, DuAn>();

        var assignments = eventIds.Count > 0
            ? await _context.PhanCongDuAns.AsNoTracking()
                .Include(p => p.CongThucTes)
                .Include(p => p.PhanCa)
                    .ThenInclude(pc => pc!.CaLamViec)
                .Where(p => p.MaNhanVien == maNhanVien
                         && eventIds.Contains(p.MaDuAn)
                         && p.TrangThaiThamGia != "HUY_PHAN_CONG"
                         && p.TrangThaiThamGia != "DA_HUY")
                .OrderBy(p => p.BatDau)
                .ToListAsync()
            : [];
        var assignmentsByEventId = assignments
            .GroupBy(p => p.MaDuAn)
            .ToDictionary(g => g.Key, g => g.ToList());

        var approverIds = settlements.Select(s => s.MaNguoiDuyet)
            .Concat(eventsById.Values.Where(d => d.MaNguoiNghiemThu.HasValue).Select(d => d.MaNguoiNghiemThu!.Value))
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        var approverNames = approverIds.Count > 0
            ? await _context.NhanViens.AsNoTracking()
                .Where(n => approverIds.Contains(n.MaNhanVien))
                .ToDictionaryAsync(n => n.MaNhanVien, n => n.HoTen)
            : new Dictionary<int, string>();

        var result = new List<EventSettlementDetailItemViewModel>(eventItems.Count);
        foreach (var item in eventItems)
        {
            settlementByDetailId.TryGetValue(item.MaChiTiet, out var settlement);
            var maDuAn = settlement?.MaDuAn ?? item.MaDuAn;
            DuAn? duAn = settlement?.DuAn;
            if (duAn == null && maDuAn.HasValue)
                eventsById.TryGetValue(maDuAn.Value, out duAn);

            var empAssignments = maDuAn.HasValue && assignmentsByEventId.TryGetValue(maDuAn.Value, out var foundAssignments)
                ? foundAssignments
                : [];

            var slices = settlement != null ? ParseEventPaySlices(settlement.CanCuTinh) : [];
            var recordedWorks = empAssignments
                .SelectMany(a => a.CongThucTes)
                .Where(w => settlement == null || HourlyEventRules.WorkMonth(w.BatDau) == settlement.ThangPhatSinh)
                .OrderBy(w => w.BatDau)
                .ToList();
            if (recordedWorks.Count == 0)
                recordedWorks = empAssignments.SelectMany(a => a.CongThucTes).OrderBy(w => w.BatDau).ToList();

            DateTimeOffset? thamGiaBatDau = recordedWorks.Count > 0
                ? recordedWorks.Min(w => w.BatDau)
                : (slices.Count > 0 ? slices.Min(s => s.BatDau) : null);
            DateTimeOffset? thamGiaKetThuc = recordedWorks.Count > 0
                ? recordedWorks.Max(w => w.KetThuc)
                : (slices.Count > 0 ? slices.Max(s => s.KetThuc) : null);
            var soPhutThamGia = recordedWorks.Count > 0
                ? recordedWorks.Sum(w => (decimal)(w.KetThuc - w.BatDau).TotalMinutes)
                : (slices.Count > 0 ? slices.Sum(s => s.SoPhut) : settlement?.SoPhut ?? 0m);

            var plannedAssignments = empAssignments.Where(a => a.KetThuc > a.BatDau).ToList();
            DateTimeOffset? phanCongBatDau = plannedAssignments.Count > 0 ? plannedAssignments.Min(a => a.BatDau) : null;
            DateTimeOffset? phanCongKetThuc = plannedAssignments.Count > 0 ? plannedAssignments.Max(a => a.KetThuc) : null;
            var soPhutPhanCong = plannedAssignments.Sum(a => (decimal)(a.KetThuc - a.BatDau).TotalMinutes);

            var vaiTros = empAssignments.Select(a => a.VaiTroDuAn).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
            var caNguons = empAssignments
                .Select(a => a.PhanCa?.CaLamViec?.TenCa)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct()
                .ToList();
            var rawRating = empAssignments.Select(a => a.DanhGia).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
            var danhGia = string.IsNullOrWhiteSpace(rawRating)
                ? string.Empty
                : HotelEventRules.RatingLabels.GetValueOrDefault(rawRating, rawRating);

            var approverId = settlement?.MaNguoiDuyet ?? duAn?.MaNguoiNghiemThu ?? 0;
            approverNames.TryGetValue(approverId, out var nguoiNghiemThu);

            var firstSlice = slices.FirstOrDefault();
            var soPhutNghiemThu = settlement?.SoPhut ?? soPhutThamGia;
            var heSo = firstSlice?.HeSo ?? 0m;
            var donGiaGio = firstSlice?.DonGiaGio
                ?? (soPhutNghiemThu > 0 ? Math.Round(item.SoTien / (soPhutNghiemThu / 60m), 0) : 0m);

            result.Add(new EventSettlementDetailItemViewModel
            {
                MaChiTiet = item.MaChiTiet,
                MaQuyetToan = settlement?.MaQuyetToan,
                MaDuAn = maDuAn,
                TenKhoan = item.TenKhoan,
                TenSuKien = !string.IsNullOrWhiteSpace(duAn?.TenDuAn) ? duAn!.TenDuAn : item.TenKhoan,
                LoaiSuKien = duAn != null ? HotelEventRules.TypeLabels.GetValueOrDefault(duAn.LoaiDuAn, duAn.LoaiDuAn) : string.Empty,
                DiaDiem = duAn != null ? HotelEventRules.VenueLabel(duAn.DiaDiem) : string.Empty,
                SuKienBatDau = duAn?.NgayBatDau,
                SuKienKetThuc = duAn?.NgayKetThuc,
                VaiTro = string.Join(", ", vaiTros),
                TenCaNguon = string.Join(", ", caNguons),
                DanhGia = danhGia,
                ThangPhatSinh = settlement?.ThangPhatSinh,
                PhanCongBatDau = phanCongBatDau,
                PhanCongKetThuc = phanCongKetThuc,
                SoPhutPhanCong = soPhutPhanCong,
                ThamGiaBatDau = thamGiaBatDau,
                ThamGiaKetThuc = thamGiaKetThuc,
                SoPhutThamGia = soPhutThamGia,
                SoPhutNghiemThu = soPhutNghiemThu,
                NgayNghiemThu = settlement?.NgayDuyet ?? duAn?.NgayNghiemThu,
                NguoiNghiemThu = nguoiNghiemThu ?? string.Empty,
                HeSo = heSo,
                DonGiaGio = donGiaGio,
                SoTien = item.SoTien,
                GhiChu = item.GhiChu,
                LaTheoGio = settlement != null && (duAn?.TinhTheoGio ?? slices.Count > 0),
                Slices = slices
            });
        }

        return result
            .OrderBy(e => e.ThamGiaBatDau ?? e.SuKienBatDau ?? DateTimeOffset.MaxValue)
            .ThenBy(e => e.MaDuAn ?? int.MaxValue)
            .ToList();
    }

    private static List<EventSettlementSliceViewModel> ParseEventPaySlices(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var nodes = doc.RootElement.ValueKind switch
            {
                JsonValueKind.Array => doc.RootElement.EnumerateArray().ToList(),
                JsonValueKind.Object when doc.RootElement.TryGetProperty("Start", out _) => [doc.RootElement],
                _ => []
            };
            var slices = new List<EventSettlementSliceViewModel>(nodes.Count);
            foreach (var node in nodes)
            {
                var parsed = node.Deserialize<EventPaySlice>();
                if (parsed == null || parsed.End <= parsed.Start) continue;
                var slice = node.TryGetProperty(nameof(EventPaySlice.Rate), out _)
                    ? parsed
                    : parsed with { Rate = 1m };
                slices.Add(new EventSettlementSliceViewModel
                {
                    BatDau = slice.Start,
                    KetThuc = slice.End,
                    SoPhut = slice.Minutes,
                    LuongCoBan = slice.MonthlySalary,
                    MaHopDong = slice.ContractId,
                    HeSo = slice.Rate,
                    DonGiaGio = slice.HourlyRate,
                    ThanhTien = Math.Round(slice.UnroundedAmount, 0, MidpointRounding.AwayFromZero)
                });
            }
            return slices;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Lấy danh sách các kỳ lương (tháng/năm) mà nhân viên có phiếu lương và người xem hiện tại được phép truy cập.
    /// </summary>
    private async Task<List<PayslipPeriodOptionViewModel>> LoadAvailablePeriodsAsync(int maNhanVien)
    {
        var rawPeriods = await _context.PhieuLuongs
            .AsNoTracking()
            .Where(p => p.MaNhanVien == maNhanVien && p.KyLuong != null)
            .Select(p => new
            {
                p.MaPhieuLuong,
                p.MaNhanVien,
                p.TrangThai,
                Thang = p.KyLuong!.Thang,
                Nam = p.KyLuong!.Nam,
                TrangThaiKy = p.KyLuong!.TrangThai,
                HasNgayDuyet = p.KyLuong!.NgayDuyet.HasValue
            })
            .OrderByDescending(p => p.Nam)
            .ThenByDescending(p => p.Thang)
            .ThenByDescending(p => p.MaPhieuLuong)
            .ToListAsync();

        var isManager = User.IsInRole("Manager");
        var managerEmployeeId = isManager ? CurrentEmployeeId() : null;

        return rawPeriods
            .Where(p => !isManager
                || ManagerPayrollAccess.CanView(User, managerEmployeeId, p.MaNhanVien, p.TrangThai, p.HasNgayDuyet))
            .GroupBy(p => new { p.Nam, p.Thang })
            .Select(g => g.First())
            .Select(p => new PayslipPeriodOptionViewModel
            {
                MaPhieuLuong = p.MaPhieuLuong,
                Thang = p.Thang,
                Nam = p.Nam,
                TrangThaiKy = p.TrangThaiKy ?? string.Empty
            })
            .ToList();
    }

    [HttpGet]
    public async Task<IActionResult> Print(int id)
    {
        var payslip = await _payrollService.GetPayslipDetailAsync(id);
        if (payslip == null) return NotFound();

        var detailVm = (await Detail(id) as ViewResult)?.Model as PhieuLuongDetailViewModel;
        if (detailVm == null) return NotFound();

        // Kiểm tra bất biến toàn vẹn PRD 05: Net in bắt buộc bằng Gross in - Khấu trừ in
        var diff = Math.Abs(detailVm.ThucNhan - (detailVm.TongGross - detailVm.TongKhauTru));
        if (diff >= 0.01m)
        {
            throw new InvalidOperationException($"Vi phạm bất biến cân bằng phiếu lương #{id}: Thực nhận ({detailVm.ThucNhan}) != Gross ({detailVm.TongGross}) - Khấu trừ ({detailVm.TongKhauTru}). Sai lệch: {diff:N2}đ.");
        }

        return View(detailVm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Adjust(AdjustSalaryItemInput input, string? returnUrl = null)
    {
        var tab = string.Equals(input.LoaiKhoan.Trim(), "KHAU_TRU", StringComparison.OrdinalIgnoreCase)
            ? "khautru"
            : "thunhap";
        if (!IsHR)
        {
            TempData["Error"] = "Chỉ tài khoản Chuyên viên Nhân sự (HR) mới có quyền kiểm tra, đối soát và điều chỉnh số liệu bảng lương nháp.";
            return RedirectBack(returnUrl, input.MaPhieuLuong, "dieuchinh");
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Dữ liệu điều chỉnh không hợp lệ. Vui lòng kiểm tra lại.";
            return RedirectBack(returnUrl, input.MaPhieuLuong, "dieuchinh");
        }

        try
        {
            await _payrollService.AdjustSalaryItemAsync(
                input.MaPhieuLuong,
                input.LoaiKhoan,
                input.TenKhoan,
                input.SoTien,
                input.GhiChu,
                CurrentUserName,
                CurrentUserId);

            TempData["Success"] = $"Đã điều chỉnh khoản '{input.TenKhoan}' ({input.SoTien:N0}đ) thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi điều chỉnh khoản lương #{Id}", input.MaPhieuLuong);
            TempData["Error"] = $"Không thể điều chỉnh: {ex.Message}";
        }

        return RedirectBack(returnUrl, input.MaPhieuLuong, tab);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAdjust(int chiTietId, int phieuLuongId, string? returnUrl = null)
    {
        if (!IsHR)
        {
            TempData["Error"] = "Chỉ tài khoản Chuyên viên Nhân sự (HR) mới có quyền xóa khoản điều chỉnh.";
            return RedirectBack(returnUrl, phieuLuongId);
        }

        try
        {
            await _payrollService.DeleteSalaryItemAsync(chiTietId, CurrentUserName, CurrentUserId);
            TempData["Success"] = "Đã xóa khoản điều chỉnh và cập nhật lại phiếu lương thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi xóa khoản điều chỉnh #{Id}", chiTietId);
            TempData["Error"] = $"Không thể xóa: {ex.Message}";
        }

        return RedirectBack(returnUrl, phieuLuongId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RecalculateEmployee(int id, string? returnUrl = null)
    {
        if (!IsHR)
        {
            TempData["Error"] = "Chỉ tài khoản Chuyên viên Nhân sự (HR) mới có quyền tính lại số liệu nhân viên trong giai đoạn rà soát đối chiếu.";
            return RedirectBack(returnUrl, id);
        }

        try
        {
            await _payrollService.RecalculateEmployeeAsync(id, CurrentUserName, CurrentUserId);
            TempData["Success"] = "Đã tính lại toàn bộ phiếu lương cho nhân viên thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi tính lại phiếu lương #{Id}", id);
            TempData["Error"] = $"Không thể tính lại: {ex.Message}";
        }

        return RedirectBack(returnUrl, id);
    }

    private IActionResult RedirectBack(string? returnUrl, int phieuLuongId, string? tab = null)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            if (!string.IsNullOrEmpty(tab) && !returnUrl.Contains("tab="))
            {
                var sep = returnUrl.Contains('?') ? "&" : "?";
                return Redirect(returnUrl + sep + "tab=" + tab);
            }
            return Redirect(returnUrl);
        }
        if (!string.IsNullOrEmpty(tab))
        {
            return RedirectToAction(nameof(Detail), new { id = phieuLuongId, tab });
        }
        return RedirectToAction(nameof(Detail), new { id = phieuLuongId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PublishDraft(PublishDraftPayrollInput input)
    {
        if (!IsHR)
        {
            TempData["Error"] = "Chỉ tài khoản Chuyên viên Nhân sự (HR) mới có quyền phát hành phiếu lương nháp cho nhân viên kiểm tra, đối soát.";
            return RedirectToAction(nameof(Index), new { thang = input.Thang, nam = input.Nam });
        }

        try
        {
            var hanPhanHoi = input.HanPhanHoiTuyChinh.HasValue
                ? new DateTimeOffset(input.HanPhanHoiTuyChinh.Value, TimeSpan.FromHours(7))
                : DateTimeOffset.UtcNow.AddDays(input.SoNgayPhanHoi > 0 ? input.SoNgayPhanHoi : 3);

            await _payrollService.PublishDraftPayslipsAsync(input.MaKyLuong, hanPhanHoi, CurrentUserName, CurrentUserId);
            TempData["Success"] = $"Đã phát hành phiếu lương nháp tháng {input.Thang:D2}/{input.Nam} cho toàn bộ nhân viên đối soát. Hạn chót phản hồi: {hanPhanHoi.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm}!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi phát hành phiếu lương nháp kỳ #{Id}", input.MaKyLuong);
            TempData["Error"] = $"Không thể phát hành bản nháp: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang = input.Thang, nam = input.Nam });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitApproval(int maKyLuong, int thang, int nam)
    {
        if (!IsHR)
        {
            TempData["Error"] = "Chỉ tài khoản Chuyên viên Nhân sự (HR) mới có quyền kiểm tra và Gửi duyệt bảng lương lên Ban Giám Đốc. Tài khoản Quản trị viên/Ban Giám Đốc không gửi duyệt thay HR.";
            return RedirectToAction(nameof(Index), new { thang, nam });
        }

        try
        {
            await _payrollService.SubmitForApprovalAsync(maKyLuong, CurrentUserName, CurrentUserId);
            TempData["Success"] = $"Bộ phận HR ({CurrentUserName}) đã gửi duyệt bảng lương tháng {thang:D2}/{nam} tới Ban Giám Đốc thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi gửi duyệt kỳ #{Id}", maKyLuong);
            TempData["Error"] = $"Không thể gửi duyệt: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang, nam });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int maKyLuong, int thang, int nam)
    {
        if (!IsBoss)
        {
            TempData["Error"] = "Chỉ Ban Giám Đốc / Quản trị viên (Admin/Manager) mới có thẩm quyền Phê duyệt bảng lương.";
            return RedirectToAction(nameof(Index), new { thang, nam });
        }

        try
        {
            await _payrollService.ApprovePayrollAsync(maKyLuong, CurrentUserName, CurrentUserId);
            TempData["Success"] = $"Ban Giám Đốc / Sếp ({CurrentUserName}) đã phê duyệt bảng lương tháng {thang:D2}/{nam} thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi duyệt kỳ #{Id}", maKyLuong);
            TempData["Error"] = $"Không thể duyệt: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang, nam });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(RejectPayrollInput input, int thang, int nam)
    {
        if (!IsBoss)
        {
            TempData["Error"] = "Chỉ Ban Giám Đốc / Quản trị viên (Admin/Manager) mới có quyền Từ chối bảng lương.";
            return RedirectToAction(nameof(Index), new { thang, nam });
        }

        if (string.IsNullOrWhiteSpace(input.LyDo))
        {
            TempData["Error"] = "Vui lòng nhập lý do từ chối bảng lương.";
            return RedirectToAction(nameof(Index), new { thang, nam });
        }

        try
        {
            await _payrollService.RejectPayrollAsync(input.MaKyLuong, CurrentUserName, input.LyDo, CurrentUserId);
            TempData["Success"] = $"Sếp ({CurrentUserName}) đã từ chối bảng lương tháng {thang:D2}/{nam} và chuyển lại cho bộ phận HR rà soát kèm lý do.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi từ chối kỳ #{Id}", input.MaKyLuong);
            TempData["Error"] = $"Không thể từ chối: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang, nam });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Lock(int maKyLuong, int thang, int nam)
    {
        if (!IsHR)
        {
            TempData["Error"] = "Bạn không có quyền khóa sổ bảng lương.";
            return RedirectToAction(nameof(Index), new { thang, nam });
        }

        try
        {
            await _payrollService.LockPayrollAsync(maKyLuong, CurrentUserName, CurrentUserId);
            TempData["Success"] = $"Đã khóa sổ bảng lương tháng {thang:D2}/{nam}. Bảng lương đã đóng băng an toàn và tự động phát hành gửi toàn bộ phiếu lương tới ứng dụng Mobile của nhân viên!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi khóa sổ kỳ #{Id}", maKyLuong);
            TempData["Error"] = $"Không thể khóa sổ: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang, nam });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish(int maKyLuong, int thang, int nam)
    {
        if (!IsHR) return Forbid();

        try
        {
            await _payrollService.PublishPayslipsAsync(maKyLuong, CurrentUserName, CurrentUserId);
            TempData["Success"] = $"Đã gửi phiếu lương tháng {thang:D2}/{nam} tới ứng dụng di động của nhân viên thành công!";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi phát hành phiếu lương #{Id}", maKyLuong);
            TempData["Error"] = $"Không thể gửi phiếu lương: {ex.Message}";
        }

        return RedirectToAction(nameof(Index), new { thang, nam });
    }

    [HttpGet]
    public async Task<IActionResult> ExportBankTransfer(int maKyLuong)
    {
        if (!IsHR) return Forbid();

        try
        {
            var (fileName, content) = await _payrollService.ExportBankTransferFileAsync(maKyLuong);
            return File(content, "text/csv; charset=utf-8", fileName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi xuất file chuyển khoản #{Id}", maKyLuong);
            TempData["Error"] = $"Không thể xuất file chuyển khoản: {ex.Message}";
            return RedirectToAction(nameof(Index));
        }
    }
}
