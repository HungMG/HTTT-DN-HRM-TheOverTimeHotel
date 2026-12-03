using OvertimeHotel.HRM.Core.Constants;

namespace OvertimeHotel.HRM.Core.Policies;

/// <summary>Loại xung đột phát hiện được khi xếp một ca mới cho nhân viên.</summary>
public enum ShiftConflictKind
{
    /// <summary>Không có xung đột — được phép xếp ca.</summary>
    None = 0,

    /// <summary>Ca mới chồng giờ lên một ca đã xếp trong cùng ngày (hoặc kéo sang ngày kề).</summary>
    Overlap = 1,

    /// <summary>Khoảng nghỉ giữa ca trước và ca sau ngắn hơn mức tối thiểu luật định.</summary>
    InsufficientRest = 2,

    /// <summary>
    /// Chế độ làm việc của chức danh không khớp loại ca — người hành chính bị xếp
    /// vào ca xoay, hoặc người trực ca bị xếp vào khung giờ văn phòng.
    /// </summary>
    WorkModeMismatch = 3,

    /// <summary>
    /// Số giờ tăng ca (OT) vượt quá trần quy định của Bộ luật Lao động 2019 (tối đa 4h/ngày, tổng ca > 12h/ngày, 40h/tháng hoặc 200h/năm).
    /// </summary>
    InvalidOvertimeHours = 4,

    /// <summary>
    /// Nhân viên đã có đơn nghỉ phép được duyệt trùng ngày làm việc dự kiến.
    /// </summary>
    ApprovedLeaveConflict = 5,

    /// <summary>
    /// Số ngày làm việc trong cùng tuần lịch (Thứ 2 – Chủ Nhật) vượt quá mức tối đa 6 ngày/tuần theo Điều 111 BLLĐ 2019.
    /// </summary>
    MaxWeeklyWorkDaysExceeded = 6,

    /// <summary>
    /// Vi phạm quy định riêng của Ca Hành chính (chỉ HR/Admin được thao tác; chỉ làm Thứ 2 – Thứ 7, nghỉ Chủ Nhật & Lễ/Nghỉ bù; không đổi ca).
    /// </summary>
    OfficeShiftRestricted = 7
}

/// <summary>
/// Kết quả đối chiếu một ca dự kiến xếp với các ca đã có của cùng nhân viên.
/// </summary>
/// <param name="Kind">Loại xung đột.</param>
/// <param name="KetThucCaTruoc">Giờ kết thúc của ca đứng trước (chỉ có khi xung đột là nghỉ không đủ).</param>
/// <param name="BatDauCaSau">Giờ bắt đầu của ca đứng sau (chỉ có khi xung đột là nghỉ không đủ).</param>
/// <param name="GioNghi">Số giờ nghỉ thực tế giữa hai ca.</param>
/// <param name="ThongDiep">Câu thông báo tiếng Việt sẵn dùng cho giao diện.</param>
public record ShiftConflict(
    ShiftConflictKind Kind,
    DateTimeOffset? KetThucCaTruoc,
    DateTimeOffset? BatDauCaSau,
    double GioNghi,
    string? ThongDiep)
{
    public bool HasConflict => Kind != ShiftConflictKind.None;

    public static readonly ShiftConflict None = new(ShiftConflictKind.None, null, null, 0, null);
}

/// <summary>
/// Luật xếp ca dùng chung cho Web Admin, Mobile và tầng kiểm tra dữ liệu.
///
/// <para>
/// Hai ràng buộc ở đây đến thẳng từ PRD mục 3.2 và 3.3. Chúng được viết thành hàm thuần
/// (không truy vấn CSDL) để mọi nơi gọi cùng một đoạn logic: <c>PhanCaController</c> khi
/// phân ca tay, xếp ca nhanh cả tuần, kéo thả trên lưới ma trận, và sau này là luồng đổi
/// ca 3.4. Trước đây mỗi action tự viết một phép kiểm tra riêng nên chỉ chặn được ca
/// trùng đúng mã ca, còn ca chồng giờ và ca sát giờ thì lọt.
/// </para>
///
/// <para>
/// <b>Vì sao dùng <see cref="DateTimeOffset"/> chứ không phải <c>DateOnly</c>:</b> ca đêm
/// bắt đầu ngày D và kết thúc ngày D+1. Nếu so theo ngày làm việc thì ca đêm hôm trước và
/// ca sáng hôm sau trông như hai ngày khác nhau, trong khi thực tế nhân viên chỉ được nghỉ
/// vài tiếng. So trên trục thời gian tuyệt đối mới bắt đúng.
/// </para>
/// </summary>
public static class ShiftSchedulingPolicy
{
    /// <summary>
    /// Số giờ nghỉ tối thiểu giữa hai ca liên tiếp — Điều 110 Bộ luật Lao động 2019
    /// (làm việc theo ca liên tục được nghỉ ít nhất 12 giờ; ca đêm được nghỉ ít nhất 8 giờ
    /// trước khi chuyển sang ca mới). Đề tài chọn mức chặt hơn là 8 giờ cho mọi ca để bảo
    /// đảm sức khỏe nhân sự khách sạn vận hành 24/7.
    /// </summary>
    public const double MIN_REST_HOURS = 8d;

    /// <summary>Trích dẫn pháp lý hiển thị kèm thông báo chặn.</summary>
    public const string REST_RULE_CITATION = "Điều 110 Bộ luật Lao động 2019";

    /// <summary>
    /// Giới hạn số giờ làm thêm tối đa trong 01 ngày (Điều 107 Bộ luật Lao động 2019):
    /// không quá 50% số giờ làm việc bình thường trong 1 ngày (tối đa 4.0 giờ đối với ca 8h).
    /// </summary>
    public const double MAX_DAILY_OVERTIME_HOURS = 4.0d;

    /// <summary>
    /// Tổng thời giờ làm việc bình thường và thời giờ làm thêm không quá 12 giờ trong 01 ngày (Điều 107 BLLĐ).
    /// </summary>
    public const double MAX_DAILY_WORK_HOURS = 12.0d;

    /// <summary>
    /// Giới hạn tổng số giờ làm thêm tối đa trong 01 tháng (Điều 107 Bộ luật Lao động 2019): 40 giờ/tháng.
    /// </summary>
    public const decimal MAX_MONTHLY_OVERTIME_HOURS = 40.0m;

    /// <summary>
    /// Giới hạn tổng số giờ làm thêm tối đa trong 01 năm (Điều 107 Bộ luật Lao động 2019): 200 giờ/năm.
    /// </summary>
    public const decimal MAX_YEARLY_OVERTIME_HOURS = 200.0m;

    /// <summary>
    /// Số ngày làm việc tối đa trong 01 tuần lịch Thứ 2 – Chủ Nhật (Điều 111 Bộ luật Lao động 2019:
    /// mỗi tuần người lao động được nghỉ ít nhất 24 giờ liên tục, tức tối đa 6 ngày làm việc/tuần).
    /// </summary>
    public const int MAX_WEEKLY_WORK_DAYS = 6;

    /// <summary>Trích dẫn pháp lý cho quy định nghỉ hàng tuần.</summary>
    public const string WEEKLY_REST_RULE_CITATION = "Điều 111 Bộ luật Lao động 2019";

    /// <summary>
    /// Kiểm tra tính hợp lệ của số giờ tăng ca (OT) trong ngày.
    /// </summary>
    public static ShiftConflict ValidateOvertime(decimal gioTangCa, decimal gioLamChuan = 8.00m)
    {
        if (gioTangCa < 0)
        {
            return new ShiftConflict(
                ShiftConflictKind.InvalidOvertimeHours, null, null, 0,
                "Số giờ tăng ca không được là số âm.");
        }

        if ((double)gioTangCa > MAX_DAILY_OVERTIME_HOURS)
        {
            return new ShiftConflict(
                ShiftConflictKind.InvalidOvertimeHours, null, null, 0,
                $"Số giờ tăng ca ({gioTangCa:N1}h) vượt quá mức tối đa {MAX_DAILY_OVERTIME_HOURS:0.0} giờ/ngày theo Điều 107 Bộ luật Lao động 2019.");
        }

        if ((double)(gioLamChuan + gioTangCa) > MAX_DAILY_WORK_HOURS)
        {
            return new ShiftConflict(
                ShiftConflictKind.InvalidOvertimeHours, null, null, 0,
                $"Tổng thời giờ làm việc ({gioLamChuan + gioTangCa:N1}h) vượt quá mức tối đa {MAX_DAILY_WORK_HOURS:0.0} giờ/ngày theo Điều 107 Bộ luật Lao động 2019.");
        }

        return ShiftConflict.None;
    }

    /// <summary>
    /// Kiểm tra trần tổng số giờ tăng ca theo tháng (40h) và theo năm (200h) theo Điều 107 BLLĐ 2019.
    /// Người gọi phải loại trừ giờ OT của chính ca đang bị thay thế (nếu là sửa ca) khỏi tổng hiện có.
    /// </summary>
    public static ShiftConflict ValidateOvertimeCaps(
        decimal newOtHours,
        decimal existingMonthOtHours,
        decimal existingYearOtHours,
        DateOnly targetDate)
    {
        if (newOtHours <= 0m) return ShiftConflict.None;

        var totalMonth = existingMonthOtHours + newOtHours;
        if (totalMonth > MAX_MONTHLY_OVERTIME_HOURS)
        {
            return new ShiftConflict(
                ShiftConflictKind.InvalidOvertimeHours, null, null, 0,
                $"Tổng giờ tăng ca tháng {targetDate.Month:00}/{targetDate.Year} sẽ là {totalMonth:0.#}h, vượt quá trần {MAX_MONTHLY_OVERTIME_HOURS:0} giờ/tháng theo Điều 107 Bộ luật Lao động 2019.");
        }

        var totalYear = existingYearOtHours + newOtHours;
        if (totalYear > MAX_YEARLY_OVERTIME_HOURS)
        {
            return new ShiftConflict(
                ShiftConflictKind.InvalidOvertimeHours, null, null, 0,
                $"Tổng giờ tăng ca năm {targetDate.Year} sẽ là {totalYear:0.#}h, vượt quá trần {MAX_YEARLY_OVERTIME_HOURS:0} giờ/năm theo Điều 107 Bộ luật Lao động 2019.");
        }

        return ShiftConflict.None;
    }

    /// <summary>
    /// Kiểm tra số ngày làm việc trong cùng tuần lịch (Thứ 2 – Chủ Nhật) không vượt quá 6 ngày/tuần
    /// theo Điều 111 BLLĐ 2019 (bảo đảm tối thiểu 1 ngày nghỉ trọn vẹn mỗi tuần).
    /// </summary>
    public static ShiftConflict ValidateWeeklyWorkDays(
        IEnumerable<DateOnly> existingWorkDatesInWeek,
        DateOnly newWorkDate)
    {
        var weekStart = HourlyEventRules.WeekStart(newWorkDate);
        var weekEnd = weekStart.AddDays(6);

        var distinctDays = new HashSet<DateOnly>();
        foreach (var d in existingWorkDatesInWeek)
        {
            if (d >= weekStart && d <= weekEnd)
            {
                distinctDays.Add(d);
            }
        }

        distinctDays.Add(newWorkDate);

        if (distinctDays.Count > MAX_WEEKLY_WORK_DAYS)
        {
            return new ShiftConflict(
                ShiftConflictKind.MaxWeeklyWorkDaysExceeded, null, null, 0,
                $"Nhân viên đã được xếp đủ {MAX_WEEKLY_WORK_DAYS} ngày làm việc trong tuần {weekStart:dd/MM} – {weekEnd:dd/MM}. " +
                $"Theo {WEEKLY_REST_RULE_CITATION}, mỗi nhân viên cần có ít nhất 1 ngày nghỉ/tuần.");
        }

        return ShiftConflict.None;
    }

    /// <summary>
    /// Thời điểm hiện tại theo múi giờ chuẩn Việt Nam (UTC+7), tránh lệ thuộc múi giờ hệ điều hành server.
    /// </summary>
    public static DateTime VietnamNow(DateTimeOffset? now = null)
        => (now ?? DateTimeOffset.UtcNow).ToOffset(VietnamOffset).DateTime;

    /// <summary>
    /// Ngày hiện tại theo múi giờ chuẩn Việt Nam (UTC+7).
    /// </summary>
    public static DateOnly VietnamToday(DateTimeOffset? now = null)
        => DateOnly.FromDateTime(VietnamNow(now));

    /// <summary>Độ lệch cho phép khi so mốc thời gian, tránh sai số dấu phẩy động.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

    /// <summary>Khoảng thời gian của một ca đã có, dùng làm đầu vào cho <see cref="ValidateAssignment"/>.</summary>
    public readonly record struct ShiftWindow(DateTimeOffset BatDau, DateTimeOffset KetThuc);

    /// <summary>Hai ca chồng giờ nhau hay không. Ca chạm mép (kết thúc đúng lúc ca kia bắt đầu) không tính là chồng.</summary>
    public static bool Overlaps(DateTimeOffset batDauA, DateTimeOffset ketThucA, DateTimeOffset batDauB, DateTimeOffset ketThucB)
        => batDauA + Tolerance < ketThucB && ketThucA > batDauB + Tolerance;

    /// <summary>
    /// Đối chiếu một ca dự kiến xếp với toàn bộ ca hiện có của nhân viên.
    /// </summary>
    /// <param name="existingShifts">
    /// Các ca đang có của nhân viên. Khi sửa/đổi ca, người gọi phải loại bỏ chính ca sắp bị
    /// thay thế khỏi danh sách này, nếu không ca mới sẽ "chồng" lên chính nó.
    /// </param>
    /// <param name="newStart">Giờ bắt đầu dự kiến của ca mới.</param>
    /// <param name="newEnd">Giờ kết thúc dự kiến của ca mới.</param>
    public static ShiftConflict ValidateAssignment(
        IEnumerable<ShiftWindow> existingShifts,
        DateTimeOffset newStart,
        DateTimeOffset newEnd)
    {
        if (newEnd <= newStart)
        {
            return new ShiftConflict(
                ShiftConflictKind.Overlap, null, null, 0,
                "Giờ kết thúc ca phải sau giờ bắt đầu.");
        }

        ShiftConflict? restConflict = null;

        foreach (var shift in existingShifts)
        {
            // 1. Chồng giờ — chặn ngay, không cần xét tiếp.
            if (Overlaps(newStart, newEnd, shift.BatDau, shift.KetThuc))
            {
                return new ShiftConflict(
                    ShiftConflictKind.Overlap,
                    shift.BatDau,
                    shift.KetThuc,
                    0,
                    $"Nhân viên đã có ca {Format(shift.BatDau)} – {Format(shift.KetThuc)} trùng giờ với ca đang xếp ({Format(newStart)} – {Format(newEnd)}). " +
                    "Mỗi nhân viên chỉ được xếp một ca tại một thời điểm.");
            }

            // 2. Khoảng nghỉ giữa hai ca — lấy vi phạm nặng nhất (nghỉ ít nhất) để báo.
            double gapHours;
            DateTimeOffset truoc, sau;

            if (shift.KetThuc <= newStart)
            {
                truoc = shift.KetThuc;
                sau = newStart;
                gapHours = (newStart - shift.KetThuc).TotalHours;
            }
            else
            {
                truoc = newEnd;
                sau = shift.BatDau;
                gapHours = (shift.BatDau - newEnd).TotalHours;
            }

            if (gapHours < MIN_REST_HOURS)
            {
                if (restConflict == null || gapHours < restConflict.GioNghi)
                {
                    restConflict = new ShiftConflict(
                        ShiftConflictKind.InsufficientRest,
                        truoc,
                        sau,
                        Math.Round(gapHours, 2),
                        $"Khoảng nghỉ giữa ca kết thúc {Format(truoc)} và ca bắt đầu {Format(sau)} chỉ có " +
                        $"{FormatHours(gapHours)} giờ, thấp hơn mức tối thiểu {MIN_REST_HOURS:0} giờ theo {REST_RULE_CITATION}. " +
                        "Vui lòng dời ca để nhân viên có đủ thời gian nghỉ.");
                }
            }
        }

        return restConflict ?? ShiftConflict.None;
    }

    /// <summary>
    /// Đối chiếu chế độ làm việc của chức danh với loại ca trước khi xếp.
    ///
    /// <para>
    /// <b>Luật:</b> ca <c>HANH_CHINH</c> chỉ xếp được cho người <c>HANH_CHINH</c>,
    /// và ngược lại. Hai khối này không hoán đổi được vì khác nhau ở điều khoản
    /// hợp đồng chứ không phải ở khung giờ.
    /// </para>
    ///
    /// <para>
    /// <b>Vì sao chặn cứng mà không cảnh báo:</b> xếp Tổng Giám Đốc vào ca đêm
    /// không phải "hơi bất thường" — đó là lịch sai, và nếu dữ liệu mẫu trong lúc
    /// demo có cảnh đó thì người xem hiểu ngay là hệ thống không hiểu nghiệp vụ.
    /// Ca xoay 24/7 vốn đã phủ được toàn bộ nhân sự trực ca, nên ngoại lệ không
    /// cần thiết.
    /// </para>
    ///
    /// <para>
    /// Nhận <c>null</c>/rỗng là rơi về <c>XOAY_CA</c> để dữ liệu cũ chưa có cột
    /// vẫn xếp ca được như trước.
    /// </para>
    /// </summary>
    /// <param name="cheDoCuaChucDanh">Chế độ làm việc của người được xếp ca.</param>
    /// <param name="loaiCuaCa">Loại của ca sắp xếp.</param>
    /// <param name="tenChucDanh">Tên chức danh để ghép thông báo; có thể null.</param>
    /// <param name="tenCa">Tên ca để ghép thông báo; có thể null.</param>
    public static ShiftConflict ValidateWorkMode(
        string? cheDoCuaChucDanh,
        string? loaiCuaCa,
        string? tenChucDanh,
        string? tenCa)
    {
        var cheDo = string.IsNullOrWhiteSpace(cheDoCuaChucDanh)
            ? ShiftWorkModes.XOAY_CA
            : cheDoCuaChucDanh.Trim();
        var loai = string.IsNullOrWhiteSpace(loaiCuaCa)
            ? ShiftWorkModes.XOAY_CA
            : loaiCuaCa.Trim();

        if (string.Equals(cheDo, loai, StringComparison.OrdinalIgnoreCase))
        {
            return ShiftConflict.None;
        }

        var nguoi = string.IsNullOrWhiteSpace(tenChucDanh) ? "Nhân sự này" : $"“{tenChucDanh.Trim()}”";
        var ca = string.IsNullOrWhiteSpace(tenCa) ? "ca đang chọn" : $"“{tenCa.Trim()}”";

        // Nêu đúng hướng lệch để người dùng biết sửa bên nào: đổi chức danh, hay
        // đổi ca. Câu chung chung "không khớp" bắt họ tự đoán.
        var huongSua = cheDo == ShiftWorkModes.HANH_CHINH
            ? "Chọn một ca giờ hành chính, hoặc đổi chế độ làm việc của chức danh nếu thực tế người này trực ca."
            : "Chọn một ca xoay 24/7, hoặc đổi chế độ làm việc của chức danh nếu thực tế người này làm giờ hành chính.";

        return new ShiftConflict(
            ShiftConflictKind.WorkModeMismatch,
            null,
            null,
            0,
            $"{nguoi} làm {ShiftWorkModes.ToDisplayName(cheDo).ToLowerInvariant()} nên không xếp được vào {ca} " +
            $"({ShiftWorkModes.ToDisplayName(loai).ToLowerInvariant()}). {huongSua}");
    }

    /// <summary>
    /// Kiểm tra thẩm quyền thao tác với Ca Hành chính: chỉ HR &amp; Admin được xếp/sửa/xóa Ca Hành chính.
    /// Quản lý bộ phận vận hành chỉ điều phối nhóm trực 3 ca xoay 24/7.
    /// </summary>
    public static ShiftConflict ValidateOfficeShiftPermission(string? loaiCuaCa, bool isManagerRole)
    {
        if (isManagerRole && string.Equals(loaiCuaCa?.Trim(), ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase))
        {
            return new ShiftConflict(
                ShiftConflictKind.OfficeShiftRestricted,
                null,
                null,
                0,
                "Ca Hành chính chỉ thuộc thẩm quyền điều phối của Phòng Nhân sự (HR) và Quản trị viên (Admin). Quản lý bộ phận chỉ được xếp lịch cho nhóm trực 3 ca xoay 24/7.");
        }

        return ShiftConflict.None;
    }

    /// <summary>
    /// Kiểm tra ngày hợp lệ của Ca Hành chính (Thứ 2 – Thứ 7, nghỉ cố định Chủ Nhật và ngày Lễ/Nghỉ bù Hành chính).
    /// </summary>
    public static ShiftConflict ValidateOfficeShiftDay(string? loaiCuaCa, DateOnly workDate, string? holidayName = null)
    {
        if (!string.Equals(loaiCuaCa?.Trim(), ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase))
        {
            return ShiftConflict.None;
        }

        if (workDate.DayOfWeek == DayOfWeek.Sunday)
        {
            return new ShiftConflict(
                ShiftConflictKind.OfficeShiftRestricted,
                null,
                null,
                0,
                $"Khối Hành chính làm việc từ Thứ 2 đến Thứ 7 và nghỉ cố định Chủ Nhật (Điều 111 BLLĐ 2019). Không được xếp Ca Hành chính vào Chủ Nhật ({workDate:dd/MM/yyyy}).");
        }

        if (!string.IsNullOrWhiteSpace(holidayName))
        {
            return new ShiftConflict(
                ShiftConflictKind.OfficeShiftRestricted,
                null,
                null,
                0,
                $"Ngày {workDate:dd/MM/yyyy} là ngày nghỉ lễ / nghỉ bù khối Hành chính ({holidayName.Trim()}). Không xếp Ca Hành chính vào ngày nghỉ lễ.");
        }

        return ShiftConflict.None;
    }

    /// <summary>
    /// Chặn đổi ca đối với Ca Hành chính vì khối Hành chính chỉ có 1 khung giờ cố định (Thứ 2 – Thứ 7).
    /// </summary>
    public static ShiftConflict ValidateOfficeShiftSwap(string? loaiCaA, string? loaiCaB)
    {
        if (string.Equals(loaiCaA?.Trim(), ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(loaiCaB?.Trim(), ShiftWorkModes.HANH_CHINH, StringComparison.OrdinalIgnoreCase))
        {
            return new ShiftConflict(
                ShiftConflictKind.OfficeShiftRestricted,
                null,
                null,
                0,
                "Không áp dụng đổi ca đối với Ca Hành chính (khung giờ cố định Thứ 2 – Thứ 7). Chức năng đổi ca chỉ dành cho nhân sự trực 3 ca xoay 24/7.");
        }

        return ShiftConflict.None;
    }

    /// <summary>
    /// Múi giờ chuẩn của khách sạn The OverTime Hotel (Việt Nam UTC+7).
    /// </summary>
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    /// <summary>Giờ mở cổng phân ca định kỳ cho Quản lý: <b>00:00 Thứ Năm</b> (giờ VN).</summary>
    public static readonly TimeOnly ManagerWindowOpenTime = new(0, 0);

    /// <summary>
    /// Giờ đóng cổng phân ca định kỳ cho Quản lý: <b>15:00 Thứ Bảy</b> (giờ VN).
    /// Sau mốc này HR/Admin có 2 giờ "vùng đệm" (15:00 – 17:00 Thứ Bảy, ngay trong giờ Hành chính T2–T7 của HR)
    /// để rà soát định biên/sự kiện và điều chỉnh trước khi công bố lịch tuần lúc 17:00 Thứ Bảy.
    /// </summary>
    public static readonly TimeOnly ManagerWindowCloseTime = new(15, 0);

    /// <summary>
    /// Giờ công bố lịch tuần định kỳ: <b>17:00 Thứ Bảy</b> (giờ VN) — cuối giờ làm việc Hành chính Thứ Bảy của HR,
    /// bảo đảm HR được nghỉ Chủ Nhật đúng luật và nhân viên 24/7 có trọn Chủ Nhật chuẩn bị lịch tuần mới.
    /// </summary>
    public static readonly TimeOnly WeeklyPublishTime = new(17, 0);

    /// <summary>Tên hiển thị khung cổng phân ca, dùng cho thông báo trên giao diện.</summary>
    public const string ManagerWindowLabel = "Thứ Năm 00:00 – Thứ Bảy 15:00";

    /// <summary>Mô tả khung thời gian đang đóng của cổng, dùng cho thông báo.</summary>
    public const string ManagerWindowClosedPeriod = "Thứ Bảy 15:00 – Thứ Năm 00:00";

    /// <summary>
    /// Kiểm tra xem cổng phân ca định kỳ dành cho Quản lý (Manager) có đang mở hay không.
    /// Theo quy trình vận hành đồng bộ với giờ Hành chính T2–T7 của HR: cổng mở
    /// <b>từ 00:00 Thứ Năm đến 15:00 Thứ Bảy</b> hàng tuần (giờ Việt Nam) cho tuần tiếp theo.
    /// Sau 15:00 Thứ Bảy cổng đóng để HR rà soát định biên &amp; công bố lịch lúc 17:00 Thứ Bảy.
    /// Quản trị viên (Admin) và Nhân sự (HR) có toàn quyền điều phối 24/7 mọi lúc.
    /// </summary>
    public static bool IsManagerSchedulingWindowOpen(DateTimeOffset? now = null)
    {
        var vnNow = (now ?? DateTimeOffset.UtcNow).ToOffset(VietnamOffset);
        return vnNow.DayOfWeek switch
        {
            DayOfWeek.Thursday or DayOfWeek.Friday => true,
            DayOfWeek.Saturday => vnNow.TimeOfDay < ManagerWindowCloseTime.ToTimeSpan(),
            _ => false,
        };
    }

    /// <summary>
    /// Mốc công bố lịch tuần định kỳ gần nhất: 17:00 Thứ Bảy (giờ VN).
    /// Dùng để phân biệt công bố định kỳ với công bố bổ sung/ngoài giờ.
    /// </summary>
    public static DateTimeOffset WeeklyPublishAnchor(DateTimeOffset? now = null)
    {
        var vnNow = (now ?? DateTimeOffset.UtcNow).ToOffset(VietnamOffset);
        var daysBack = ((int)vnNow.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
        var saturday = vnNow.Date.AddDays(-daysBack);
        var anchor = new DateTimeOffset(DateOnly.FromDateTime(saturday), WeeklyPublishTime, VietnamOffset);
        if (vnNow.DayOfWeek == DayOfWeek.Saturday && vnNow.TimeOfDay < WeeklyPublishTime.ToTimeSpan())
        {
            anchor = anchor.AddDays(-7);
        }
        return anchor;
    }

    /// <summary>
    /// Thời điểm công bố có thuộc "công bố định kỳ" hay không: công bố vào Thứ Bảy
    /// từ 17:00 trở đi cho tuần kế tiếp (Thứ Hai – Chủ Nhật).
    /// </summary>
    public static bool IsWeeklyPublishSchedule(DateTimeOffset publishedAt, DateOnly weekStart)
    {
        var vn = publishedAt.ToOffset(VietnamOffset);
        return vn.DayOfWeek == DayOfWeek.Saturday
            && vn.TimeOfDay >= WeeklyPublishTime.ToTimeSpan()
            && weekStart == HourlyEventRules.WeekStart(DateOnly.FromDateTime(vn.DateTime)).AddDays(7);
    }

    /// <summary>
    /// Định dạng mốc thời gian theo giờ Việt Nam để thông báo đọc được ngay trên giao diện.
    /// </summary>
    public static string Format(DateTimeOffset value)
        => value.ToOffset(VietnamOffset).ToString("HH:mm dd/MM/yyyy");

    private static string FormatHours(double hours)
        => hours <= 0 ? "0" : hours.ToString("0.#");
}
