using OvertimeHotel.HRM.Core.Constants;

namespace OvertimeHotel.HRM.Core.Policies;

/// <summary>Loại vi phạm khi thiết lập hoặc đối chiếu định biên ca / định biên ngày.</summary>
public enum StaffingNormViolationKind
{
    None = 0,
    PastDate = 1,
    InvalidQuantity = 2,
    AdminPositionNotAllowed = 3,
    ExceedsAvailableHeadcount = 4,
    DailyTotalExceedsHeadcount = 5
}

/// <summary>Kết quả kiểm tra hợp lệ của một thao tác thiết lập định biên.</summary>
public readonly record struct StaffingNormValidation(
    StaffingNormViolationKind Kind,
    string? Message)
{
    public bool IsValid => Kind == StaffingNormViolationKind.None;

    public static readonly StaffingNormValidation Valid = new(StaffingNormViolationKind.None, null);

    public static StaffingNormValidation Invalid(StaffingNormViolationKind kind, string message) =>
        new(kind, message);
}

/// <summary>
/// Nguồn luật duy nhất (Single Source of Truth) cho định biên ca nền (<c>dinh_bien_ca</c>)
/// và định biên riêng theo ngày (<c>dinh_bien_ngay</c>) — PRD 3.5.
/// </summary>
public static class StaffingNormPolicy
{
    /// <summary>Trần trên hợp lý cho một ô định biên (Ca × Chức vụ × Bộ phận).</summary>
    public const int MAX_STAFF_PER_CELL = 99;

    /// <summary>
    /// Chặn thiết lập hoặc sửa đổi định biên riêng cho ngày trong quá khứ
    /// để bảo toàn lịch sử đối soát vận hành và sự kiện.
    /// </summary>
    public static StaffingNormValidation ValidateDate(DateOnly? ngayApDung, DateOnly today)
    {
        if (ngayApDung.HasValue && ngayApDung.Value < today)
        {
            return StaffingNormValidation.Invalid(
                StaffingNormViolationKind.PastDate,
                $"Không thể thiết lập hoặc sửa định biên riêng cho ngày quá khứ ({ngayApDung.Value:dd/MM/yyyy}).");
        }

        return StaffingNormValidation.Valid;
    }

    /// <summary>
    /// Kiểm tra số lượng nhân sự tối thiểu của một ô: không âm và không vượt trần hợp lý.
    /// Số 0 được hiểu là xóa định biên / quay về mức nền.
    /// </summary>
    public static StaffingNormValidation ValidateCellValue(int soNguoi)
    {
        if (soNguoi < 0)
        {
            return StaffingNormValidation.Invalid(
                StaffingNormViolationKind.InvalidQuantity,
                "Số nhân sự tối thiểu trong định biên không được là số âm.");
        }

        if (soNguoi > MAX_STAFF_PER_CELL)
        {
            return StaffingNormValidation.Invalid(
                StaffingNormViolationKind.InvalidQuantity,
                $"Số nhân sự tối thiểu ({soNguoi}) vượt quá giới hạn tối đa {MAX_STAFF_PER_CELL} người/ô.");
        }

        return StaffingNormValidation.Valid;
    }

    /// <summary>
    /// Định biên 3 ca xoay 24/7 chỉ áp dụng cho chức danh làm việc theo chế độ <c>XOAY_CA</c>.
    /// Chức danh <c>HANH_CHINH</c> không trực ca xoay nên không được đặt định biên ca.
    /// </summary>
    public static StaffingNormValidation ValidatePositionWorkMode(string? cheDoLamViec, string? tenChucVu)
    {
        var normalized = string.IsNullOrWhiteSpace(cheDoLamViec)
            ? ShiftWorkModes.XOAY_CA
            : cheDoLamViec.Trim();

        if (string.Equals(normalized, ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase))
        {
            var label = string.IsNullOrWhiteSpace(tenChucVu) ? "Chức vụ này" : $"Chức vụ “{tenChucVu.Trim()}”";
            return StaffingNormValidation.Invalid(
                StaffingNormViolationKind.AdminPositionNotAllowed,
                $"{label} thuộc khối Giờ hành chính nên không áp dụng định biên 3 ca xoay 24/7.");
        }

        return StaffingNormValidation.Valid;
    }

    /// <summary>
    /// Kiểm tra tính khả thi so với quân số thực tế đang làm việc:
    /// <list type="bullet">
    /// <item>Định biên 1 ca không thể lớn hơn tổng quân số khả dụng của chức vụ/bộ phận đó.</item>
    /// <item>Tổng định biên các ca trong cùng 1 ngày không thể lớn hơn tổng quân số khả dụng
    /// (vì mỗi nhân viên chỉ làm tối đa 1 ca/ngày theo quy định nghỉ 8 giờ — Điều 110 BLLĐ 2019).</item>
    /// </list>
    /// </summary>
    public static StaffingNormValidation ValidateFeasibility(
        int maxSingleShiftQuota,
        int dailyTotalQuota,
        int availableHeadcount,
        string? tenChucVu,
        string? tenPhongBan)
    {
        if (maxSingleShiftQuota <= 0 && dailyTotalQuota <= 0)
        {
            return StaffingNormValidation.Valid;
        }

        var posLabel = string.IsNullOrWhiteSpace(tenChucVu) ? "vị trí này" : $"“{tenChucVu.Trim()}”";
        var deptSuffix = string.IsNullOrWhiteSpace(tenPhongBan) ? string.Empty : $" ({tenPhongBan.Trim()})";

        if (maxSingleShiftQuota > availableHeadcount)
        {
            return StaffingNormValidation.Invalid(
                StaffingNormViolationKind.ExceedsAvailableHeadcount,
                $"Định biên {maxSingleShiftQuota} người/ca cho {posLabel}{deptSuffix} vượt quá quân số khả dụng hiện có ({availableHeadcount} nhân sự đang làm việc).");
        }

        if (dailyTotalQuota > availableHeadcount)
        {
            return StaffingNormValidation.Invalid(
                StaffingNormViolationKind.DailyTotalExceedsHeadcount,
                $"Tổng định biên cả ngày ({dailyTotalQuota} người trên các ca) cho {posLabel}{deptSuffix} vượt quá quân số khả dụng ({availableHeadcount} nhân sự). Do quy định nghỉ tối thiểu 8 giờ giữa 2 ca, mỗi nhân sự chỉ đảm nhận tối đa 1 ca/ngày.");
        }

        return StaffingNormValidation.Valid;
    }

    /// <summary>
    /// Giải quyết mức định biên hiệu lực theo thứ tự ưu tiên chuẩn:
    /// 1. Định biên riêng ngày theo bộ phận → 2. Định biên nền theo bộ phận →
    /// 3. Định biên riêng ngày dùng chung → 4. Định biên nền dùng chung → 0.
    /// </summary>
    public static (int Quota, bool IsDayOverride) ResolveEffectiveQuota(
        int? dayDeptQuota,
        int? baseDeptQuota,
        int? dayGlobalQuota,
        int? baseGlobalQuota)
    {
        if (dayDeptQuota is > 0) return (dayDeptQuota.Value, true);
        if (baseDeptQuota is > 0) return (baseDeptQuota.Value, false);
        if (dayGlobalQuota is > 0) return (dayGlobalQuota.Value, true);
        if (baseGlobalQuota is > 0) return (baseGlobalQuota.Value, false);
        return (0, false);
    }

    /// <summary>
    /// Tạo câu cảnh báo rõ ràng khi số nhân sự đã phân ca thấp hơn định biên hiệu lực.
    /// Trả về <c>null</c> nếu đã đủ định biên hoặc ô chưa thiết lập định biên.
    /// </summary>
    public static string? BuildShortageWarning(
        int scheduledCount,
        int requiredQuota,
        bool isDayOverride,
        string tenCa,
        string tenChucVu,
        DateOnly ngay)
    {
        if (requiredQuota <= 0 || scheduledCount >= requiredQuota)
        {
            return null;
        }

        var missing = requiredQuota - scheduledCount;
        var normType = isDayOverride ? "định biên ngày" : "định biên chung";
        return $"{tenCa} ngày {ngay:dd/MM/yyyy} vị trí {tenChucVu} đang có {scheduledCount}/{requiredQuota} người (còn thiếu {missing} người so với {normType}).";
    }

    /// <summary>
    /// Kiểm tra mức độ xếp ca / phân công nhân sự cho một sự kiện trước khi công bố lịch tuần.
    /// Trả về thông điệp lỗi nếu sự kiện chưa có phân công nào hoặc chưa đạt đủ nhu cầu nhân sự;
    /// trả về <c>null</c> nếu đã xếp đủ.
    /// </summary>
    public static string? BuildEventStaffingGap(
        string tenDuAn,
        DateTimeOffset startVn,
        int assignedCount,
        int requiredCount)
    {
        var eventName = string.IsNullOrWhiteSpace(tenDuAn) ? "Sự kiện" : tenDuAn.Trim();
        var when = startVn.ToString("dd/MM HH:mm");

        if (requiredCount > 0)
        {
            if (assignedCount <= 0)
            {
                return $"{eventName} ({when}): chưa xếp ca sự kiện nào (0/{requiredCount} người)";
            }

            if (assignedCount < requiredCount)
            {
                return $"{eventName} ({when}): thiếu nhân sự sự kiện ({assignedCount}/{requiredCount} người)";
            }

            return null;
        }

        if (assignedCount <= 0)
        {
            return $"{eventName} ({when}): chưa xếp ca/phân công nhân sự nào cho sự kiện";
        }

        return null;
    }
}
