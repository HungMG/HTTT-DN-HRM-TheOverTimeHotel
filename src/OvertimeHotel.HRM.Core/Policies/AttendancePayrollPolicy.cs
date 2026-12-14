using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;

namespace OvertimeHotel.HRM.Core.Policies;

/// <summary>
/// Nguồn luật thống nhất giữa Giải trình chấm công, Phân ca và Tính lương.
/// Đảm bảo quy tắc phân loại ca hợp lệ, ca thiếu check-in/out, ca bỏ ca không phép
/// và đồng bộ trạng thái phân ca không bị lệch giữa các màn hình.
/// </summary>
public static class AttendancePayrollPolicy
{
    public const string SHIFT_ASSIGNED = "DA_PHAN";
    public const string SHIFT_COMPLETED = "HOAN_THANH";
    public const string SHIFT_ABSENT = "VANG_MAT";
    public const string SHIFT_CANCELLED = "DA_HUY";

    public const string EXPLANATION_PENDING_MANAGER = "CHO_QUAN_LY";
    public const string EXPLANATION_PENDING_HR = "CHO_HR";

    /// <summary>
    /// Ca có đủ cặp giờ vào/ra hợp lệ (giờ ra sau giờ vào) và trạng thái chấm công hợp lệ để tính ngày công.
    /// </summary>
    public static bool HasCompleteValidPunch(ChamCong? chamCong) =>
        chamCong is { GioCheckIn: not null, GioCheckOut: not null } &&
        chamCong.GioCheckOut.Value > chamCong.GioCheckIn.Value &&
        chamCong.TrangThai is AttendanceCalculator.STATUS_DUNG_GIO
            or AttendanceCalculator.STATUS_DI_TRE
            or AttendanceCalculator.STATUS_VE_SOM
            or AttendanceCalculator.STATUS_TRE_VA_SOM;

    /// <summary>
    /// Ca hoàn toàn chưa có dữ liệu quẹt thẻ vào lẫn ra.
    /// </summary>
    public static bool HasNoPunch(ChamCong? chamCong) =>
        chamCong == null || (!chamCong.GioCheckIn.HasValue && !chamCong.GioCheckOut.HasValue);

    /// <summary>
    /// Ca chấm công dở dang: chỉ có check-in hoặc chỉ có check-out (thiếu mốc còn lại),
    /// hoặc có đủ 2 mốc nhưng dữ liệu bị ngược giờ (ra <= vào).
    /// </summary>
    public static bool HasPartialOrInvalidPunch(ChamCong? chamCong)
    {
        if (HasNoPunch(chamCong))
        {
            return false;
        }

        if (chamCong!.GioCheckIn.HasValue != chamCong.GioCheckOut.HasValue)
        {
            return true;
        }

        return chamCong.GioCheckIn.HasValue &&
               chamCong.GioCheckOut.HasValue &&
               chamCong.GioCheckOut.Value <= chamCong.GioCheckIn.Value;
    }

    /// <summary>
    /// Xác định ca trực đã kết thúc hay chưa tính tại thời điểm đối soát.
    /// </summary>
    public static bool IsShiftEnded(PhanCa shift, DateOnly periodEnd, DateTimeOffset nowUtc, DateOnly today) =>
        shift.KetThucDuKien <= nowUtc ||
        shift.NgayLamViec < today ||
        (periodEnd < today && shift.NgayLamViec <= periodEnd);

    /// <summary>
    /// Quy tắc thống nhất xác định ca bỏ làm không phép (vừa không tính ngày công, vừa ghi phạt bỏ ca, vừa mất thưởng chuyên cần):
    /// chỉ áp dụng khi không có đơn nghỉ phép duyệt, không có cặp chấm công hợp lệ, và ca thuộc diện vắng mặt hoặc đã hết giờ mà không có lượt quẹt nào.
    /// Ca chỉ mới check-in (thiếu check-out) KHÔNG bị coi là bỏ ca.
    /// </summary>
    public static bool IsUnexcusedAbsence(
        PhanCa shift,
        bool hasApprovedLeave,
        DateOnly periodEnd,
        DateTimeOffset nowUtc,
        DateOnly today)
    {
        if (hasApprovedLeave || shift.TrangThai == SHIFT_CANCELLED)
        {
            return false;
        }

        var cc = shift.ChamCong;

        // Phòng thủ tầng 2: ca đã có cặp chấm công hợp lệ thì không bao giờ bị phạt bỏ ca,
        // kể cả dữ liệu lịch sử từng bị đánh dấu VANG_MAT trước khi sửa lỗi đồng bộ.
        if (HasCompleteValidPunch(cc))
        {
            return false;
        }

        var noPunch = HasNoPunch(cc);
        var shiftEnded = IsShiftEnded(shift, periodEnd, nowUtc, today);
        var unattendedScheduled = shiftEnded && shift.TrangThai == SHIFT_ASSIGNED && noPunch;

        return shift.TrangThai == SHIFT_ABSENT ||
               cc?.TrangThai == AttendanceCalculator.STATUS_VANG ||
               unattendedScheduled;
    }

    /// <summary>
    /// Ca đã kết thúc nhưng thiếu check-in hoặc check-out (hoặc giờ ra <= giờ vào) và không có đơn nghỉ phép duyệt.
    /// Quy tắc thống nhất: không tính ngày công, không phạt bỏ ca 200.000đ, nhưng mất thưởng chuyên cần vì chấm công chưa trọn vẹn.
    /// </summary>
    public static bool IsIncompleteEndedShift(
        PhanCa shift,
        bool hasApprovedLeave,
        DateOnly periodEnd,
        DateTimeOffset nowUtc,
        DateOnly today)
    {
        if (hasApprovedLeave || shift.TrangThai == SHIFT_CANCELLED)
        {
            return false;
        }

        if (!IsShiftEnded(shift, periodEnd, nowUtc, today))
        {
            return false;
        }

        if (IsUnexcusedAbsence(shift, hasApprovedLeave, periodEnd, nowUtc, today))
        {
            return false;
        }

        return HasPartialOrInvalidPunch(shift.ChamCong);
    }

    /// <summary>
    /// Kiểm tra tính hợp lệ của cặp giờ vào/ra sau khi gộp mốc đề xuất từ giải trình với bản ghi chấm công hiện có.
    /// Ngăn việc chỉ sửa 1 mốc khiến giờ ra đứng trước hoặc trùng giờ vào.
    /// </summary>
    public static (bool IsValid, string? ErrorMessage) ValidateProposedPunchPair(
        DateTimeOffset? proposedCheckIn,
        DateTimeOffset? proposedCheckOut,
        DateTimeOffset? existingCheckIn,
        DateTimeOffset? existingCheckOut)
    {
        var effectiveIn = proposedCheckIn ?? existingCheckIn;
        var effectiveOut = proposedCheckOut ?? existingCheckOut;

        if (effectiveIn.HasValue && effectiveOut.HasValue && effectiveOut.Value <= effectiveIn.Value)
        {
            return (false, "Giờ ra sau điều chỉnh phải sau giờ vào. Vui lòng kiểm tra lại ngày và giờ của ca trực.");
        }

        return (true, null);
    }

    /// <summary>
    /// Trạng thái phân ca mục tiêu sau khi HR phê duyệt giải trình chấm công.
    /// - Có đủ giờ vào/ra hợp lệ -> HOAN_THANH.
    /// - Mới bổ sung 1 mốc trên ca đang VANG_MAT -> trả về DA_PHAN để không còn bị đánh dấu vắng mặt.
    /// - Các trường hợp khác giữ nguyên trạng thái hiện tại.
    /// </summary>
    public static string ResolveShiftStatusAfterExplanation(
        string currentShiftStatus,
        DateTimeOffset? finalCheckIn,
        DateTimeOffset? finalCheckOut)
    {
        if (finalCheckIn.HasValue && finalCheckOut.HasValue && finalCheckOut.Value > finalCheckIn.Value)
        {
            return SHIFT_COMPLETED;
        }

        if (currentShiftStatus == SHIFT_ABSENT && (finalCheckIn.HasValue || finalCheckOut.HasValue))
        {
            return SHIFT_ASSIGNED;
        }

        return currentShiftStatus;
    }

    /// <summary>
    /// Kỳ lương đang chờ Ban Giám Đốc duyệt (đã gửi duyệt, chưa duyệt và không bị từ chối).
    /// Trong giai đoạn này tạm khóa phê duyệt giải trình để bảng công không bị lệch với bảng lương đang trình ký.
    /// </summary>
    public static bool IsPeriodPendingApproval(KyLuong period) =>
        period.TrangThai is not (SalaryConstants.PERIOD_LOCKED or "DA_THANH_TOAN") &&
        !period.NgayDuyet.HasValue &&
        period.TrangThai != "DA_DUYET" &&
        period.NgayGuiDuyet.HasValue &&
        string.IsNullOrEmpty(period.LyDoTuChoi);

    /// <summary>
    /// Kỳ lương đã chốt số liệu không còn được phép tính lại phiếu lương nháp (đã Ban Giám Đốc duyệt, đã khóa sổ hoặc đã thanh toán).
    /// Mọi giải trình được duyệt cho ca thuộc kỳ này sẽ tự động kết chuyển sang nhánh truy lĩnh ở kỳ mở kế tiếp.
    /// </summary>
    public static bool IsPeriodFinalizedForAttendance(KyLuong period) =>
        period.TrangThai is SalaryConstants.PERIOD_LOCKED or "DA_THANH_TOAN" or "DA_DUYET" ||
        period.NgayDuyet.HasValue;
}
