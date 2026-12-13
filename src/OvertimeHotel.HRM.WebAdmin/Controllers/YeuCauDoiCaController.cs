using OvertimeHotel.HRM.WebAdmin.Services;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.Core.Policies;
using OvertimeHotel.HRM.Data.Context;
using OvertimeHotel.HRM.WebAdmin.Models;
using OvertimeHotel.HRM.WebAdmin.Security;

namespace OvertimeHotel.HRM.WebAdmin.Controllers;

/// <summary>
/// Quản lý yêu cầu đổi ca giữa hai nhân viên (PRD 3.4).
///
/// <para>
/// <b>Ai làm gì.</b> Nhân viên nộp yêu cầu từ Mobile App; Quản lý bộ phận và
/// Phòng HR duyệt trên Web Admin. Ở đây cũng cho phép Quản lý/HR <b>tạo hộ</b>
/// yêu cầu — thực tế khách sạn vẫn nhận đề nghị đổi ca qua điện thoại hoặc giấy,
/// và bắt buộc phải ghi lại được vì sao lịch đổi.
/// </para>
///
/// <para>
/// <b>Vì sao duyệt lại phải kiểm tra lần nữa.</b> Từ lúc nhân viên gửi đến lúc
/// Quản lý bấm duyệt có thể đã vài ngày, trong khoảng đó hai người có thể được
/// xếp thêm ca khác. Kiểm tra đúng một lần ở bước tạo thì yêu cầu cũ vẫn duyệt
/// được và tạo ra lịch vi phạm khoảng nghỉ.
/// </para>
/// </summary>
[Authorize(Policy = PermissionCodes.ViewShiftSwaps)]
public class YeuCauDoiCaController : Controller
{
    private const string STATUS_CHO_NGUOI_NHAN = "CHO_NGUOI_NHAN";
    private const string STATUS_CHO_DUYET = "CHO_DUYET";
    private const string STATUS_DA_DUYET = "DA_DUYET";
    private const string STATUS_TU_CHOI = "TU_CHOI";
    private const string STATUS_DA_HUY = "DA_HUY";

    /// <summary>
    /// Số ngày tới được phép chọn ca khi tạo yêu cầu. Lịch phân ca lập theo tuần;
    /// 30 ngày đủ để phủ trọn tháng đang xếp mà danh sách chọn vẫn đọc được.
    /// </summary>
    private const int SO_NGAY_TOI_CHON_CA = ShiftSwapPolicy.MaxAdvanceDays;

    private const int PAGE_SIZE = 10;

    private readonly AppDbContext _context;
    private readonly ILogger<YeuCauDoiCaController> _logger;

    public YeuCauDoiCaController(AppDbContext context, ILogger<YeuCauDoiCaController> logger)
    {
        _context = context;
        _logger = logger;
    }

    // =====================================================================
    //  INDEX — DANH SÁCH YÊU CẦU
    // =====================================================================
    // Hàm nạp danh sách Yêu cầu đổi ca từ CSDL kèm tìm kiếm, lọc trạng thái/từ khóa và phân trang (Load DB + Search).
    [HttpGet]
    public async Task<IActionResult> Index(string? trangThai, string? keyword, int page = 1)
    {
        trangThai = IsKnownStatus(trangThai) ? trangThai : null;
        keyword = keyword?.Trim();
        page = Math.Max(1, page);

        var scopeDept = GetManagerDepartmentScope();

        var baseQuery = _context.YeuCauDoiCas
            .AsNoTracking()
            .Include(y => y.NhanVienGui)!.ThenInclude(n => n!.PhongBan)
            .Include(y => y.NhanVienNhan)!.ThenInclude(n => n!.PhongBan)
            .Include(y => y.PhanCaGui)!.ThenInclude(p => p!.CaLamViec)
            .Include(y => y.PhanCaNhan)!.ThenInclude(p => p!.CaLamViec)
            .Include(y => y.NguoiDuyet)
            .AsQueryable();

        if (scopeDept.HasValue)
        {
            // Quản lý chỉ thấy yêu cầu liên quan bộ phận mình — ở vai trò nào
            // trong giao dịch cũng tính: người nhường hoặc người nhận.
            if (scopeDept.Value <= 0)
            {
                baseQuery = baseQuery.Where(_ => false);
            }
            else
            {
                baseQuery = baseQuery.Where(y =>
                    (y.NhanVienGui != null && y.NhanVienGui.MaPhongBan == scopeDept.Value) ||
                    (y.NhanVienNhan != null && y.NhanVienNhan.MaPhongBan == scopeDept.Value));
            }
        }

        // Responses can be written by another WebAdmin instance; its local cache
        // invalidation cannot refresh this process. Always read the current state.
        var visibleItems = await baseQuery.ToListAsync();
        baseQuery = visibleItems.AsQueryable();
        var query = baseQuery;

        if (!string.IsNullOrWhiteSpace(trangThai))
        {
            query = query.Where(y => y.TrangThai == trangThai);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var value = keyword.ToLowerInvariant();
            query = query.Where(y =>
                (y.NhanVienGui != null &&
                    (y.NhanVienGui.Ho + " " + y.NhanVienGui.Ten).ToLower().Contains(value)) ||
                (y.NhanVienNhan != null &&
                    (y.NhanVienNhan.Ho + " " + y.NhanVienNhan.Ten).ToLower().Contains(value)) ||
                y.LyDo.ToLower().Contains(value));
        }

        var totalFiltered = query.Count();
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalFiltered / (double)PAGE_SIZE));
        var pageNumber = Math.Clamp(page, 1, totalPages);

        var items = query
            .OrderBy(y => y.TrangThai == STATUS_CHO_DUYET ? 0 : (y.TrangThai == STATUS_CHO_NGUOI_NHAN ? 1 : 2))
            .ThenByDescending(y => y.NgayGui)
            .Skip((pageNumber - 1) * PAGE_SIZE)
            .Take(PAGE_SIZE)
            .Select(y => new YeuCauDoiCaItemViewModel
            {
                MaYeuCau = y.MaYeuCau,
                MaPhanCaGui = y.MaPhanCaGui,
                MaPhanCaNhan = y.MaPhanCaNhan,
                MaNhanVienGui = y.MaNhanVienGui,
                MaNhanVienNhan = y.MaNhanVienNhan,
                TenNguoiGui = y.NhanVienGui == null ? "NV #" + y.MaNhanVienGui : (y.NhanVienGui.Ho + " " + y.NhanVienGui.Ten).Trim(),
                MaNguoiGuiFormat = "NV-" + y.MaNhanVienGui,
                TenPhongBanNguoiGui = y.NhanVienGui == null || y.NhanVienGui.PhongBan == null ? "—" : y.NhanVienGui.PhongBan.TenPhongBan,
                TenNguoiNhan = y.NhanVienNhan == null ? "NV #" + y.MaNhanVienNhan : (y.NhanVienNhan.Ho + " " + y.NhanVienNhan.Ten).Trim(),
                MaNguoiNhanFormat = "NV-" + y.MaNhanVienNhan,
                TenPhongBanNguoiNhan = y.NhanVienNhan == null || y.NhanVienNhan.PhongBan == null ? "—" : y.NhanVienNhan.PhongBan.TenPhongBan,
                NgayCaGui = y.PhanCaGui == null ? DateOnly.MinValue : y.PhanCaGui.NgayLamViec,
                TenCaGui = y.PhanCaGui == null || y.PhanCaGui.CaLamViec == null ? "—" : y.PhanCaGui.CaLamViec.TenCa,
                GioCaGui = y.PhanCaGui == null || y.PhanCaGui.CaLamViec == null
                    ? "—"
                    : y.PhanCaGui.CaLamViec.GioBatDau.ToString("HH:mm") + " – " + y.PhanCaGui.CaLamViec.GioKetThuc.ToString("HH:mm"),
                NgayCaNhan = y.PhanCaNhan == null ? DateOnly.MinValue : y.PhanCaNhan.NgayLamViec,
                TenCaNhan = y.PhanCaNhan == null || y.PhanCaNhan.CaLamViec == null ? "—" : y.PhanCaNhan.CaLamViec.TenCa,
                GioCaNhan = y.PhanCaNhan == null || y.PhanCaNhan.CaLamViec == null
                    ? "—"
                    : y.PhanCaNhan.CaLamViec.GioBatDau.ToString("HH:mm") + " – " + y.PhanCaNhan.CaLamViec.GioKetThuc.ToString("HH:mm"),
                LyDo = y.LyDo,
                TrangThai = y.TrangThai,
                BenTuChoi = y.BenTuChoi,
                PhanHoiNguoiNhan = y.PhanHoiNguoiNhan,
                NgayNguoiNhanPhanHoi = y.NgayNguoiNhanPhanHoi,
                TenNguoiDuyet = y.NguoiDuyet == null ? null : (y.NguoiDuyet.Ho + " " + y.NguoiDuyet.Ten).Trim(),
                NgayGui = y.NgayGui,
                NgayDuyet = y.NgayDuyet,
                PhanHoiDuyet = y.PhanHoiDuyet
            })
            .ToList();

        string? tenPhamVi = null;
        if (scopeDept is > 0)
        {
            tenPhamVi = await _context.PhongBans.AsNoTracking()
                .Where(p => p.MaPhongBan == scopeDept.Value)
                .Select(p => p.TenPhongBan)
                .FirstOrDefaultAsync();
        }

        var model = new YeuCauDoiCaIndexViewModel
        {
            TrangThai = trangThai,
            Keyword = keyword,
            TrangThaiOptions = BuildStatusOptions(trangThai),
            Items = items,
            TongYeuCau = baseQuery.Count(),
            ChoNguoiNhan = baseQuery.Count(y => y.TrangThai == STATUS_CHO_NGUOI_NHAN),
            ChoDuyet = baseQuery.Count(y => y.TrangThai == STATUS_CHO_DUYET),
            DaDuyet = baseQuery.Count(y => y.TrangThai == STATUS_DA_DUYET),
            TuChoi = baseQuery.Count(y => y.TrangThai == STATUS_TU_CHOI),
            DaHuy = baseQuery.Count(y => y.TrangThai == STATUS_DA_HUY),
            CoQuyenDuyet = User.HasPermission(PermissionCodes.ApproveShiftSwaps),
            CurrentEmployeeId = GetCurrentEmployeeId(),
            BiGioiHanTheoBoPhan = scopeDept.HasValue,
            TenPhamViPhongBan = tenPhamVi,
            PageNumber = pageNumber,
            PageSize = PAGE_SIZE,
            TotalPages = totalPages,
            TotalFilteredItems = totalFiltered
        };

        // Điều hướng tuần/tháng, lọc trạng thái và phân trang đều phải cập nhật
        // tại chỗ — trả partial cho AJAX để _Layout không bị dựng lại.
        if (IsAjaxRequest())
        {
            return PartialView("_YeuCauDoiCaTable", model);
        }

        return View(model);
    }

    // =====================================================================
    //  CREATE — TẠO YÊU CẦU HỘ NHÂN VIÊN
    // =====================================================================
    // Hàm mở form tạo yêu cầu đổi ca mới và nạp danh sách ca khả dụng.
    [HttpGet]
    [Authorize(Policy = PermissionCodes.ApproveShiftSwaps)]
    public async Task<IActionResult> Create()
    {
        var model = new YeuCauDoiCaCreateViewModel();
        await LoadShiftOptionsAsync(model);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.ApproveShiftSwaps)]
    public async Task<IActionResult> Create(YeuCauDoiCaCreateViewModel model)
    {
        return await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _context.ChangeTracker.Clear();
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2026101509)");
            var result = await CreateLockedAsync(model);
            await transaction.CommitAsync();
            return result;
        });
    }

    // Hàm xử lý lưu yêu cầu đổi ca mới trong transaction có khóa đồng thời (Create), kiểm tra ràng buộc đổi ca hai chiều trước khi ghi.
    private async Task<IActionResult> CreateLockedAsync(YeuCauDoiCaCreateViewModel model)
    {
        model.LyDo = model.LyDo?.Trim() ?? string.Empty;

        if (model.LyDo.Length is 0 or > 500)
        {
            ModelState.AddModelError(nameof(model.LyDo), "Vui lòng nhập lý do đổi ca (tối đa 500 ký tự).");
        }

        if (model.MaPhanCaGui <= 0 || model.MaPhanCaNhan <= 0)
        {
            ModelState.AddModelError(string.Empty, "Vui lòng chọn đủ ca nhường và ca nhận thay.");
        }

        var scopeDept = GetManagerDepartmentScope();

        var caGui = model.MaPhanCaGui > 0 ? await LoadShiftAsync(model.MaPhanCaGui) : null;
        var caNhan = model.MaPhanCaNhan > 0 ? await LoadShiftAsync(model.MaPhanCaNhan) : null;

        if (caGui == null || caNhan == null)
        {
            ModelState.AddModelError(string.Empty, "Không tìm thấy ca trực đã chọn. Vui lòng tải lại trang và chọn lại.");
        }
        else if (!InScope(caGui.MaPhongBan, scopeDept) || !InScope(caNhan.MaPhongBan, scopeDept))
        {
            ModelState.AddModelError(string.Empty, "Ca trực được chọn không thuộc bộ phận mà bạn quản lý.");
        }
        else
        {
            var now = DateTimeOffset.UtcNow;

            if (!caGui.MaPhongBan.HasValue || caGui.MaPhongBan != caNhan.MaPhongBan)
            {
                ModelState.AddModelError(string.Empty, "Chỉ được đổi ca giữa nhân viên cùng bộ phận.");
            }
            else if (caGui.MaNhanVien == caNhan.MaNhanVien)
            {
                ModelState.AddModelError(string.Empty, "Hai ca được chọn thuộc cùng một nhân viên — đổi ca phải là hai người khác nhau.");
            }
            else if (caGui.MaPhanCa == caNhan.MaPhanCa)
            {
                ModelState.AddModelError(string.Empty, "Ca nhường và ca nhận không được trùng nhau.");
            }
            else if (caGui.KetThucDuKien <= now || caNhan.KetThucDuKien <= now)
            {
                ModelState.AddModelError(string.Empty, "Chỉ đổi được ca chưa diễn ra. Một trong hai ca đã kết thúc.");
            }
            else if (await HasAttendanceAsync(caGui.MaPhanCa) || await HasAttendanceAsync(caNhan.MaPhanCa))
            {
                ModelState.AddModelError(string.Empty, "Một trong hai ca đã có dữ liệu chấm công nên không thể đổi.");
            }
            else if (await HasOpenRequestAsync(caGui.MaPhanCa) || await HasOpenRequestAsync(caNhan.MaPhanCa))
            {
                ModelState.AddModelError(string.Empty, "Một trong hai ca đang có yêu cầu đổi ca chờ duyệt. Vui lòng xử lý yêu cầu đó trước.");
            }
            else
            {
                var ketQua = await ValidateSwapAsync(caGui, caNhan);
                if (!ketQua.IsValid)
                {
                    ModelState.AddModelError(string.Empty, ketQua.ThongDiep ?? "Không thể đổi ca.");
                }
            }
        }

        if (!ModelState.IsValid)
        {
            await LoadShiftOptionsAsync(model);
            return View(model);
        }

        var yeuCau = new YeuCauDoiCa
        {
            MaPhanCaGui = caGui!.MaPhanCa,
            MaPhanCaNhan = caNhan!.MaPhanCa,
            MaNhanVienGui = caGui.MaNhanVien,
            MaNhanVienNhan = caNhan.MaNhanVien,
            LyDo = model.LyDo,
            TrangThai = STATUS_CHO_NGUOI_NHAN,
            NgayGui = DateTimeOffset.UtcNow
        };

        _context.YeuCauDoiCas.Add(yeuCau);
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Tạo yêu cầu đổi ca #{RequestId}: ca #{ShiftFrom} (NV {EmployeeFrom}) ↔ ca #{ShiftTo} (NV {EmployeeTo}). Chờ người nhận xác nhận.",
            yeuCau.MaYeuCau, caGui.MaPhanCa, caGui.MaNhanVien, caNhan.MaPhanCa, caNhan.MaNhanVien);

        TempData["Success"] = $"Đã tạo yêu cầu đổi ca #{yeuCau.MaYeuCau}. Yêu cầu đang chờ người nhận xác nhận.";
        return RedirectToAction(nameof(Index));
    }

    // =====================================================================
    //  APPROVE — DUYỆT VÀ HOÁN ĐỔI HAI CA
    // =====================================================================
    // Hàm duyệt đổi ca và hoán đổi trực tiếp MaNhanVien của 2 ca trong bảng phan_ca (Update trong transaction), chặn tự duyệt đơn liên quan đến mình.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.ApproveShiftSwaps)]
    public async Task<IActionResult> Approve(int id, string? phanHoi)
    {
        phanHoi = string.IsNullOrWhiteSpace(phanHoi) ? null : phanHoi.Trim();

        if (phanHoi is { Length: > 500 })
        {
            return Finish(false, "Ý kiến duyệt không được vượt quá 500 ký tự.");
        }

        var yeuCau = await _context.YeuCauDoiCas
            .AsNoTracking()
            .FirstOrDefaultAsync(y => y.MaYeuCau == id);

        if (yeuCau == null)
        {
            return Finish(false, "Không tìm thấy yêu cầu đổi ca.");
        }

        if (yeuCau.TrangThai != STATUS_CHO_DUYET)
        {
            return Finish(false, "Yêu cầu này đã được xử lý xong, không duyệt lại được.");
        }

        var scopeDept = GetManagerDepartmentScope();

        // Đối soát lại toàn bộ điều kiện tại thời điểm duyệt — dữ liệu có thể đã
        // đổi kể từ lúc gửi yêu cầu.
        var caGuiHienTai = await LoadShiftAsync(yeuCau.MaPhanCaGui);
        var caNhanHienTai = await LoadShiftAsync(yeuCau.MaPhanCaNhan);

        if (caGuiHienTai == null || caNhanHienTai == null)
        {
            return Finish(false, "Một trong hai ca đã bị xoá khỏi lịch phân ca.");
        }

        if (!InScope(caGuiHienTai.MaPhongBan, scopeDept) && !InScope(caNhanHienTai.MaPhongBan, scopeDept))
        {
            return Finish(false, "Yêu cầu này không thuộc bộ phận mà bạn quản lý.");
        }

        if (caGuiHienTai.MaNhanVien != yeuCau.MaNhanVienGui || caNhanHienTai.MaNhanVien != yeuCau.MaNhanVienNhan)
        {
            return Finish(false, "Lịch phân ca đã thay đổi so với lúc gửi yêu cầu (người trực khác). Vui lòng từ chối và tạo yêu cầu mới.");
        }

        if (await HasAttendanceAsync(caGuiHienTai.MaPhanCa) || await HasAttendanceAsync(caNhanHienTai.MaPhanCa))
        {
            return Finish(false, "Một trong hai ca đã phát sinh chấm công nên không thể đổi được nữa.");
        }

        var ketQua = await ValidateSwapAsync(caGuiHienTai, caNhanHienTai);
        if (!ketQua.IsValid)
        {
            return Finish(false, ketQua.ThongDiep ?? "Không thể duyệt yêu cầu đổi ca.");
        }

        var nguoiDuyetId = GetCurrentEmployeeId();
        if (nguoiDuyetId.HasValue && (nguoiDuyetId.Value == yeuCau.MaNhanVienGui || nguoiDuyetId.Value == yeuCau.MaNhanVienNhan))
        {
            return Finish(false, "Bạn không thể tự phê duyệt yêu cầu đổi ca có liên quan trực tiếp đến mình. Vui lòng chuyển HR hoặc Quản trị viên xử lý.");
        }

        try
        {
            await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();
                await _context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2026101509)");
                var currentFirst = await LoadShiftAsync(yeuCau.MaPhanCaGui);
                var currentSecond = await LoadShiftAsync(yeuCau.MaPhanCaNhan);
                if (currentFirst == null || currentSecond == null
                    || currentFirst.MaNhanVien != yeuCau.MaNhanVienGui || currentSecond.MaNhanVien != yeuCau.MaNhanVienNhan
                    || (!InScope(currentFirst.MaPhongBan, scopeDept) && !InScope(currentSecond.MaPhongBan, scopeDept))
                    || await HasAttendanceAsync(currentFirst.MaPhanCa) || await HasAttendanceAsync(currentSecond.MaPhanCa))
                    throw new InvalidOperationException("Ca hoặc phạm vi quản lý đã thay đổi. Tải lại yêu cầu trước khi duyệt.");
                var currentValidation = await ValidateSwapAsync(currentFirst, currentSecond);
                if (!currentValidation.IsValid)
                    throw new InvalidOperationException(currentValidation.ThongDiep ?? "Điều kiện đổi ca vừa thay đổi.");
                var changeReason = phanHoi ?? yeuCau.LyDo;
                await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.shift_change_reason', {changeReason}, true)");

                // Hoán đổi người trực: câu UPDATE mang theo điều kiện "vẫn đúng
                // người cũ" để nếu ai đó vừa sửa lịch thì không ghi đè.
                var doiCaGui = await _context.PhanCas
                    .Where(p => p.MaPhanCa == caGuiHienTai.MaPhanCa && p.MaNhanVien == yeuCau.MaNhanVienGui)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.MaNhanVien, yeuCau.MaNhanVienNhan));

                var doiCaNhan = await _context.PhanCas
                    .Where(p => p.MaPhanCa == caNhanHienTai.MaPhanCa && p.MaNhanVien == yeuCau.MaNhanVienNhan)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.MaNhanVien, yeuCau.MaNhanVienGui));

                if (doiCaGui != 1 || doiCaNhan != 1)
                {
                    throw new InvalidOperationException(
                        "Lịch phân ca vừa bị thay đổi bởi thao tác khác. Không duyệt được yêu cầu này.");
                }

                var daCapNhat = await _context.YeuCauDoiCas
                    .Where(y => y.MaYeuCau == id && y.TrangThai == STATUS_CHO_DUYET)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(y => y.TrangThai, STATUS_DA_DUYET)
                        .SetProperty(y => y.MaNguoiDuyet, nguoiDuyetId)
                        .SetProperty(y => y.NgayDuyet, DateTimeOffset.UtcNow)
                        .SetProperty(y => y.PhanHoiDuyet, phanHoi));

                if (daCapNhat != 1)
                {
                    throw new InvalidOperationException("Yêu cầu đã được người khác xử lý trước đó.");
                }

                var accountName = User.Identity?.Name ?? "Người duyệt đổi ca";
                _context.NhatKyQuanTris.Add(new NhatKyQuanTri {
                    MaTaiKhoanThucHien = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId) ? accountId : null,
                    TenNguoiThucHien = accountName.Length > 100 ? accountName[..100] : accountName,
                    TenTaiKhoanBiTacDong = $"DOI_CA-{id}", HanhDong = "DUYET_DOI_CA",
                    NoiDung = $"Đổi người trực ca #{yeuCau.MaPhanCaGui} và #{yeuCau.MaPhanCaNhan}; phân công sự kiện tương lai cần xác nhận lại.",
                    LyDo = changeReason
                });
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });

            _logger.LogInformation("Duyệt yêu cầu đổi ca #{RequestId}.", id);
        }
        catch (Exception ex)
        {
            _context.ChangeTracker.Clear();
            _logger.LogError(ex, "Không duyệt được yêu cầu đổi ca #{RequestId}.", id);
            return Finish(false, "Không duyệt được yêu cầu đổi ca: " + ex.Message);
        }

        return Finish(true, $"Đã duyệt yêu cầu đổi ca #{id}. Lịch phân ca đã cập nhật; phân công sự kiện tương lai liên quan cần được xác nhận lại.",
            new { maYeuCau = id, trangThai = STATUS_DA_DUYET });
    }

    // =====================================================================
    //  REJECT — TỪ CHỐI
    // =====================================================================
    // Hàm từ chối/hủy yêu cầu đổi ca (Update trạng thái TU_CHOI, không xóa vật lý để lưu vết kiểm toán).
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCodes.ApproveShiftSwaps)]
    public async Task<IActionResult> Reject(int id, string? lyDo)
    {
        return await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await _context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2026101509)");
            var result = await RejectLockedAsync(id, lyDo);
            await transaction.CommitAsync();
            return result;
        });
    }

    private async Task<IActionResult> RejectLockedAsync(int id, string? lyDo)
    {
        lyDo = lyDo?.Trim();

        // CHECK chk_doi_ca_tu_choi_can_ly_do của CSDL đòi lý do; bắt ở đây để
        // người dùng thấy câu tiếng Việt thay vì lỗi 23514.
        if (string.IsNullOrWhiteSpace(lyDo))
        {
            return Finish(false, "Bắt buộc phải nhập lý do từ chối để người gửi biết đường xử lý.");
        }

        if (lyDo.Length > 500)
        {
            return Finish(false, "Lý do từ chối không được vượt quá 500 ký tự.");
        }

        var scopeDept = GetManagerDepartmentScope();

        var yeuCau = await _context.YeuCauDoiCas
            .AsNoTracking()
            .Include(y => y.NhanVienGui)
            .Include(y => y.NhanVienNhan)
            .FirstOrDefaultAsync(y => y.MaYeuCau == id);

        if (yeuCau == null)
        {
            return Finish(false, "Không tìm thấy yêu cầu đổi ca.");
        }

        if (scopeDept.HasValue &&
            !InScope(yeuCau.NhanVienGui?.MaPhongBan, scopeDept) &&
            !InScope(yeuCau.NhanVienNhan?.MaPhongBan, scopeDept))
        {
            return Finish(false, "Yêu cầu này không thuộc bộ phận mà bạn quản lý.");
        }

        var nguoiDuyetId = GetCurrentEmployeeId();
        if (nguoiDuyetId.HasValue && (nguoiDuyetId.Value == yeuCau.MaNhanVienGui || nguoiDuyetId.Value == yeuCau.MaNhanVienNhan))
        {
            return Finish(false, "Bạn không thể tự từ chối yêu cầu đổi ca có liên quan trực tiếp đến mình.");
        }

        var daCapNhat = await _context.YeuCauDoiCas
            .Where(y => y.MaYeuCau == id && y.TrangThai == STATUS_CHO_DUYET)
            .ExecuteUpdateAsync(s => s
                .SetProperty(y => y.TrangThai, STATUS_TU_CHOI)
                .SetProperty(y => y.BenTuChoi, "QUAN_LY")
                .SetProperty(y => y.MaNguoiDuyet, nguoiDuyetId)
                .SetProperty(y => y.NgayDuyet, DateTimeOffset.UtcNow)
                .SetProperty(y => y.PhanHoiDuyet, lyDo));

        if (daCapNhat != 1)
        {
            return Finish(false, "Yêu cầu này đã được xử lý trước đó. Vui lòng tải lại danh sách.");
        }

        _logger.LogInformation("Từ chối yêu cầu đổi ca #{RequestId}.", id);
        return Finish(true, $"Đã từ chối yêu cầu đổi ca #{id}.",
            new { maYeuCau = id, trangThai = STATUS_TU_CHOI });
    }

    // =====================================================================
    //  HÀM PHỤ
    // =====================================================================

    /// <summary>Một ca trực đã kèm các cột cần cho việc đối soát.</summary>
    private sealed record CaTrucInfo(
        int MaPhanCa,
        int MaNhanVien,
        int? MaPhongBan,
        string HoTen,
        DateOnly NgayLamViec,
        DateTimeOffset BatDauDuKien,
        DateTimeOffset KetThucDuKien,
        decimal GioTangCaDuKien,
        string TrangThai,
        string? LoaiCa,
        string? TenCa,
        string? CheDoLamViec,
        string? TenChucVu)
    {
        public DateTimeOffset KetThucKemOt => KetThucDuKien.AddHours((double)GioTangCaDuKien);
    }

    private async Task<CaTrucInfo?> LoadShiftAsync(int maPhanCa)
    {
        return await _context.PhanCas
            .AsNoTracking()
            .Where(p => p.MaPhanCa == maPhanCa)
            .Select(p => new CaTrucInfo(
                p.MaPhanCa,
                p.MaNhanVien,
                p.NhanVien == null ? null : p.NhanVien.MaPhongBan,
                p.NhanVien == null ? "Nhân viên #" + p.MaNhanVien : (p.NhanVien.Ho + " " + p.NhanVien.Ten).Trim(),
                p.NgayLamViec,
                p.BatDauDuKien,
                p.KetThucDuKien,
                p.GioTangCaDuKien,
                p.TrangThai,
                p.CaLamViec == null ? null : p.CaLamViec.LoaiCa,
                p.CaLamViec == null ? null : p.CaLamViec.TenCa,
                p.NhanVien == null || p.NhanVien.ChucVu == null ? null : p.NhanVien.ChucVu.CheDoLamViec,
                p.NhanVien == null || p.NhanVien.ChucVu == null ? null : p.NhanVien.ChucVu.TenChucVu))
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Đối soát hai chiều bằng <see cref="ShiftSwapPolicy"/>: mỗi người phải được
    /// kiểm tra trên lịch <b>còn lại của chính họ</b> (đã loại ca đem nhường),
    /// đồng thời kiểm tra chế độ làm việc, hợp đồng, đơn nghỉ phép và giới hạn 6 ngày/tuần.
    /// </summary>
    // Hàm nghiệp vụ kiểm tra ràng buộc đổi ca hai chiều: hợp đồng, nghỉ phép, cùng chế độ ca, đủ 8h nghỉ giữa ca và tối đa 6 ngày/tuần.
    private async Task<ShiftSwapPolicy.SwapValidation> ValidateSwapAsync(CaTrucInfo caGui, CaTrucInfo caNhan)
    {
        if (caGui.TrangThai == "DA_HUY" || caNhan.TrangThai == "DA_HUY")
        {
            return ShiftSwapPolicy.SwapValidation.Invalid("Không thể đổi ca vì một trong hai ca đã bị hủy.");
        }

        var dateValidation = ShiftSwapPolicy.ValidateDates(caGui.NgayLamViec, caNhan.NgayLamViec);
        if (!dateValidation.IsValid) return dateValidation;

        // 0. Cấm tuyệt đối đổi ca đối với Ca Hành chính (khối văn phòng làm cố định T2–T7, nghỉ bằng Đơn xin nghỉ phép).
        var officeSwapConflict = ShiftSchedulingPolicy.ValidateOfficeShiftSwap(caGui.LoaiCa, caNhan.LoaiCa);
        if (officeSwapConflict.HasConflict)
        {
            return ShiftSwapPolicy.SwapValidation.Invalid(officeSwapConflict.ThongDiep ?? "Ca Hành chính không hỗ trợ đổi ca.");
        }

        // 1. Đối chiếu chế độ làm việc (hành chính ↔ ca xoay) cho cả hai chiều.
        var workModeGui = ShiftSchedulingPolicy.ValidateWorkMode(
            caGui.CheDoLamViec, caNhan.LoaiCa, caGui.TenChucVu, caNhan.TenCa);
        if (workModeGui.HasConflict)
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca cho {caGui.HoTen}: {workModeGui.ThongDiep}");
        }

        var workModeNhan = ShiftSchedulingPolicy.ValidateWorkMode(
            caNhan.CheDoLamViec, caGui.LoaiCa, caNhan.TenChucVu, caGui.TenCa);
        if (workModeNhan.HasConflict)
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca cho {caNhan.HoTen}: {workModeNhan.ThongDiep}");
        }

        // 2. Kiểm tra hợp đồng lao động có hiệu lực tại ngày nhận ca mới.
        var nhanViens = await _context.NhanViens.AsNoTracking()
            .Include(n => n.HopDongs)
            .Where(n => n.MaNhanVien == caGui.MaNhanVien || n.MaNhanVien == caNhan.MaNhanVien)
            .ToDictionaryAsync(n => n.MaNhanVien);

        if (!nhanViens.TryGetValue(caGui.MaNhanVien, out var nvGui) || !ContractAttendancePolicy.HasValidContractOn(nvGui, caNhan.NgayLamViec))
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca: {caGui.HoTen} không có hợp đồng có hiệu lực vào ngày {caNhan.NgayLamViec:dd/MM/yyyy}.");
        }

        if (!nhanViens.TryGetValue(caNhan.MaNhanVien, out var nvNhan) || !ContractAttendancePolicy.HasValidContractOn(nvNhan, caGui.NgayLamViec))
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca: {caNhan.HoTen} không có hợp đồng có hiệu lực vào ngày {caGui.NgayLamViec:dd/MM/yyyy}.");
        }

        // 3. Kiểm tra đơn nghỉ phép đã duyệt tại ngày nhận ca mới.
        var minDate = caGui.NgayLamViec <= caNhan.NgayLamViec ? caGui.NgayLamViec : caNhan.NgayLamViec;
        var maxDate = caGui.NgayLamViec >= caNhan.NgayLamViec ? caGui.NgayLamViec : caNhan.NgayLamViec;
        var approvedLeaves = await _context.DonTus.AsNoTracking()
            .Where(d => d.MaNhanVien == caGui.MaNhanVien || d.MaNhanVien == caNhan.MaNhanVien)
            .Where(ReportPolicy.ApprovedLeaveFilter(minDate, maxDate))
            .Select(d => new { d.MaNhanVien, d.TuNgay, d.DenNgay })
            .ToListAsync();

        if (approvedLeaves.Any(l => l.MaNhanVien == caGui.MaNhanVien && l.TuNgay <= caNhan.NgayLamViec && l.DenNgay >= caNhan.NgayLamViec))
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca: {caGui.HoTen} đã có đơn nghỉ phép được duyệt vào ngày {caNhan.NgayLamViec:dd/MM/yyyy}.");
        }

        if (approvedLeaves.Any(l => l.MaNhanVien == caNhan.MaNhanVien && l.TuNgay <= caGui.NgayLamViec && l.DenNgay >= caGui.NgayLamViec))
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca: {caNhan.HoTen} đã có đơn nghỉ phép được duyệt vào ngày {caGui.NgayLamViec:dd/MM/yyyy}.");
        }

        // 4. Nạp các ca đang hiệu lực trong tuần lịch bao phủ cả 2 ca (nới thêm ±3 ngày mỗi đầu
        //    từ ngày nhỏ nhất đến ngày lớn nhất để không bao giờ bị ngược khoảng tuNgay > denNgay).
        var tuNgay = HourlyEventRules.WeekStart(minDate).AddDays(-3);
        var denNgay = HourlyEventRules.WeekStart(maxDate).AddDays(9);

        var cacCa = await _context.PhanCas
            .AsNoTracking()
            .Where(p => p.TrangThai != "DA_HUY" &&
                        (p.MaNhanVien == caGui.MaNhanVien || p.MaNhanVien == caNhan.MaNhanVien) &&
                        p.NgayLamViec >= tuNgay && p.NgayLamViec <= denNgay)
            .Select(p => new
            {
                p.MaPhanCa,
                p.MaNhanVien,
                p.NgayLamViec,
                p.BatDauDuKien,
                p.KetThucDuKien,
                p.GioTangCaDuKien
            })
            .ToListAsync();

        var caConLaiGui = cacCa.Where(p => p.MaNhanVien == caGui.MaNhanVien && p.MaPhanCa != caGui.MaPhanCa).ToList();
        var caConLaiNhan = cacCa.Where(p => p.MaNhanVien == caNhan.MaNhanVien && p.MaPhanCa != caNhan.MaPhanCa).ToList();

        // 5. Kiểm tra nghỉ hàng tuần (Điều 111 BLLĐ 2019: tối đa 6 ngày làm việc/tuần lịch).
        var weeklyGui = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(caConLaiGui.Select(p => p.NgayLamViec), caNhan.NgayLamViec);
        if (weeklyGui.HasConflict)
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca cho {caGui.HoTen}: {weeklyGui.ThongDiep}");
        }

        var weeklyNhan = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(caConLaiNhan.Select(p => p.NgayLamViec), caGui.NgayLamViec);
        if (weeklyNhan.HasConflict)
        {
            return ShiftSwapPolicy.SwapValidation.Invalid($"Không thể đổi ca cho {caNhan.HoTen}: {weeklyNhan.ThongDiep}");
        }

        var caKhacCuaNguoiGui = caConLaiGui
            .Select(p => new ShiftSchedulingPolicy.ShiftWindow(p.BatDauDuKien, p.KetThucDuKien.AddHours((double)p.GioTangCaDuKien)))
            .ToList();

        var caKhacCuaNguoiNhan = caConLaiNhan
            .Select(p => new ShiftSchedulingPolicy.ShiftWindow(p.BatDauDuKien, p.KetThucDuKien.AddHours((double)p.GioTangCaDuKien)))
            .ToList();

        // Người gửi trực ca của người nhận; người nhận trực ca của người gửi (tính kèm giờ OT).
        return ShiftSwapPolicy.Validate(
            caNguoiGuiNhanVe: new ShiftSchedulingPolicy.ShiftWindow(caNhan.BatDauDuKien, caNhan.KetThucKemOt),
            caNguoiNhanNhanVe: new ShiftSchedulingPolicy.ShiftWindow(caGui.BatDauDuKien, caGui.KetThucKemOt),
            caKhacCuaNguoiGui: caKhacCuaNguoiGui,
            caKhacCuaNguoiNhan: caKhacCuaNguoiNhan,
            tenNguoiGui: caGui.HoTen,
            tenNguoiNhan: caNhan.HoTen);
    }

    private Task<bool> HasAttendanceAsync(int maPhanCa) =>
        _context.ChamCongs.AnyAsync(c => c.MaPhanCa == maPhanCa);

    private Task<bool> HasOpenRequestAsync(int maPhanCa) =>
        _context.YeuCauDoiCas.AnyAsync(y =>
            (y.TrangThai == STATUS_CHO_NGUOI_NHAN || y.TrangThai == STATUS_CHO_DUYET) &&
            (y.MaPhanCaGui == maPhanCa || y.MaPhanCaNhan == maPhanCa));

    private static bool InScope(int? employeeDeptId, int? scopeDeptId)
    {
        if (!scopeDeptId.HasValue)
        {
            return true; // HR/Admin: toàn khách sạn
        }

        return scopeDeptId.Value > 0 && employeeDeptId == scopeDeptId.Value;
    }

    private async Task LoadShiftOptionsAsync(YeuCauDoiCaCreateViewModel model)
    {
        var scopeDept = GetManagerDepartmentScope();
        var now = DateTimeOffset.UtcNow;
        var tuNgay = DateOnly.FromDateTime(now.ToOffset(ShiftSchedulingPolicy.VietnamOffset).DateTime);
        var denNgay = tuNgay.AddDays(SO_NGAY_TOI_CHON_CA);

        var caQuery = _context.PhanCas
            .AsNoTracking()
            .Include(p => p.NhanVien)!.ThenInclude(n => n!.PhongBan)
            .Include(p => p.CaLamViec)
            .Where(p => p.TrangThai != "DA_HUY"
                && p.NgayLamViec > tuNgay
                && p.NgayLamViec <= denNgay
                && p.KetThucDuKien > now
                && (p.CaLamViec == null || p.CaLamViec.LoaiCa != ShiftWorkModes.HANH_CHINH));

        if (scopeDept.HasValue)
        {
            caQuery = scopeDept.Value <= 0
                ? caQuery.Where(_ => false)
                : caQuery.Where(p => p.NhanVien != null && p.NhanVien.MaPhongBan == scopeDept.Value);
        }

        var cacCa = await caQuery
            .OrderBy(p => p.NgayLamViec)
            .ThenBy(p => p.BatDauDuKien)
            .Select(p => new
            {
                p.MaPhanCa,
                p.MaNhanVien,
                HoTen = p.NhanVien == null ? "NV #" + p.MaNhanVien : (p.NhanVien.Ho + " " + p.NhanVien.Ten).Trim(),
                TenCa = p.CaLamViec == null ? "Ca" : p.CaLamViec.TenCa,
                GioBatDau = p.CaLamViec == null ? TimeOnly.MinValue : p.CaLamViec.GioBatDau,
                GioKetThuc = p.CaLamViec == null ? TimeOnly.MinValue : p.CaLamViec.GioKetThuc,
                p.NgayLamViec
            })
            .ToListAsync();

        // Cùng một danh sách ca nhưng hai ô chọn khác nhau: ô "ca của tôi" cần
        // thấy mã nhân viên để người lập biết mình đang nhường ca của ai.
        var options = cacCa
            .Select(p => new SelectListItem
            {
                Value = p.MaPhanCa.ToString(),
                Text = $"NV-{p.MaNhanVien} {p.HoTen} · {p.TenCa} · {p.NgayLamViec:dd/MM} ({p.GioBatDau:HH\\:mm}–{p.GioKetThuc:HH\\:mm})",
                Selected = p.MaPhanCa == model.MaPhanCaGui
            })
            .ToList();

        model.CaCuaToi = options;

        model.CaDongNghiep = cacCa
            .Select(p => new SelectListItem
            {
                Value = p.MaPhanCa.ToString(),
                Text = $"NV-{p.MaNhanVien} {p.HoTen} · {p.TenCa} · {p.NgayLamViec:dd/MM} ({p.GioBatDau:HH\\:mm}–{p.GioKetThuc:HH\\:mm})",
                Selected = p.MaPhanCa == model.MaPhanCaNhan
            })
            .ToList();
    }

    private static bool IsKnownStatus(string? status) =>
        status is STATUS_CHO_NGUOI_NHAN or STATUS_CHO_DUYET or STATUS_DA_DUYET or STATUS_TU_CHOI or STATUS_DA_HUY;

    private static IReadOnlyList<SelectListItem> BuildStatusOptions(string? selected) =>
    [
        new SelectListItem { Value = string.Empty, Text = "-- Tất cả trạng thái --", Selected = string.IsNullOrWhiteSpace(selected) },
        new SelectListItem { Value = STATUS_CHO_NGUOI_NHAN, Text = "Chờ đối tác", Selected = selected == STATUS_CHO_NGUOI_NHAN },
        new SelectListItem { Value = STATUS_CHO_DUYET, Text = "Chờ duyệt", Selected = selected == STATUS_CHO_DUYET },
        new SelectListItem { Value = STATUS_DA_DUYET, Text = "Đã duyệt", Selected = selected == STATUS_DA_DUYET },
        new SelectListItem { Value = STATUS_TU_CHOI, Text = "Từ chối", Selected = selected == STATUS_TU_CHOI },
        new SelectListItem { Value = STATUS_DA_HUY, Text = "Đã rút", Selected = selected == STATUS_DA_HUY }
    ];

    // =====================================================================
    //  CHI TIẾT — API JSON PHỤC VỤ POPUP CHI TIẾT YÊU CẦU ĐỔI CA
    // =====================================================================
    // Hàm AJAX nạp chi tiết 1 đơn đổi ca (Read Detail): trả thông tin 2 ca, sự kiện đính kèm và kết quả kiểm tra hợp lệ trực tiếp.
    [HttpGet]
    public async Task<IActionResult> ChiTiet(int id)
    {
        var yeuCau = await _context.YeuCauDoiCas
            .AsNoTracking()
            .Include(y => y.NhanVienGui)!.ThenInclude(n => n!.PhongBan)
            .Include(y => y.NhanVienGui)!.ThenInclude(n => n!.ChucVu)
            .Include(y => y.NhanVienNhan)!.ThenInclude(n => n!.PhongBan)
            .Include(y => y.NhanVienNhan)!.ThenInclude(n => n!.ChucVu)
            .Include(y => y.PhanCaGui)!.ThenInclude(p => p!.CaLamViec)
            .Include(y => y.PhanCaNhan)!.ThenInclude(p => p!.CaLamViec)
            .Include(y => y.NguoiDuyet)
            .FirstOrDefaultAsync(y => y.MaYeuCau == id);

        if (yeuCau == null)
        {
            return NotFound(new { success = false, message = "Không tìm thấy yêu cầu đổi ca." });
        }

        var scopeDept = GetManagerDepartmentScope();
        if (scopeDept.HasValue &&
            !InScope(yeuCau.NhanVienGui?.MaPhongBan, scopeDept) &&
            !InScope(yeuCau.NhanVienNhan?.MaPhongBan, scopeDept))
        {
            return Forbid();
        }

        var shiftIds = new[] { yeuCau.MaPhanCaGui, yeuCau.MaPhanCaNhan };
        var eventRows = await _context.PhanCongDuAns.AsNoTracking()
            .Include(pc => pc.DuAn)
            .Where(pc => pc.MaPhanCa.HasValue && shiftIds.Contains(pc.MaPhanCa.Value) && pc.TrangThaiThamGia != "HUY_PHAN_CONG")
            .ToListAsync();

        var vnOffset = TimeSpan.FromHours(7);
        object? MapEvent(int maPhanCa)
        {
            var pc = eventRows.FirstOrDefault(e => e.MaPhanCa == maPhanCa);
            if (pc?.DuAn == null) return null;
            return new
            {
                maDuAn = pc.DuAn.MaDuAn,
                tenSuKien = pc.DuAn.TenDuAn,
                loaiSuKien = HotelEventRules.TypeLabels.GetValueOrDefault(pc.DuAn.LoaiDuAn, pc.DuAn.LoaiDuAn),
                diaDiem = HotelEventRules.VenueLabel(pc.DuAn.DiaDiem),
                vaiTro = pc.VaiTroDuAn,
                khungGio = $"{pc.BatDau.ToOffset(vnOffset):HH:mm} – {pc.KetThuc.ToOffset(vnOffset):HH:mm dd/MM/yyyy}",
                chiTietUrl = Url.Action("Details", "SuKien", new { id = pc.DuAn.MaDuAn })
            };
        }

        bool? hopLeHienTai = null;
        string? canhBaoRangBuoc = null;
        if (yeuCau.TrangThai is STATUS_CHO_DUYET or STATUS_CHO_NGUOI_NHAN)
        {
            var caGuiInfo = await LoadShiftAsync(yeuCau.MaPhanCaGui);
            var caNhanInfo = await LoadShiftAsync(yeuCau.MaPhanCaNhan);
            if (caGuiInfo == null || caNhanInfo == null)
            {
                hopLeHienTai = false;
                canhBaoRangBuoc = "Một trong hai ca đã bị xóa khỏi lịch phân ca.";
            }
            else if (await HasAttendanceAsync(caGuiInfo.MaPhanCa) || await HasAttendanceAsync(caNhanInfo.MaPhanCa))
            {
                hopLeHienTai = false;
                canhBaoRangBuoc = "Một trong hai ca đã phát sinh dữ liệu chấm công nên không thể hoán đổi.";
            }
            else
            {
                var check = await ValidateSwapAsync(caGuiInfo, caNhanInfo);
                hopLeHienTai = check.IsValid;
                canhBaoRangBuoc = check.ThongDiep;
            }
        }

        var currentEmpId = GetCurrentEmployeeId();
        var laCuaMinh = currentEmpId.HasValue && (currentEmpId.Value == yeuCau.MaNhanVienGui || currentEmpId.Value == yeuCau.MaNhanVienNhan);
        var coTheXuLy = yeuCau.TrangThai == STATUS_CHO_DUYET && User.HasPermission(PermissionCodes.ApproveShiftSwaps) && !laCuaMinh;

        string TrangThaiLabel(string s) => s switch
        {
            STATUS_CHO_NGUOI_NHAN => "Chờ đối tác xác nhận",
            STATUS_CHO_DUYET => "Chờ Quản lý / HR duyệt",
            STATUS_DA_DUYET => "Đã duyệt & Hoán đổi lịch",
            STATUS_TU_CHOI => "Đã từ chối",
            STATUS_DA_HUY => "Nhân viên đã rút",
            _ => s
        };

        return Json(new
        {
            success = true,
            data = new
            {
                maYeuCau = yeuCau.MaYeuCau,
                trangThai = yeuCau.TrangThai,
                trangThaiNhan = TrangThaiLabel(yeuCau.TrangThai),
                benTuChoi = yeuCau.BenTuChoi,
                lyDo = yeuCau.LyDo,
                ngayGui = yeuCau.NgayGui.ToOffset(vnOffset).ToString("HH:mm dd/MM/yyyy"),
                phanHoiNguoiNhan = yeuCau.PhanHoiNguoiNhan,
                ngayNguoiNhanPhanHoi = yeuCau.NgayNguoiNhanPhanHoi?.ToOffset(vnOffset).ToString("HH:mm dd/MM/yyyy"),
                tenNguoiDuyet = yeuCau.NguoiDuyet == null ? null : (yeuCau.NguoiDuyet.Ho + " " + yeuCau.NguoiDuyet.Ten).Trim(),
                ngayDuyet = yeuCau.NgayDuyet?.ToOffset(vnOffset).ToString("HH:mm dd/MM/yyyy"),
                phanHoiDuyet = yeuCau.PhanHoiDuyet,
                laCuaMinh,
                coTheXuLy,
                hopLeHienTai,
                canhBaoRangBuoc,
                nguoiGui = new
                {
                    maNhanVienFormat = $"NV-{yeuCau.MaNhanVienGui}",
                    hoTen = yeuCau.NhanVienGui == null ? $"NV #{yeuCau.MaNhanVienGui}" : (yeuCau.NhanVienGui.Ho + " " + yeuCau.NhanVienGui.Ten).Trim(),
                    phongBan = yeuCau.NhanVienGui?.PhongBan?.TenPhongBan ?? "—",
                    chucVu = yeuCau.NhanVienGui?.ChucVu?.TenChucVu ?? "—",
                    tenCa = yeuCau.PhanCaGui?.CaLamViec?.TenCa ?? "—",
                    ngayLamViec = yeuCau.PhanCaGui?.NgayLamViec.ToString("dd/MM/yyyy") ?? "—",
                    gioCa = yeuCau.PhanCaGui?.CaLamViec == null ? "—" : $"{yeuCau.PhanCaGui.CaLamViec.GioBatDau:HH:mm} – {yeuCau.PhanCaGui.CaLamViec.GioKetThuc:HH:mm}",
                    quaDem = yeuCau.PhanCaGui?.CaLamViec?.QuaDem ?? false,
                    gioOtDuKien = yeuCau.PhanCaGui?.GioTangCaDuKien ?? 0m,
                    suKien = MapEvent(yeuCau.MaPhanCaGui)
                },
                nguoiNhan = new
                {
                    maNhanVienFormat = $"NV-{yeuCau.MaNhanVienNhan}",
                    hoTen = yeuCau.NhanVienNhan == null ? $"NV #{yeuCau.MaNhanVienNhan}" : (yeuCau.NhanVienNhan.Ho + " " + yeuCau.NhanVienNhan.Ten).Trim(),
                    phongBan = yeuCau.NhanVienNhan?.PhongBan?.TenPhongBan ?? "—",
                    chucVu = yeuCau.NhanVienNhan?.ChucVu?.TenChucVu ?? "—",
                    tenCa = yeuCau.PhanCaNhan?.CaLamViec?.TenCa ?? "—",
                    ngayLamViec = yeuCau.PhanCaNhan?.NgayLamViec.ToString("dd/MM/yyyy") ?? "—",
                    gioCa = yeuCau.PhanCaNhan?.CaLamViec == null ? "—" : $"{yeuCau.PhanCaNhan.CaLamViec.GioBatDau:HH:mm} – {yeuCau.PhanCaNhan.CaLamViec.GioKetThuc:HH:mm}",
                    quaDem = yeuCau.PhanCaNhan?.CaLamViec?.QuaDem ?? false,
                    gioOtDuKien = yeuCau.PhanCaNhan?.GioTangCaDuKien ?? 0m,
                    suKien = MapEvent(yeuCau.MaPhanCaNhan)
                }
            }
        });
    }

    // Hàm AJAX đếm số đơn đổi ca đang chờ duyệt trong phạm vi phụ trách để hiển thị badge trên thanh menu.
    /// <summary>
    /// API trả về số lượng yêu cầu đổi ca đang chờ duyệt (CHO_DUYET) của user hiện tại (để cập nhật Badge).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> PendingCount()
    {
        var scopeDept = GetManagerDepartmentScope();
        var currentEmpId = GetCurrentEmployeeId();
        var query = _context.YeuCauDoiCas.AsNoTracking().Where(y => y.TrangThai == STATUS_CHO_DUYET);

        if (currentEmpId.HasValue)
        {
            query = query.Where(y => y.MaNhanVienGui != currentEmpId.Value && y.MaNhanVienNhan != currentEmpId.Value);
        }

        if (scopeDept.HasValue)
        {
            if (scopeDept.Value <= 0)
                return Json(new { count = 0 });

            query = query.Where(y =>
                (y.NhanVienGui != null && y.NhanVienGui.MaPhongBan == scopeDept.Value) ||
                (y.NhanVienNhan != null && y.NhanVienNhan.MaPhongBan == scopeDept.Value));
        }

        var count = await query.CountAsync();
        return Json(new { count });
    }

    /// <summary>
    /// Bộ phận mà Quản lý được thao tác. <c>null</c> = không giới hạn (HR/Admin/IT).
    /// <c>-1</c> = Manager nhưng thiếu claim phòng ban ⇒ không khớp phòng ban nào.
    /// </summary>
    private int? GetManagerDepartmentScope() => User.GetManagedDepartmentScope();

    private int? GetCurrentEmployeeId() =>
        int.TryParse(User.FindFirstValue("EmployeeId"), out var employeeId) ? employeeId : null;

    private bool IsAjaxRequest() =>
        string.Equals(Request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Trả kết quả theo đúng đường mà yêu cầu đến. AJAX nhận JSON để cập nhật
    /// hàng trong bảng tại chỗ — không reload cả trang làm mất vị trí cuộn và
    /// bộ lọc người dùng đang chọn. Form thường vẫn nhận redirect như cũ.
    /// </summary>
    private IActionResult Finish(bool thanhCong, string thongDiep, object? duLieu = null)
    {
        if (IsAjaxRequest())
        {
            if (!thanhCong)
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
            }

            return Json(new { success = thanhCong, message = thongDiep, data = duLieu });
        }

        TempData[thanhCong ? "Success" : "Error"] = thongDiep;
        return RedirectToAction(nameof(Index));
    }
}
