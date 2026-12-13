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

public partial class PhanCaController
{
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
    // Hàm lưu cấu hình định biên tối thiểu theo ca hoặc theo ngày vào bảng dinh_bien_ca / dinh_bien_ngay.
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

}
