namespace OvertimeHotel.HRM.Core.Constants;

/// <summary>
/// Phân loại ngày lễ trên lịch công ty (lễ chính thức vs nghỉ bù lễ).
/// </summary>
public static class HolidayTypes
{
    public const string LE_CHINH_THUC = "LE_CHINH_THUC";
    public const string NGHI_BU_LE = "NGHI_BU_LE";

    public static bool IsValid(string? value) =>
        value is LE_CHINH_THUC or NGHI_BU_LE;

    public static string ToDisplayName(string? value) => value switch
    {
        NGHI_BU_LE => "Nghỉ bù lễ",
        _ => "Lễ chính thức"
    };
}

/// <summary>
/// Phạm vi áp dụng của ngày lễ / ngày nghỉ bù:
/// <list type="bullet">
///   <item><see cref="TOAN_CONG_TY"/>: Áp dụng cho toàn khách sạn (cả khối Hành chính lẫn khối đi ca 24/7).</item>
///   <item><see cref="HANH_CHINH"/>: Chỉ áp dụng cho khối Hành chính (<see cref="ShiftWorkModes.HANH_CHINH"/>);
///   khối đi ca xoay 24/7 không áp dụng ngày nghỉ bù cuối tuần của khối Hành chính.</item>
/// </list>
/// </summary>
public static class HolidayScopes
{
    public const string TOAN_CONG_TY = "TOAN_CONG_TY";
    public const string HANH_CHINH = "HANH_CHINH";

    public static bool IsValid(string? value) =>
        value is TOAN_CONG_TY or HANH_CHINH;

    public static string ToDisplayName(string? value) => value switch
    {
        HANH_CHINH => "Khối Hành chính",
        _ => "Toàn khách sạn"
    };

    /// <summary>
    /// Kiểm tra một chế độ ca làm việc có chịu hiệu lực của phạm vi ngày lễ hay không.
    /// </summary>
    public static bool AppliesToWorkMode(string? scope, string? workMode)
    {
        if (string.Equals(scope, HANH_CHINH, StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(workMode, ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }
}

/// <summary>
/// Hệ lịch nguồn gốc của ngày lễ (Dương lịch, Âm lịch, hoặc Nghỉ bù).
/// </summary>
public static class HolidayCalendarSystems
{
    public const string DUONG_LICH = "DUONG_LICH";
    public const string AM_LICH = "AM_LICH";
    public const string NGHI_BU = "NGHI_BU";

    public static bool IsValid(string? value) =>
        value is DUONG_LICH or AM_LICH or NGHI_BU;

    public static string ToDisplayName(string? value) => value switch
    {
        AM_LICH => "Âm lịch",
        NGHI_BU => "Nghỉ bù",
        _ => "Dương lịch"
    };
}
