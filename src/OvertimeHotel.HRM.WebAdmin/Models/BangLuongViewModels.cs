using System.ComponentModel.DataAnnotations;
using OvertimeHotel.HRM.Core.Models;

namespace OvertimeHotel.HRM.WebAdmin.Models;

public class BangLuongIndexViewModel
{
    public int SelectedThang { get; set; }
    public int SelectedNam { get; set; }
    public KyLuong? CurrentPeriod { get; set; }
    public List<KyLuong> Periods { get; set; } = [];
    public List<PhieuLuongRowViewModel> Items { get; set; } = [];

    public string? SearchKeyword { get; set; }
    public string? DepartmentFilter { get; set; }
    public List<string> Departments { get; set; } = [];

    // Thống kê tài chính
    public int TotalEmployees => Items.Count;
    public decimal TotalGross => Items.Sum(i => i.TongGross);
    public decimal TotalDeductions => Items.Sum(i => i.TongKhauTru);
    public decimal TotalNet => Items.Sum(i => i.ThucNhan);
    public decimal TotalEventBonus => Items.Sum(i => i.TienSuKien);
    public int TotalEventStaffCount => Items.Count(i => i.TienSuKien > 0);

    // Quyền hạn thao tác
    public bool CanCalculate { get; set; }
    public bool CanPublishDraft { get; set; }
    public bool IsReviewingDraft { get; set; }
    public DateTimeOffset? HanPhanHoi { get; set; }
    public DateTimeOffset? NgayPhatHanhNhap { get; set; }
    public string? NguoiPhatHanhNhap { get; set; }
    public bool CanSubmitApproval { get; set; }
    public bool CanApprove { get; set; }
    public bool CanLock { get; set; }
    public bool CanPublishAndExport { get; set; }
    public bool ArePayslipsPublished => (CurrentPeriod?.PhieuLuongs.Any(p => p.TrangThai == OvertimeHotel.HRM.Core.Constants.SalaryConstants.PAYSLIP_PAID) == true)
                                        || (Items.Count > 0 && Items.All(i => i.TrangThai == OvertimeHotel.HRM.Core.Constants.SalaryConstants.PAYSLIP_PAID));

    // Phân định vai trò (Separation of Duties)
    public bool IsHR { get; set; }
    public bool IsAdminOrBoss { get; set; }
    public bool ShowPayrollData { get; set; }

    public string? SuccessMessage { get; set; }
    public IReadOnlyList<OvertimeHotel.HRM.WebAdmin.Services.UnacceptedEventReminderItem> UnacceptedEvents { get; set; } = [];
    public bool HasUnacceptedEvents => UnacceptedEvents.Count > 0;
    public IReadOnlyList<PendingExplanationWarningItem> PendingExplanations { get; set; } = [];
    public bool HasPendingExplanations => PendingExplanations.Count > 0;
    public string? ErrorMessage { get; set; }
}

public sealed record PendingExplanationWarningItem(
    int MaGiaiTrinh,
    int MaPhanCa,
    string HoTenNhanVien,
    DateOnly NgayLamViec,
    string TrangThai,
    string TrangThaiLabel);

public class PhieuLuongRowViewModel
{
    public int MaPhieuLuong { get; set; }
    public int MaNhanVien { get; set; }
    public string MaNvFormatted => $"NV{MaNhanVien:D4}";
    public string HoTen { get; set; } = string.Empty;
    public string PhongBan { get; set; } = string.Empty;
    public string ChucVu { get; set; } = string.Empty;
    public decimal LuongCoBan { get; set; }
    public decimal NgayCongThucTe { get; set; }
    public decimal TienLuongCong { get; set; }
    public decimal TienTangCa { get; set; }
    public decimal TongPhuCap { get; set; }
    public decimal TongThuong { get; set; }
    public decimal TienSuKien { get; set; }
    public decimal TongGross => TienLuongCong + TienTangCa + TongPhuCap + TongThuong;
    public decimal TongKhauTru { get; set; }
    public decimal ThucNhan { get; set; }
    public string TrangThai { get; set; } = string.Empty;
}

public class PhieuLuongDetailViewModel
{
    public int MaPhieuLuong { get; set; }
    public int MaNhanVien { get; set; }
    public string MaNvFormatted => $"NV{MaNhanVien:D4}";
    public string HoTen { get; set; } = string.Empty;
    public string PhongBan { get; set; } = string.Empty;
    public string ChucVu { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string DienThoai { get; set; } = string.Empty;
    public int Thang { get; set; }
    public int Nam { get; set; }
    public DateOnly TuNgay { get; set; }
    public DateOnly DenNgay { get; set; }
    public string TrangThai { get; set; } = string.Empty;
    public string PeriodStatus { get; set; } = string.Empty;
    public bool IsLocked => PeriodStatus == "KHOA_SO";

    // Thống kê chấm công, ngày công, tăng ca & kỷ luật (Attendance & Discipline Summary)
    public int CongChuan => OvertimeHotel.HRM.Core.Constants.SalaryConstants.STANDARD_WORKING_DAYS; // 26 ngày
    public decimal NgayDiLam { get; set; }
    public decimal NgayNghiPhep { get; set; }
    public decimal NgayNghiKhongLuong { get; set; }
    public int SoCaBo { get; set; }

    public decimal TongGioOt { get; set; }
    public decimal GioOtThuong { get; set; }
    public decimal GioOtCuoiTuan { get; set; }
    public decimal GioOtNgayLe { get; set; }

    public int SoLanDiMuon { get; set; }
    public int TongPhutDiMuon { get; set; }
    public int SoLanVeSom { get; set; }
    public int TongPhutVeSom { get; set; }
    public bool CanEdit { get; set; }
    public bool IsHR { get; set; }

    // Tầng 1: Thu nhập (Gross)
    public decimal LuongCoBan { get; set; }
    public decimal NgayCongThucTe { get; set; }
    public decimal TienLuongCong { get; set; }

    public List<ChiTietKhoanItemViewModel> OvertimeItems { get; set; } = [];
    public decimal TienTangCa { get; set; }
    public List<OvertimeShiftDetailItemViewModel> OvertimeShiftDetails { get; set; } = [];

    public ChiTietKhoanItemViewModel? NightShiftItem { get; set; }
    public decimal TienCaDem => NightShiftItem?.SoTien ?? 0m;
    public List<NightShiftDetailItemViewModel> NightShiftDetails { get; set; } = [];

    public ChiTietKhoanItemViewModel? MealAllowanceItem { get; set; }
    public decimal TienAnCa => MealAllowanceItem?.SoTien ?? 0m;

    public ChiTietKhoanItemViewModel? HolidayWorkItem { get; set; }
    public decimal TienLamNgayLe => HolidayWorkItem?.SoTien ?? 0m;
    public List<HolidayShiftDetailItemViewModel> HolidayShiftDetails { get; set; } = [];

    public List<ChiTietKhoanItemViewModel> OtherAllowances { get; set; } = [];
    public List<ChiTietKhoanItemViewModel> EventAllowances { get; set; } = [];
    public List<EventSettlementDetailItemViewModel> EventSettlementDetails { get; set; } = [];
    public decimal TongPhuCap { get; set; }

    public List<ChiTietKhoanItemViewModel> BonusItems { get; set; } = [];
    public decimal TongThuong { get; set; }

    public decimal TongGross => TienLuongCong + TienTangCa + TongPhuCap + TongThuong;

    // Tầng 2: Khấu trừ
    public InsuranceDetailViewModel? Insurance { get; set; }
    public decimal TongBaoHiem => Insurance?.TongBaoHiem ?? 0m;

    public List<FineViolationItemViewModel> Violations { get; set; } = [];
    public decimal TongTienPhat { get; set; }

    public TaxDetailViewModel? Tax { get; set; }
    public decimal TienThue => Tax?.TienThue ?? 0m;

    public List<ChiTietKhoanItemViewModel> AdvanceItems { get; set; } = [];
    public decimal TongKhauTru { get; set; }

    // Thực nhận (Net)
    public decimal ThucNhan { get; set; }
    public string ThucNhanBangChu { get; set; } = string.Empty;
    public bool IsBalanced => Math.Abs(ThucNhan - (TongGross - TongKhauTru)) < 0.01m;

    public List<PayslipPeriodOptionViewModel> AvailablePeriods { get; set; } = [];

    public AdjustSalaryItemInput AdjustInput { get; set; } = new();

    public string? SuccessMessage { get; set; }
    public string? ErrorMessage { get; set; }
}

public class PayslipPeriodOptionViewModel
{
    public int MaPhieuLuong { get; set; }
    public int Thang { get; set; }
    public int Nam { get; set; }
    public string TrangThaiKy { get; set; } = string.Empty;
    public string Label => $"Tháng {Thang:D2}/{Nam}";
}

public class ChiTietKhoanItemViewModel
{
    public int MaChiTiet { get; set; }
    public int? MaDuAn { get; set; }
    public string LoaiKhoan { get; set; } = string.Empty;
    public string TenKhoan { get; set; } = string.Empty;
    public decimal SoTien { get; set; }
    public string? GhiChu { get; set; }
    public bool CanDelete { get; set; }
}

public class InsuranceDetailViewModel
{
    public decimal LuongDongBaoHiem { get; set; }
    public decimal TyLeBhxh { get; set; } = 8.00m;
    public decimal TienBhxh { get; set; }
    public decimal TyLeBhyt { get; set; } = 1.50m;
    public decimal TienBhyt { get; set; }
    public decimal TyLeBhtn { get; set; } = 1.00m;
    public decimal TienBhtn { get; set; }
    public decimal TongBaoHiem { get; set; }
}

public class FineViolationItemViewModel
{
    public string LoaiTru { get; set; } = string.Empty;
    public int SoPhutViPham { get; set; }
    public decimal SoTienTru { get; set; }
    public string LyDoChiTiet { get; set; } = string.Empty;
}

public class TaxDetailViewModel
{
    public decimal ThuNhapChiuThue { get; set; }
    public decimal GiamTruBanThan { get; set; } = 15500000.00m;
    public int SoNguoiPhuThuoc { get; set; }
    public decimal GiamTruPhuThuoc { get; set; }
    public decimal ThuNhapTinhThue { get; set; }
    public decimal TienThue { get; set; }
}

public class AdjustSalaryItemInput
{
    public int MaPhieuLuong { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn loại khoản")]
    public string LoaiKhoan { get; set; } = "PHU_CAP";

    [Required(ErrorMessage = "Vui lòng nhập tên khoản điều chỉnh")]
    [StringLength(150, ErrorMessage = "Tên khoản tối đa 150 ký tự")]
    public string TenKhoan { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số tiền")]
    [Range(1000, 500000000, ErrorMessage = "Số tiền phải từ 1.000đ đến 500.000.000đ")]
    public decimal SoTien { get; set; }

    [StringLength(255, ErrorMessage = "Ghi chú tối đa 255 ký tự")]
    public string? GhiChu { get; set; }
}

public class RejectPayrollInput
{
    public int MaKyLuong { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập lý do từ chối bảng lương")]
    [StringLength(500, MinimumLength = 5, ErrorMessage = "Lý do từ chối từ 5 đến 500 ký tự")]
    public string LyDo { get; set; } = string.Empty;
}

public class PublishDraftPayrollInput
{
    public int MaKyLuong { get; set; }
    public int Thang { get; set; }
    public int Nam { get; set; }

    [Range(1, 14, ErrorMessage = "Số ngày phản hồi từ 1 đến 14 ngày")]
    public int SoNgayPhanHoi { get; set; } = 3;

    public DateTime? HanPhanHoiTuyChinh { get; set; }
}

public static class PayrollDisplayFormat
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static string GetVietnameseDayOfWeek(DateOnly date) => date.DayOfWeek switch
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

    public static string FormatTime(DateTimeOffset? value) =>
        value?.ToOffset(VietnamOffset).ToString("HH:mm") ?? "--:--";

    public static string FormatDate(DateTimeOffset? value) =>
        value?.ToOffset(VietnamOffset).ToString("dd/MM/yyyy") ?? "--/--/----";

    public static string FormatDateTime(DateTimeOffset? value) =>
        value?.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm") ?? "--";

    public static string FormatDuration(decimal minutes)
    {
        var totalMinutes = (int)Math.Round(minutes, MidpointRounding.AwayFromZero);
        if (totalMinutes <= 0) return "0 phút";
        var hours = totalMinutes / 60;
        var mins = totalMinutes % 60;
        if (hours == 0) return $"{mins} phút";
        return mins == 0 ? $"{hours} giờ" : $"{hours}h {mins:D2}p";
    }
}

public class HolidayShiftDetailItemViewModel
{
    public DateOnly NgayLamViec { get; set; }
    public string ThuTrongTuan => PayrollDisplayFormat.GetVietnameseDayOfWeek(NgayLamViec);
    public string TenNgayLe { get; set; } = string.Empty;
    public string TenCa { get; set; } = string.Empty;
    public TimeOnly? GioBatDau { get; set; }
    public TimeOnly? GioKetThuc { get; set; }
    public decimal GioChuan { get; set; } = 8m;
    public decimal HeSoPhuTroi { get; set; } = 2.0m;
    public decimal DonGiaGio { get; set; }
    public decimal ThanhTien { get; set; }
    public DateTimeOffset? GioCheckIn { get; set; }
    public DateTimeOffset? GioCheckOut { get; set; }
}

public class OvertimeShiftDetailItemViewModel
{
    public DateOnly NgayLamViec { get; set; }
    public string ThuTrongTuan => PayrollDisplayFormat.GetVietnameseDayOfWeek(NgayLamViec);
    public string TenCa { get; set; } = string.Empty;
    public TimeOnly? GioBatDau { get; set; }
    public TimeOnly? GioKetThuc { get; set; }
    public decimal SoGioOt { get; set; }
    public string LoaiOt { get; set; } = string.Empty;
    public decimal HeSo { get; set; } = 1.5m;
    public decimal DonGiaGio { get; set; }
    public decimal ThanhTien { get; set; }
    public DateTimeOffset? GioCheckIn { get; set; }
    public DateTimeOffset? GioCheckOut { get; set; }
    public string? GhiChu { get; set; }
}

public class NightShiftDetailItemViewModel
{
    public DateOnly NgayLamViec { get; set; }
    public string ThuTrongTuan => PayrollDisplayFormat.GetVietnameseDayOfWeek(NgayLamViec);
    public string TenCa { get; set; } = string.Empty;
    public TimeOnly? GioBatDau { get; set; }
    public TimeOnly? GioKetThuc { get; set; }
    public decimal GioChuan { get; set; } = 8m;
    public decimal TyLePhuCap { get; set; } = 30m;
    public decimal DonGiaGio { get; set; }
    public decimal ThanhTien { get; set; }
    public DateTimeOffset? GioCheckIn { get; set; }
    public DateTimeOffset? GioCheckOut { get; set; }
}

public class EventSettlementSliceViewModel
{
    public DateTimeOffset BatDau { get; set; }
    public DateTimeOffset KetThuc { get; set; }
    public decimal SoPhut { get; set; }
    public decimal LuongCoBan { get; set; }
    public int MaHopDong { get; set; }
    public decimal HeSo { get; set; }
    public decimal DonGiaGio { get; set; }
    public decimal ThanhTien { get; set; }
}

public class EventSettlementDetailItemViewModel
{
    public int MaChiTiet { get; set; }
    public int? MaQuyetToan { get; set; }
    public int? MaDuAn { get; set; }
    public string MaSuKienFormatted => MaDuAn.HasValue ? $"SK-{MaDuAn.Value}" : "Sự kiện";
    public string TenKhoan { get; set; } = string.Empty;
    public string TenSuKien { get; set; } = string.Empty;
    public string LoaiSuKien { get; set; } = string.Empty;
    public string DiaDiem { get; set; } = string.Empty;
    public DateTimeOffset? SuKienBatDau { get; set; }
    public DateTimeOffset? SuKienKetThuc { get; set; }

    public string VaiTro { get; set; } = string.Empty;
    public string TenCaNguon { get; set; } = string.Empty;
    public string DanhGia { get; set; } = string.Empty;
    public DateOnly? ThangPhatSinh { get; set; }

    // Giờ phân công (kế hoạch)
    public DateTimeOffset? PhanCongBatDau { get; set; }
    public DateTimeOffset? PhanCongKetThuc { get; set; }
    public decimal SoPhutPhanCong { get; set; }

    // Giờ tham gia thực tế (từ CongSuKien / CanCuTinh)
    public DateTimeOffset? ThamGiaBatDau { get; set; }
    public DateTimeOffset? ThamGiaKetThuc { get; set; }
    public decimal SoPhutThamGia { get; set; }

    // Giờ nghiệm thu (thanh toán) & thông tin chốt quyết toán
    public decimal SoPhutNghiemThu { get; set; }
    public DateTimeOffset? NgayNghiemThu { get; set; }
    public string NguoiNghiemThu { get; set; } = string.Empty;

    public decimal HeSo { get; set; }
    public decimal DonGiaGio { get; set; }
    public decimal SoTien { get; set; }
    public string? GhiChu { get; set; }
    public bool LaTheoGio { get; set; }
    public List<EventSettlementSliceViewModel> Slices { get; set; } = [];
}

