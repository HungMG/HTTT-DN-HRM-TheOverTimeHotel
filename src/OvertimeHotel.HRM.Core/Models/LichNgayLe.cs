using OvertimeHotel.HRM.Core.Constants;

namespace OvertimeHotel.HRM.Core.Models;

/// <summary>
/// Bản ghi cấu hình / ghi đè ngày lễ và ngày nghỉ bù của khách sạn trong bảng <c>public.lich_ngay_le</c>.
/// Kết hợp cùng bộ tính lịch Âm/Dương tự động chuẩn Việt Nam (UTC+7) để dùng chung cho
/// Cuốn lịch Phân ca, Lịch Sự kiện và Hệ thống Tính lương.
/// </summary>
public class LichNgayLe
{
    public int MaNgayLe { get; set; }
    public DateOnly Ngay { get; set; }
    public string TenNgayLe { get; set; } = string.Empty;
    public string LoaiNgay { get; set; } = HolidayTypes.LE_CHINH_THUC;
    public string PhamViApDung { get; set; } = HolidayScopes.TOAN_CONG_TY;
    public string HeLich { get; set; } = HolidayCalendarSystems.DUONG_LICH;
    public bool ApDungHeSoLe { get; set; } = true;
    public bool TuDongSinh { get; set; }
    public bool DangHieuLuc { get; set; } = true;
    public string? GhiChu { get; set; }
    public DateTimeOffset CapNhatLuc { get; set; } = DateTimeOffset.UtcNow;
}
