using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;

namespace OvertimeHotel.HRM.WebAdmin.Models;

public class PhanCaIndexViewModel
{
    public DateOnly WeekStart { get; set; }
    public DateOnly WeekEnd { get; set; }
    public int? SelectedPhongBanId { get; set; }
    public int? SelectedCaId { get; set; }
    public IReadOnlyList<DuAn> EventDemand { get; set; } = [];
    public CongBoLichTuan? PublishedWeek { get; set; }
    public bool CanPublishWeek { get; set; }
    public bool CanViewEventDemand { get; set; }
    public bool EventDemandUnavailable { get; set; }

    /// <summary>
    /// Bộ phận thực sự đang được lọc trên màn hình. Với Quản lý đây luôn là bộ
    /// phận của chính họ — kể cả khi họ sửa <c>phongBanId</c> trên thanh địa chỉ,
    /// vì phạm vi được quyết định ở server chứ không dựa vào tham số của client.
    /// <c>null</c> nghĩa là đang xem toàn khách sạn (Admin/HR/IT chưa chọn lọc).
    /// </summary>
    public int? PhamViPhongBanId { get; set; }

    /// <summary>Tên bộ phận của phạm vi hiện tại, để hiển thị trên thanh công cụ.</summary>
    public string? TenPhamViPhongBan { get; set; }

    /// <summary>
    /// Phiên đăng nhập bị ép về một bộ phận (Quản lý). Giao diện dùng cờ này để
    /// thay ô chọn bộ phận bằng một nhãn khoá — hiện một dropdown chỉ có một lựa
    /// chọn sẽ khiến người dùng tưởng mình vẫn đổi được phạm vi.
    /// </summary>
    public bool BiGioiHanTheoBoPhan { get; set; }

    // Thông tin hiển thị Cuốn Lịch (Calendar Notebook)
    public int Year { get; set; }
    public int Month { get; set; }
    public DateOnly SelectedDate { get; set; }
    public List<CalendarDaySummary> CalendarDays { get; set; } = new();
    public AgendaDay SelectedAgenda { get; set; } = new();

    public List<PhongBan> DanhSachPhongBan { get; set; } = new();
    public List<CaLamViec> DanhSachCa { get; set; } = new();
    public List<NhanVien> DanhSachNhanVien { get; set; } = new();

    public List<PhanCaMatrixRow> Rows { get; set; } = new();
    public List<PhanCa> DanhSachPhanCa { get; set; } = new();
    public List<PhanCa> AllGridPhanCa { get; set; } = new();
    public List<PhanCa> CaTrucHomNay { get; set; } = new();

    // Thống kê Bento
    public int TongSoCa { get; set; }
    public int SoNhanVienDuocPhan { get; set; }
    public int TongNhanVien { get; set; }

    /// <summary>Tổng giờ làm thêm OT dự kiến được phân công trong tuần đang xem.</summary>
    public decimal TongGioOtTuan { get; set; }

    /// <summary>Số ca trong ngày đang chọn chưa đủ định biên tối thiểu (PRD 3.5).</summary>
    public int TongCaThieuDinhBien { get; set; }
    public int TongViTriThieuDinhBienTuan { get; set; }
    public int TongLuotNguoiThieuDinhBienTuan { get; set; }
    public List<string> DanhSachThieuDinhBienTuan { get; set; } = new();
    public List<string> DanhSachThieuDinhBienPhamViTuan { get; set; } = new();
    public List<EventStaffingGapItem> DanhSachSuKienThieuCaTuan { get; set; } = new();
    public Dictionary<int, List<ShiftSwapDetailItem>> ShiftSwapDetailsByPhanCa { get; set; } = new();
    public Dictionary<int, List<ShiftEventDetailItem>> ShiftEventDetailsByPhanCa { get; set; } = new();

    /// <summary>
    /// Cổng phân ca định kỳ dành cho Quản lý (Manager) đang bị đóng
    /// (Thứ Bảy 15:00 – Thứ Năm 00:00, giờ VN).
    /// Chỉ Quản lý mới bị áp dụng cờ này; Admin và HR luôn là false (toàn quyền 24/7).
    /// </summary>
    public bool IsManagerSchedulingWindowClosed { get; set; }

    /// <summary>Dữ liệu cho popup cấu hình định biên (PRD 3.5).</summary>
    public DinhBienModalViewModel DinhBien { get; set; } = new();

    /// <summary>Cho phép Admin/HR chỉnh sửa lịch ngày lễ &amp; nghỉ bù công ty.</summary>
    public bool CanManageHolidays { get; set; }
}

public class CalendarDaySummary
{
    public DateOnly Date { get; set; }

    /// <summary>
    /// Số lượt phân ca theo từng ca trong ngày, khoá là <c>MaCa</c>.
    ///
    /// <para>
    /// Trước đây là ba thuộc tính cố định <c>Sang</c>/<c>Chieu</c>/<c>Dem</c>.
    /// Cách đó khoá cứng giao diện vào đúng ba ca: khi danh mục có ca thứ tư
    /// (Ca Hành Chính 07:00–17:00), ô lịch tháng không có chỗ hiển thị nó và
    /// số lượt của ca này biến mất khỏi tổng. Dùng từ điển thì thêm/bớt ca
    /// trong danh mục là giao diện tự theo, không phải sửa view.
    /// </para>
    /// </summary>
    public Dictionary<int, int> SoLuotTheoCa { get; set; } = new();

    /// <summary>Tổng lượt phân ca trong ngày, cộng từ mọi ca hiện có.</summary>
    public int Tong => SoLuotTheoCa.Values.Sum();

    public bool IsOtherMonth { get; set; }
    public bool IsToday { get; set; }
    public bool IsWeekend { get; set; }
    public bool IsPast { get; set; }
    public bool IsSelected { get; set; }
    public bool HasContractIssue { get; set; }
    /// <summary>Số lượt phân ca trong ngày thuộc nhân sự đã hết hạn / chưa tới hiệu lực HĐLĐ.</summary>
    public int ExpiredContractCount { get; set; }

    // Lịch Âm Việt Nam (UTC+7) & thông tin ngày lễ / nghỉ bù
    public string LunarShortLabel { get; set; } = string.Empty;
    public string LunarFullLabel { get; set; } = string.Empty;
    public bool IsLunarMonthStart { get; set; }
    public string? HolidayName { get; set; }
    public string? HolidayType { get; set; }
    public string? HolidayScope { get; set; }
    public string? HolidayCalendarSystem { get; set; }
    public string? HolidayNote { get; set; }
    public bool AppliesPayrollHoliday { get; set; }
    public bool IsHoliday => !string.IsNullOrWhiteSpace(HolidayName);
    public bool IsCompensatoryHoliday => HolidayType == HolidayTypes.NGHI_BU_LE;
    public bool IsAdminOnlyHoliday => HolidayScope == HolidayScopes.HANH_CHINH;
}

public class AgendaShiftGroup
{
    public int MaCa { get; set; }
    public string TenCa { get; set; } = string.Empty;
    public string Gio { get; set; } = string.Empty;

    /// <summary>
    /// Loại ca của danh mục — dùng để chọn màu chấm nhận diện thay vì dò chuỗi
    /// tên ca. Trước đây ca thứ tư (Ca Hành Chính) rơi vào nhánh mặc định và bị
    /// tô màu ca đêm.
    /// </summary>
    public string LoaiCa { get; set; } = ShiftWorkModes.XOAY_CA;

    /// <summary>
    /// Sắc thái hiển thị lấy thẳng từ <see cref="CaLamViec.SacThaiCa"/>:
    /// <c>office</c> / <c>night</c> / <c>afternoon</c> / <c>morning</c>.
    ///
    /// <para>
    /// Thay cho thuộc tính <c>BadgeClass</c> cũ, vốn được controller suy ra bằng
    /// cách dò chữ "Sáng"/"Chiều" trong tên ca — cùng một cách đoán sai như các
    /// chỗ khác, và tên ca là dữ liệu người dùng sửa được.
    /// </para>
    /// </summary>
    public string SacThai { get; set; } = "morning";

    public bool QuaDem { get; set; }

    public List<AgendaEmployeeItem> Employees { get; set; } = new();

    /// <summary>
    /// Kết quả đối chiếu định biên tối thiểu theo chức vụ cho ca này (PRD 3.5).
    /// Rỗng nghĩa là ca chưa được khai báo định biên — không kết luận thiếu người.
    /// </summary>
    public List<DinhBienCheckItem> DinhBien { get; set; } = new();

    /// <summary>Ca có ít nhất một chức vụ chưa đủ số người tối thiểu.</summary>
    public bool ThieuDinhBien => DinhBien.Any(d => d.ConThieu > 0);

    /// <summary>Tổng số người còn thiếu trên mọi chức vụ của ca.</summary>
    public int TongConThieu => DinhBien.Sum(d => d.ConThieu);
}

/// <summary>
/// Một dòng đối chiếu định biên: chức vụ này trong ca này cần bao nhiêu người,
/// hiện có bao nhiêu, còn thiếu bao nhiêu.
/// </summary>
public class DinhBienCheckItem
{
    public int MaChucVu { get; set; }
    public string TenChucVu { get; set; } = string.Empty;

    /// <summary>
    /// Bộ phận của dòng định biên; <c>null</c> là mức dùng chung. Cùng một chức danh
    /// trải nhiều bộ phận sinh nhiều mục đối chiếu — "Thiếu định biên: Giám Sát Ca
    /// 0/1 (Bếp)" phải chỉ đúng nơi thiếu, không gộp chung toàn khách sạn.
    /// </summary>
    public int? MaPhongBan { get; set; }

    /// <summary>Tên bộ phận hiển thị; rỗng khi là mức dùng chung.</summary>
    public string TenPhongBan { get; set; } = string.Empty;

    public int SoNguoiToiThieu { get; set; }
    public int SoNguoiHienCo { get; set; }
    public int ConThieu => Math.Max(0, SoNguoiToiThieu - SoNguoiHienCo);

    /// <summary>
    /// Con số này lấy từ bảng đè theo ngày thay vì mức nền chung.
    /// </summary>
    /// <remarks>
    /// Người xếp ca cần phân biệt được "thiếu vì mức chung" với "thiếu vì hôm nay
    /// đặt riêng cao hơn" — sửa nhầm sang mức chung sẽ làm cả tháng bị đổi theo.
    /// </remarks>
    public bool LaMucRiengNgay { get; set; }
}

public class AgendaEmployeeItem
{
    public int MaPhanCa { get; set; }
    public int MaNhanVien { get; set; }
    public string HoTen { get; set; } = string.Empty;
    public string TenChucVu { get; set; } = string.Empty;
    public string TenPhongBan { get; set; } = string.Empty;
    public string AvatarColor { get; set; } = "#1e3a8a";
    public bool HasActiveContract { get; set; } = true;
    public string? DisabledReason { get; set; }
    public decimal GioTangCaDuKien { get; set; }
    public string? GhiChuOt { get; set; }
    public bool CoTangCa => GioTangCaDuKien > 0;

    /// <summary>Đánh dấu ca này thuộc giao dịch đổi ca đã được phê duyệt thành công.</summary>
    public bool DaDoiCa { get; set; }

    /// <summary>Đánh dấu ca này đang có yêu cầu đổi ca chờ phản hồi / chờ duyệt.</summary>
    public bool CoYeuCauDoiCaDangMo { get; set; }

    /// <summary>Tổng số giao dịch đổi ca (đã duyệt / đang chờ) gắn với ca này.</summary>
    public int SoGiaoDichDoiCa { get; set; }

    /// <summary>Chi tiết nhân sự trực thay / nhường ca.</summary>
    public string? ThongTinDoiCa { get; set; }

    /// <summary>Đánh dấu ca này được điều động trực sự kiện khách sạn.</summary>
    public bool CoSuKien { get; set; }

    /// <summary>Số sự kiện gắn với ca trực này.</summary>
    public int SoSuKien { get; set; }

    /// <summary>Tên ngắn hoặc mã sự kiện chính gắn với ca trực.</summary>
    public string? TenSuKienNgan { get; set; }

    /// <summary>Mô tả chi tiết sự kiện &amp; vai trò dùng cho tooltip.</summary>
    public string? ThongTinSuKien { get; set; }
}

public class AgendaDay
{
    public DateOnly Date { get; set; }
    public List<AgendaShiftGroup> Shifts { get; set; } = new();
    public int TongNhanSu => Shifts.Sum(s => s.Employees.Count);
}

public class PhanCaMatrixRow
{
    public int MaNhanVien { get; set; }
    public int MaPhongBan { get; set; }
    public string HoTen { get; set; } = string.Empty;
    public string TenPhongBan { get; set; } = string.Empty;
    public string TenChucVu { get; set; } = string.Empty;
    public string AvatarColor { get; set; } = "#1e3a8a";
    public bool HasActiveContract { get; set; } = true;

    // 7 ngày trong tuần: Thứ 2 -> Chủ nhật
    public List<PhanCaDayCell> Days { get; set; } = new();
}

public class PhanCaDayCell
{
    public DateOnly Date { get; set; }
    public string DayOfWeekName { get; set; } = string.Empty;
    public bool IsToday { get; set; }
    public bool CanAssign { get; set; } = true;
    public string? DisabledReason { get; set; }
    public List<PhanCaItemDto> Shifts { get; set; } = new();
}

public class PhanCaItemDto
{
    public int MaPhanCa { get; set; }
    public int MaCa { get; set; }
    public string TenCa { get; set; } = string.Empty;
    public TimeOnly GioBatDau { get; set; }
    public TimeOnly GioKetThuc { get; set; }
    public bool QuaDem { get; set; }
    /// <summary>Loại ca (XOAY_CA / HANH_CHINH) — quyết định màu thẻ ca trên ma trận tuần.</summary>
    public string LoaiCa { get; set; } = ShiftWorkModes.XOAY_CA;

    /// <summary>
    /// Sắc thái hiển thị (<c>office</c>/<c>night</c>/<c>afternoon</c>/<c>morning</c>)
    /// lấy từ <see cref="CaLamViec.SacThaiCa"/>. Razor dùng nó thay cho việc dò
    /// chữ "Sáng"/"Chiều"/"Đêm" trong tên ca — cách dò đó gán nhầm màu cho mọi
    /// ca không mang ba chữ ấy (Ca Hành Chính).
    /// </summary>
    public string SacThai { get; set; } = "morning";
    public string TrangThai { get; set; } = "DA_PHAN";
    public bool HasAttendance { get; set; }
    public bool IsCheckedIn { get; set; }

    /// <summary>Số giờ làm thêm OT dự kiến theo ca.</summary>
    public decimal GioTangCaDuKien { get; set; }

    /// <summary>Lý do / công việc làm thêm tăng ca.</summary>
    public string? GhiChuOt { get; set; }

    /// <summary>Ca có phân công làm thêm tăng ca.</summary>
    public bool CoTangCa => GioTangCaDuKien > 0;

    /// <summary>Đánh dấu ca này thuộc giao dịch đổi ca đã được phê duyệt thành công.</summary>
    public bool DaDoiCa { get; set; }

    /// <summary>Đánh dấu ca này đang có yêu cầu đổi ca chờ phản hồi / chờ duyệt.</summary>
    public bool CoYeuCauDoiCaDangMo { get; set; }

    /// <summary>Tổng số giao dịch đổi ca (đã duyệt / đang chờ) gắn với ca này.</summary>
    public int SoGiaoDichDoiCa { get; set; }

    /// <summary>Chi tiết nhân sự trực thay / nhường ca.</summary>
    public string? ThongTinDoiCa { get; set; }

    /// <summary>Đánh dấu ca này được điều động trực sự kiện khách sạn.</summary>
    public bool CoSuKien { get; set; }

    /// <summary>Số sự kiện gắn với ca trực này.</summary>
    public int SoSuKien { get; set; }

    /// <summary>Tên ngắn hoặc mã sự kiện chính gắn với ca trực.</summary>
    public string? TenSuKienNgan { get; set; }

    /// <summary>Mô tả chi tiết sự kiện &amp; vai trò dùng cho tooltip.</summary>
    public string? ThongTinSuKien { get; set; }
}

/// <summary>
/// Chi tiết một phân công sự kiện gắn với ca trực trên Ma trận phân ca,
/// cho phép xem nhanh sự kiện, vai trò, khung giờ và mở thẳng hồ sơ sự kiện.
/// </summary>
public class ShiftEventDetailItem
{
    public int MaPhanCong { get; set; }
    public int MaDuAn { get; set; }
    public string MaSuKienCode { get; set; } = string.Empty;
    public string TenDuAn { get; set; } = string.Empty;
    public string LoaiDuAn { get; set; } = string.Empty;
    public string TrangThaiSuKien { get; set; } = string.Empty;
    public string TrangThaiSuKienLabel { get; set; } = string.Empty;
    public string DiaDiem { get; set; } = string.Empty;
    public string VaiTroDuAn { get; set; } = string.Empty;
    public string? NhiemVuCuThe { get; set; }
    public string KhungGioSuKien { get; set; } = string.Empty;
    public string KhungGioThamGia { get; set; } = string.Empty;
    public bool DaKhoa { get; set; }
    public string? LyDoKhoa { get; set; }
    public string ChiTietUrl { get; set; } = string.Empty;
}

/// <summary>
/// Chi tiết một giao dịch đổi ca gắn với một ca trực trên Ma trận phân ca,
/// cho phép người dùng bấm trực tiếp vào icon đổi ca để xem ngay người đã/đang đổi ca.
/// </summary>
public class EventStaffingGapItem
{
    public int MaDuAn { get; set; }
    public string TenDuAn { get; set; } = string.Empty;
    public string NgayGio { get; set; } = string.Empty;
    public int DaPhan { get; set; }
    public int CanThiet { get; set; }
    public string ThongDiep { get; set; } = string.Empty;
}

public class ShiftSwapDetailItem
{
    public int MaYeuCau { get; set; }
    public string TrangThai { get; set; } = string.Empty;
    public int MaNhanVienGui { get; set; }
    public string TenNguoiGui { get; set; } = string.Empty;
    public string ChucVuGui { get; set; } = string.Empty;
    public string CaGuiLabel { get; set; } = string.Empty;
    public int MaNhanVienNhan { get; set; }
    public string TenNguoiNhan { get; set; } = string.Empty;
    public string ChucVuNhan { get; set; } = string.Empty;
    public string CaNhanLabel { get; set; } = string.Empty;
    public string TenDoiTac { get; set; } = string.Empty;
    public string TomTat { get; set; } = string.Empty;
    public string LyDo { get; set; } = string.Empty;
    public string? PhanHoiNguoiNhan { get; set; }
    public string? TenNguoiDuyet { get; set; }
    public string? PhanHoiDuyet { get; set; }
    public string NgayGui { get; set; } = string.Empty;
    public string? NgayDuyet { get; set; }
}

public class CreatePhanCaInputModel
{
    public int MaNhanVien { get; set; }
    public List<int> DanhSachMaNhanVien { get; set; } = new();
    public int MaCa { get; set; }
    public DateOnly NgayLamViec { get; set; }
    public List<DateOnly> DanhSachNgayLamViec { get; set; } = new();
    public string TrangThai { get; set; } = "DA_PHAN";
    public decimal GioTangCaDuKien { get; set; } = 0.00m;
    public string? GhiChuOt { get; set; }
    public string? ReturnUrl { get; set; }
}

public class QuickAssignAjaxModel
{
    public int MaNhanVien { get; set; }
    public string NgayLamViec { get; set; } = string.Empty;
    public int MaCa { get; set; }
    public decimal GioTangCaDuKien { get; set; } = 0.00m;
    public string? GhiChuOt { get; set; }
    public string? ChangeReason { get; set; }
}

public class QuickAssignEventStaffInput
{
    public int MaDuAn { get; set; }
    public int MaNhanVien { get; set; }
    public int? MaPhanCa { get; set; }
    public int? MaCa { get; set; }
    public string VaiTro { get; set; } = string.Empty;
}

/// <summary>
/// Một dòng của lưới định biên trong popup cấu hình: một chức vụ, kèm số người
/// tối thiểu theo từng ca.
///
/// <para>
/// Dùng hai từ điển <c>maCa → số người</c> thay vì ma trận hai chiều vì số ca
/// thay đổi được (danh mục mẫu ca cho phép thêm ca mới), còn Razor chỉ cần tra
/// theo mã ca là đủ. Ca không có mặt trong từ điển nghĩa là ca đó chưa đặt định
/// biên cho chức vụ này.
/// </para>
/// </summary>
public class DinhBienMatrixRow
{
    public int MaChucVu { get; set; }
    public string TenChucVu { get; set; } = string.Empty;

    /// <summary>
    /// Bộ phận của dòng này; <c>null</c> là dòng dùng chung mọi bộ phận. Chức danh
    /// trải nhiều bộ phận (Trưởng Bộ Phận, Giám Sát Ca) sinh ra một dòng cho mỗi bộ
    /// phận, nhờ đó mới đặt được mức riêng cho từng nơi.
    /// </summary>
    public int? MaPhongBan { get; set; }

    public string TenPhongBan { get; set; } = string.Empty;

    /// <summary>Mức nền lấy từ bảng <c>dinh_bien_ca</c>.</summary>
    public Dictionary<int, int> MucNenTheoCa { get; set; } = new();

    /// <summary>Mức riêng của ngày đang xem, lấy từ bảng <c>dinh_bien_ngay</c>.</summary>
    public Dictionary<int, int> MucNgayTheoCa { get; set; } = new();

    /// <summary>Số người hiện có theo ca, để quản lý thấy ngay đang thiếu ở đâu.</summary>
    public Dictionary<int, int> HienCoTheoCa { get; set; } = new();

    /// <summary>Quân số khả dụng đang làm việc và còn hợp đồng hiệu lực tại ngày đang xem.</summary>
    public int QuanSoKhaDung { get; set; }
}

/// <summary>
/// Dữ liệu cho popup "Cấu hình định biên ca" (PRD 3.5).
/// </summary>
public class DinhBienModalViewModel
{
    /// <summary>Ngày đang được xem trên lịch; popup mở ở chế độ riêng ngày này.</summary>
    public DateOnly Ngay { get; set; }

    public List<CaLamViec> DanhSachCa { get; set; } = new();

    /// <summary>
    /// Danh mục bộ phận, để dropdown "Thêm dòng theo bộ phận" có dữ liệu chọn.
    /// </summary>
    public List<PhongBan> DanhSachPhongBan { get; set; } = new();

    public List<DinhBienMatrixRow> Rows { get; set; } = new();

    /// <summary>Tuần đang xem, để sau khi lưu quay lại đúng chỗ.</summary>
    public string ReturnWeek { get; set; } = string.Empty;

    /// <summary>Chỉ người có quyền xếp ca mới thấy nút lưu; còn lại chỉ xem.</summary>
    public bool CoQuyenSua { get; set; }

    /// <summary>Số ô đang bị đè riêng cho ngày này.</summary>
    public int SoOCoDinhBienNgay => Rows.Sum(r => r.MucNgayTheoCa.Count);

    /// <summary>Ngày bắt đầu tuần đang xem (Thứ Hai).</summary>
    public DateOnly WeekStart { get; set; }

    /// <summary>Ngày kết thúc tuần đang xem (Chủ Nhật).</summary>
    public DateOnly WeekEnd { get; set; }

    /// <summary>Danh sách 7 ngày trong tuần để người dùng chọn thiết lập định biên riêng.</summary>
    public List<DinhBienDayOption> WeekDays { get; set; } = new();

    /// <summary>Danh sách sự kiện khách sạn diễn ra trong ngày đang xem để cảnh báo tăng cường định biên.</summary>
    public List<DinhBienDayEventItem> EventsOnSelectedDate { get; set; } = new();

    /// <summary>Tổng số lượt ngày có sự kiện trong tuần đang xem (để gắn báo động ngay cả ở tab Mức chuẩn).</summary>
    public int TongSuKienTrongTuan => WeekDays.Sum(d => d.EventCount);
}

/// <summary>
/// Thông tin tóm tắt sự kiện diễn ra trong ngày để popup Định biên ngày tự động cảnh báo cần tăng cường nhân sự.
/// </summary>
public class DinhBienDayEventItem
{
    public int MaDuAn { get; set; }
    public string TenDuAn { get; set; } = string.Empty;
    public string DiaDiem { get; set; } = string.Empty;
    public string KhungGio { get; set; } = string.Empty;
    public string TrangThai { get; set; } = string.Empty;
    public int SoKhachDuKien { get; set; }
    public int TongNhuCau { get; set; }
    public int DaDieuDong { get; set; }
    public int DieuDongTuCaTruc { get; set; }
    public int ConThieuSuKien => Math.Max(0, TongNhuCau - DaDieuDong);
}

/// <summary>
/// Tuỳ chọn ngày trong tuần làm việc cho modal cấu hình định biên ca.
/// </summary>
public class DinhBienDayOption
{
    public DateOnly Date { get; set; }
    public string DayName { get; set; } = string.Empty; // "Thứ 2", "Thứ 3", ..., "Chủ nhật"
    public string FormattedDate { get; set; } = string.Empty; // "dd/MM"
    public bool IsSelected { get; set; }
    public bool HasCustomQuota { get; set; }
    public int EventCount { get; set; }
}

/// <summary>
/// Payload lưu lưới định biên. <see cref="Ngay"/> rỗng nghĩa là lưu mức nền;
/// có ngày nghĩa là lưu mức riêng cho đúng ngày đó.
/// </summary>
public class DinhBienSaveInput
{
    public List<DinhBienCellInput> Cells { get; set; } = new();
    public string? Ngay { get; set; }
    public string? ReturnWeek { get; set; }
    public string? LyDo { get; set; }
}

public class DinhBienCellInput
{
    public int MaCa { get; set; }
    public int MaChucVu { get; set; }

    /// <summary>
    /// Bộ phận của ô; <c>null</c> là ô dùng chung mọi bộ phận. Phải có trong payload
    /// vì cùng một chức danh trải nhiều bộ phận sinh nhiều ô — thiếu nó thì mọi ô
    /// ghi đè lên nhau ở dòng "dùng chung".
    /// </summary>
    public int? MaPhongBan { get; set; }

    /// <summary>0 nghĩa là xoá dòng (không đặt định biên), không phải ghi số 0.</summary>
    public int SoNguoi { get; set; }
}

