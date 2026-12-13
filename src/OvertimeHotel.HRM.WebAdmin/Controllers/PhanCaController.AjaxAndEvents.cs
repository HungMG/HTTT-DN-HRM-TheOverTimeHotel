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
    // Hàm AJAX nạp popup chi tiết giờ công cá nhân (Read Detail): tổng hợp ca trực, giờ vào ra, OT, công sự kiện, đổi ca và giải trình.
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

        var swapsByShift = new Dictionary<int, List<object>>();
        int soLuotDoiCa = 0;
        int soDoiCaDangCho = 0;
        if (shiftIds.Count > 0)
        {
            var swapRecords = await _context.YeuCauDoiCas.AsNoTracking()
                .Include(y => y.NhanVienGui)
                .Include(y => y.NhanVienNhan)
                .Include(y => y.PhanCaGui)!.ThenInclude(p => p!.CaLamViec)
                .Include(y => y.PhanCaNhan)!.ThenInclude(p => p!.CaLamViec)
                .Where(y => (y.TrangThai == "DA_DUYET" || y.TrangThai == "CHO_DUYET" || y.TrangThai == "CHO_NGUOI_NHAN")
                            && (shiftIds.Contains(y.MaPhanCaGui) || shiftIds.Contains(y.MaPhanCaNhan)))
                .OrderByDescending(y => y.NgayDuyet ?? y.NgayGui)
                .ToListAsync();

            static string FormatSwapShiftShort(PhanCa? pc)
            {
                if (pc == null) return "—";
                var ten = pc.CaLamViec?.TenCa ?? $"Ca #{pc.MaCa}";
                var shortTen = ten.Contains('(') ? ten[..ten.IndexOf('(')].Trim() : ten;
                return $"{shortTen} ({pc.NgayLamViec:dd/MM})";
            }

            var approvedSwapShiftIds = new HashSet<int>();
            var pendingSwapShiftIds = new HashSet<int>();

            foreach (var sw in swapRecords)
            {
                var tenGui = sw.NhanVienGui != null ? $"{sw.NhanVienGui.Ho} {sw.NhanVienGui.Ten}".Trim() : $"NV #{sw.MaNhanVienGui}";
                var tenNhan = sw.NhanVienNhan != null ? $"{sw.NhanVienNhan.Ho} {sw.NhanVienNhan.Ten}".Trim() : $"NV #{sw.MaNhanVienNhan}";
                var isApproved = sw.TrangThai == "DA_DUYET";

                if (shiftIds.Contains(sw.MaPhanCaGui))
                {
                    if (!swapsByShift.TryGetValue(sw.MaPhanCaGui, out var list))
                    {
                        list = new List<object>();
                        swapsByShift[sw.MaPhanCaGui] = list;
                    }
                    list.Add(new
                    {
                        maYeuCau = sw.MaYeuCau,
                        trangThai = sw.TrangThai,
                        tenDoiTac = isApproved ? tenGui : tenNhan,
                        tomTat = isApproved ? $"Trực thay cho {tenGui}" : $"Đề nghị đổi với {tenNhan}",
                        caDoiLabel = FormatSwapShiftShort(sw.PhanCaNhan),
                        lyDo = sw.LyDo
                    });
                    if (isApproved) approvedSwapShiftIds.Add(sw.MaPhanCaGui);
                    else pendingSwapShiftIds.Add(sw.MaPhanCaGui);
                }

                if (shiftIds.Contains(sw.MaPhanCaNhan))
                {
                    if (!swapsByShift.TryGetValue(sw.MaPhanCaNhan, out var list))
                    {
                        list = new List<object>();
                        swapsByShift[sw.MaPhanCaNhan] = list;
                    }
                    list.Add(new
                    {
                        maYeuCau = sw.MaYeuCau,
                        trangThai = sw.TrangThai,
                        tenDoiTac = isApproved ? tenNhan : tenGui,
                        tomTat = isApproved ? $"Trực thay cho {tenNhan}" : $"Đề nghị đổi với {tenGui}",
                        caDoiLabel = FormatSwapShiftShort(sw.PhanCaGui),
                        lyDo = sw.LyDo
                    });
                    if (isApproved) approvedSwapShiftIds.Add(sw.MaPhanCaNhan);
                    else pendingSwapShiftIds.Add(sw.MaPhanCaNhan);
                }
            }

            soLuotDoiCa = approvedSwapShiftIds.Count;
            soDoiCaDangCho = pendingSwapShiftIds.Count;
        }

        var rangeStartUtc = HotelEventRules.ToUtc(start.ToDateTime(TimeOnly.MinValue));
        var rangeEndUtc = HotelEventRules.ToUtc(end.AddDays(2).ToDateTime(TimeOnly.MinValue));
        var empEventAssignments = await _context.PhanCongDuAns.AsNoTracking()
            .Include(p => p.DuAn)
            .Include(p => p.CongThucTes)
            .Where(p => p.MaNhanVien == maNhanVien
                        && p.TrangThaiThamGia != "HUY_PHAN_CONG"
                        && p.TrangThaiThamGia != "DA_HUY"
                        && p.DuAn != null
                        && p.DuAn.TrangThai != "HUY"
                        && ((p.MaPhanCa.HasValue && shiftIds.Contains(p.MaPhanCa.Value))
                            || (p.BatDau < rangeEndUtc && p.KetThuc > rangeStartUtc)))
            .OrderByDescending(p => p.BatDau)
            .ToListAsync();

        var vnOffset = ShiftSchedulingPolicy.VietnamOffset;
        var nowUtc = DateTimeOffset.UtcNow;

        static string FormatEventRatingLabel(string? rating) => rating switch
        {
            "XUAT_SAC" => "Xuất sắc",
            "HOAN_THANH" => "Hoàn thành",
            "KHONG_THAM_GIA" => "Không tham gia",
            _ => "Chưa đánh giá"
        };

        var eventItemsByShift = new Dictionary<int, List<object>>();
        double tongGioSuKienXacNhan = 0d;
        double tongGioSuKienDuKien = 0d;

        foreach (var pc in empEventAssignments)
        {
            var ev = pc.DuAn!;
            var pcStartVn = pc.BatDau.ToOffset(vnOffset);
            var pcEndVn = pc.KetThuc.ToOffset(vnOffset);
            var gioDuKien = Math.Round(Math.Max(0d, (pc.KetThuc - pc.BatDau).TotalHours), 2);
            var confirmedHours = pc.CongThucTes.Count > 0
                ? (double?)Math.Round(pc.CongThucTes.Sum(ct => Math.Max(0d, (ct.KetThuc - ct.BatDau).TotalHours)), 2)
                : null;

            tongGioSuKienDuKien += gioDuKien;
            if (confirmedHours.HasValue)
            {
                tongGioSuKienXacNhan += confirmedHours.Value;
            }

            var evDto = new
            {
                maPhanCong = pc.MaPhanCong,
                maDuAn = ev.MaDuAn,
                maSuKienCode = $"SK-{ev.MaDuAn:D4}",
                tenDuAn = ev.TenDuAn,
                loaiDuAn = HotelEventRules.TypeLabels.GetValueOrDefault(ev.LoaiDuAn, ev.LoaiDuAn),
                trangThai = ev.TrangThai,
                trangThaiLabel = HotelEventRules.StatusLabels.GetValueOrDefault(ev.TrangThai, ev.TrangThai),
                diaDiem = HotelEventRules.VenueLabel(ev.DiaDiem),
                vaiTroDuAn = pc.VaiTroDuAn,
                nhiemVuCuThe = pc.NhiemVuCuThe,
                khungGioThamGia = pcStartVn.Date == pcEndVn.Date
                    ? $"{pcStartVn:HH:mm}–{pcEndVn:HH:mm}"
                    : $"{pcStartVn:dd/MM HH:mm}–{pcEndVn:dd/MM HH:mm}",
                gioDuKien,
                gioThucTe = confirmedHours,
                danhGia = pc.DanhGia,
                danhGiaLabel = FormatEventRatingLabel(pc.DanhGia),
                daKhoa = HotelEventRules.IsEventLockedForStaffing(ev, nowUtc),
                chiTietUrl = $"/SuKien/Details/{ev.MaDuAn}?tab=staff"
            };

            if (pc.MaPhanCa.HasValue && shiftIds.Contains(pc.MaPhanCa.Value))
            {
                if (!eventItemsByShift.TryGetValue(pc.MaPhanCa.Value, out var list))
                {
                    list = new List<object>();
                    eventItemsByShift[pc.MaPhanCa.Value] = list;
                }
                list.Add(evDto);
            }
            else
            {
                foreach (var sh in shifts.Where(s => HotelEventRules.Overlaps(s.BatDauDuKien, s.KetThucDuKien, pc.BatDau, pc.KetThuc)))
                {
                    if (!eventItemsByShift.TryGetValue(sh.MaPhanCa, out var list))
                    {
                        list = new List<object>();
                        eventItemsByShift[sh.MaPhanCa] = list;
                    }
                    list.Add(evDto);
                }
            }
        }

        int soDungGio = 0, soDiTre = 0, soVeSom = 0, soViPham = 0, soVangMat = 0, soNghiPhep = 0;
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
            else if (status == AttendanceCalculator.STATUS_DI_TRE) { soDiTre++; soViPham++; }
            else if (status == AttendanceCalculator.STATUS_VE_SOM) { soVeSom++; soViPham++; }
            else if (status == AttendanceCalculator.STATUS_TRE_VA_SOM) { soDiTre++; soVeSom++; soViPham++; }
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
                giaiTrinhMa = hasExp ? (int?)exp.MaGiaiTrinh : null,
                suKiens = eventItemsByShift.TryGetValue(p.MaPhanCa, out var shiftEvs) ? shiftEvs : new List<object>(),
                doiCas = swapsByShift.TryGetValue(p.MaPhanCa, out var shiftSwaps) ? shiftSwaps : new List<object>()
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
                soViPham,
                soVangMat,
                soNghiPhep,
                tongGioLamThucTe = Math.Round(tongGioLam, 1),
                tongGioOt = Math.Round(tongGioOt, 1),
                soLuotSuKien = empEventAssignments.Count,
                tongGioSuKienXacNhan = Math.Round(tongGioSuKienXacNhan, 1),
                tongGioSuKienDuKien = Math.Round(tongGioSuKienDuKien, 1),
                soLuotDoiCa,
                soDoiCaDangCho
            },
            items = rows
        });
    }

    // Hàm AJAX nạp danh sách nhân sự trực ca trùng giờ và nhân sự rảnh cho sự kiện, kèm cờ khóa nếu sự kiện đã xong/kết thúc.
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

        var nowUtc = DateTimeOffset.UtcNow;
        var isEventLocked = HotelEventRules.IsEventLockedForStaffing(ev, nowUtc);
        var lockReason = isEventLocked ? HotelEventRules.GetStaffingLockReason(ev, nowUtc) : null;

        var vnOffset = ShiftSchedulingPolicy.VietnamOffset;
        var eventStart = ev.NgayBatDau;
        var eventEnd = HotelEventRules.EffectiveEnd(ev);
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
                    coTheGan = !isEventLocked && existingAssignment == null && !busyOther && overlappingShift.DaCongBo,
                    lyDo = existingAssignment != null
                        ? $"Đã gán ({existingAssignment.VaiTroDuAn})"
                        : (isEventLocked
                            ? "Sự kiện đã khóa phân công"
                            : (busyOther ? "Đang trùng sự kiện khác" : (!overlappingShift.DaCongBo ? "Ca chưa công bố" : null)))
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

                var canQuickSchedule = !isEventLocked && !weeklyCheck.HasConflict && !restCheck.HasConflict && !busyOther;
                var reason = isEventLocked ? "Sự kiện đã khóa phân công"
                    : (busyOther ? "Trùng sự kiện khác"
                    : (weeklyCheck.HasConflict ? "Đã đủ 6 ngày/tuần"
                    : (restCheck.HasConflict ? "Không đủ 8h nghỉ giữa ca" : null)));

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
            isLocked = isEventLocked,
            lockReason,
            suKien = new
            {
                maDuAn = ev.MaDuAn,
                tenDuAn = ev.TenDuAn,
                trangThai = ev.TrangThai,
                trangThaiLabel = HotelEventRules.StatusLabels.GetValueOrDefault(ev.TrangThai, ev.TrangThai),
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

    // Hàm AJAX gán nhanh nhân sự vào sự kiện (Create/Update): chặn cứng đầu hàm nếu sự kiện đã khóa để không sinh ca mồ côi.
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

        // Chặn cứng TRƯỚC khi tạo ca mới hoặc gán nhân sự nếu sự kiện đã hoàn thành / hủy / chờ nghiệm thu / quá giờ kết thúc
        var nowUtc = DateTimeOffset.UtcNow;
        if (HotelEventRules.IsEventLockedForStaffing(ev, nowUtc))
        {
            return Json(new { success = false, message = HotelEventRules.GetStaffingLockReason(ev, nowUtc) });
        }

        var vnOffset = ShiftSchedulingPolicy.VietnamOffset;
        var eventStart = ev.NgayBatDau;
        var eventEnd = HotelEventRules.EffectiveEnd(ev);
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

}
