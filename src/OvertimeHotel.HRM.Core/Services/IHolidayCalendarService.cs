using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Utilities;

namespace OvertimeHotel.HRM.Core.Services;

/// <summary>
/// Thông tin ngày lễ đã được tổng hợp từ bộ tính Âm/Dương tự động và bảng ghi đè <c>lich_ngay_le</c>.
/// </summary>
public sealed record ResolvedHolidayInfo(
    DateOnly Date,
    string TenNgayLe,
    string LoaiNgay,
    string PhamViApDung,
    string HeLich,
    bool ApDungHeSoLe,
    bool DangHieuLuc,
    bool LaTuyChinh,
    bool TuDongSinh,
    string? GhiChu,
    VietnamLunarDate LunarDate)
{
    public bool LaNghiBu => LoaiNgay == HolidayTypes.NGHI_BU_LE;
    public bool ChiApDungHanhChinh => PhamViApDung == HolidayScopes.HANH_CHINH;

    /// <summary>
    /// Ngày này có tính hệ số lương Lễ cho ca có <paramref name="shiftWorkMode"/> hay không.
    /// </summary>
    public bool AppliesPayrollHolidayTo(string? shiftWorkMode) =>
        DangHieuLuc && ApDungHeSoLe && HolidayScopes.AppliesToWorkMode(PhamViApDung, shiftWorkMode);
}

/// <summary>
/// Dữ liệu đầu vào khi HR/Admin cấu hình hoặc ghi đè một ngày lễ / ngày nghỉ bù trên lịch công ty.
/// </summary>
public sealed class HolidayOverrideInput
{
    public DateOnly Ngay { get; set; }
    public string TenNgayLe { get; set; } = string.Empty;
    public string LoaiNgay { get; set; } = HolidayTypes.NGHI_BU_LE;
    public string PhamViApDung { get; set; } = HolidayScopes.HANH_CHINH;
    public string HeLich { get; set; } = HolidayCalendarSystems.NGHI_BU;
    public bool ApDungHeSoLe { get; set; } = true;
    public bool DangHieuLuc { get; set; } = true;
    public string? GhiChu { get; set; }
}

/// <summary>
/// Dịch vụ lịch ngày lễ Âm/Dương &amp; nghỉ bù dùng chung giữa Phân ca, Sự kiện và Tính lương.
/// </summary>
public interface IHolidayCalendarService
{
    /// <summary>
    /// Lấy từ điển các ngày lễ còn hiệu lực trong khoảng [<paramref name="start"/>, <paramref name="end"/>].
    /// </summary>
    Task<Dictionary<DateOnly, ResolvedHolidayInfo>> GetHolidaysInRangeAsync(
        DateOnly start,
        DateOnly end,
        bool includeDisabled = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lấy toàn bộ danh sách ngày lễ trong một năm Dương lịch (kể cả ngày đã tắt nếu <paramref name="includeDisabled"/> = true).
    /// </summary>
    Task<IReadOnlyList<ResolvedHolidayInfo>> GetYearHolidaysAsync(
        int year,
        bool includeDisabled = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Kiểm tra nhanh trong vòng lặp tính lương xem một ngày có áp dụng hệ số lương Lễ cho chế độ ca tương ứng không.
    /// </summary>
    bool IsHolidayForShift(
        DateOnly date,
        string? shiftWorkMode,
        IReadOnlyDictionary<DateOnly, ResolvedHolidayInfo> holidays);

    /// <summary>
    /// Tạo mới hoặc cập nhật bản ghi ghi đè ngày lễ / nghỉ bù trong bảng <c>lich_ngay_le</c>.
    /// </summary>
    Task<(bool Success, string Message)> UpsertOverrideAsync(
        HolidayOverrideInput input,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Xóa bản ghi ghi đè để ngày trở về trạng thái tự động mặc định theo lịch thực tế.
    /// </summary>
    Task<(bool Success, string Message)> DeleteOverrideAsync(
        DateOnly date,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Đồng bộ (lưu) toàn bộ ngày lễ tự động của một năm vào bảng <c>lich_ngay_le</c> (không ghi đè các ngày HR đã chỉnh tay).
    /// </summary>
    Task<(bool Success, string Message)> SyncYearToDatabaseAsync(
        int year,
        CancellationToken cancellationToken = default);
}
