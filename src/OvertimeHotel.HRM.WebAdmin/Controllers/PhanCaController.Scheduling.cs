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
    // Hàm thêm mới ca trực hàng loạt (Create): kiểm tra hợp đồng, nghỉ phép, nghỉ đủ 8h, tối đa 6 ngày/tuần rồi ghi vào bảng phan_ca.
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

    // Hàm xếp ca nhanh cả tuần (Create nhanh) cho từng nhân viên theo khung tuần đang xem.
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

    // Hàm tự động xếp ca hành chính cả tuần (T2–T7) cho khối văn phòng, chỉ dành cho HR và Admin.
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

    // Hàm xóa hoặc hủy mềm lượt phân ca (Delete): chặn xóa ca quá khứ hoặc đã chấm công; ca đã công bố/gắn sự kiện chuyển sang DA_HUY.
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


    // Hàm AJAX gán mới, đổi ca hoặc xóa ca nhanh (maCa = 0) ngay trên ô ma trận tuần (Create / Update / Delete tại chỗ).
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


    // Hàm phụ trợ xử lý hủy mềm ca trực đã công bố hoặc đang gắn làm ca nguồn sự kiện, giữ lại dấu vết kiểm toán.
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

}
