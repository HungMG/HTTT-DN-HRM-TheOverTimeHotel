using OvertimeHotel.HRM.Core.Constants;

namespace OvertimeHotel.HRM.Core.Utilities;

/// <summary>
/// Ngày Âm lịch Việt Nam (múi giờ UTC+7).
/// </summary>
public readonly record struct VietnamLunarDate(int Day, int Month, int Year, bool IsLeapMonth)
{
    /// <summary>Nhãn ngắn gọn cho ô lịch: mùng 1 hiện "1/T", ngày thường hiện "N/T".</summary>
    public string ToShortLabel() => IsLeapMonth
        ? $"{Day}/{Month}N"
        : $"{Day}/{Month}";

    /// <summary>Nhãn đầy đủ có hậu tố ÂL (vd: "10/3 ÂL" hoặc "1/1 ÂL").</summary>
    public string ToFullLabel() => IsLeapMonth
        ? $"{Day}/{Month} nhuận ÂL"
        : $"{Day}/{Month} ÂL";
}

/// <summary>
/// Ngày lễ tự động sinh theo lịch thực tế Việt Nam (Dương lịch + Âm lịch UTC+7 + Nghỉ bù khối Hành chính).
/// </summary>
public sealed record AutoHolidayEntry(
    DateOnly Date,
    string TenNgayLe,
    string LoaiNgay,
    string PhamViApDung,
    string HeLich,
    bool ApDungHeSoLe,
    string? GhiChu = null);

/// <summary>
/// Bộ chuyển đổi Dương lịch ↔ Âm lịch Việt Nam chuẩn múi giờ UTC+7 (thuật toán thiên văn Hồ Ngọc Đức)
/// và tự động xác định danh mục ngày lễ, Tết, ngày nghỉ bù theo Bộ luật Lao động 2019.
/// Không phụ thuộc <c>ChineseLunisolarCalendar</c> (vốn tính theo UTC+8 Bắc Kinh).
/// </summary>
public static class VietnamLunarCalendar
{
    private const double VietnamTimeZone = 7.0;

    /// <summary>
    /// Quy đổi ngày Dương lịch sang ngày Âm lịch Việt Nam (UTC+7).
    /// </summary>
    public static VietnamLunarDate FromSolar(DateOnly solar)
    {
        var dayNumber = JdFromDate(solar.Day, solar.Month, solar.Year);
        var k = (int)Math.Floor((dayNumber - 2415021.076998695) / 29.530588853);
        var monthStart = GetNewMoonDay(k + 1, VietnamTimeZone);
        if (monthStart > dayNumber)
        {
            monthStart = GetNewMoonDay(k, VietnamTimeZone);
        }

        var a11 = GetLunarMonth11(solar.Year, VietnamTimeZone);
        var b11 = a11;
        int lunarYear;
        if (a11 >= monthStart)
        {
            lunarYear = solar.Year;
            a11 = GetLunarMonth11(solar.Year - 1, VietnamTimeZone);
        }
        else
        {
            lunarYear = solar.Year + 1;
            b11 = GetLunarMonth11(solar.Year + 1, VietnamTimeZone);
        }

        var lunarDay = dayNumber - monthStart + 1;
        var diff = (int)Math.Floor((monthStart - a11) / 29.0);
        var lunarLeap = false;
        var lunarMonth = diff + 11;

        if (b11 - a11 > 365)
        {
            var leapMonthDiff = GetLeapMonthOffset(a11, VietnamTimeZone);
            if (diff >= leapMonthDiff)
            {
                lunarMonth = diff + 10;
                if (diff == leapMonthDiff)
                {
                    lunarLeap = true;
                }
            }
        }

        if (lunarMonth > 12)
        {
            lunarMonth -= 12;
        }

        if (lunarMonth >= 11 && diff < 4)
        {
            lunarYear -= 1;
        }

        return new VietnamLunarDate(lunarDay, lunarMonth, lunarYear, lunarLeap);
    }

    /// <summary>
    /// Tự động sinh đầy đủ danh sách ngày lễ Dương lịch, Âm lịch và ngày nghỉ bù
    /// (khối Hành chính khi lễ trùng Chủ nhật; Thứ 7 vẫn làm việc bình thường) cho một năm Dương lịch bất kỳ.
    /// </summary>
    public static IReadOnlyList<AutoHolidayEntry> GetDefaultHolidaysForYear(int year)
    {
        var entries = new Dictionary<DateOnly, AutoHolidayEntry>();
        var officialDates = new HashSet<DateOnly>();

        void AddOfficial(DateOnly date, string name, string calendarSystem, string? note = null)
        {
            officialDates.Add(date);
            entries[date] = new AutoHolidayEntry(
                date,
                name,
                HolidayTypes.LE_CHINH_THUC,
                HolidayScopes.TOAN_CONG_TY,
                calendarSystem,
                true,
                note);
        }

        // 1. Các ngày lễ Dương lịch cố định (BLLĐ 2019 & Luật sửa đổi, bổ sung BLLĐ 2026)
        AddOfficial(new DateOnly(year, 1, 1), "Tết Dương lịch", HolidayCalendarSystems.DUONG_LICH, "Nghỉ lễ toàn khách sạn (300% khi đi làm).");
        AddOfficial(new DateOnly(year, 4, 30), "Ngày Giải phóng miền Nam (30/4)", HolidayCalendarSystems.DUONG_LICH, "Nghỉ lễ toàn khách sạn (300% khi đi làm).");
        AddOfficial(new DateOnly(year, 5, 1), "Ngày Quốc tế Lao động (1/5)", HolidayCalendarSystems.DUONG_LICH, "Nghỉ lễ toàn khách sạn (300% khi đi làm).");
        if (year >= 2027)
        {
            AddOfficial(new DateOnly(year, 7, 27), "Ngày Tổ quốc tri ân - Thương binh, Liệt sĩ (27/7)", HolidayCalendarSystems.DUONG_LICH, "Ngày nghỉ lễ hưởng nguyên lương theo Luật sửa đổi BLLĐ 2026 (áp dụng từ 2027).");
        }
        AddOfficial(new DateOnly(year, 9, 2), "Ngày Quốc khánh (2/9)", HolidayCalendarSystems.DUONG_LICH, "Nghỉ lễ toàn khách sạn (300% khi đi làm).");
        AddOfficial(new DateOnly(year, 9, 3), "Nghỉ lễ Quốc khánh (ngày liền kề)", HolidayCalendarSystems.DUONG_LICH, "Ngày liền kề Quốc khánh theo BLLĐ (HR có thể đổi sang 01/09 tùy năm).");
        if (year >= 2026)
        {
            AddOfficial(new DateOnly(year, 11, 24), "Ngày Văn hóa Việt Nam (24/11)", HolidayCalendarSystems.DUONG_LICH, "Ngày nghỉ lễ hưởng nguyên lương theo NQ 28/2026/QH16 & Luật sửa đổi BLLĐ 2026 (áp dụng từ 2026).");
        }

        // 2. Các ngày lễ Âm lịch trong năm Dương lịch (quét từng ngày để bắt chính xác cả tháng Chạp thiếu/đủ)
        var startOfYear = new DateOnly(year, 1, 1);
        var endOfYear = new DateOnly(year, 12, 31);
        for (var d = startOfYear; d <= endOfYear; d = d.AddDays(1))
        {
            var lunar = FromSolar(d);
            if (lunar.IsLeapMonth)
            {
                continue;
            }

            if (lunar.Month == 3 && lunar.Day == 10)
            {
                AddOfficial(d, "Giỗ Tổ Hùng Vương (10/3 ÂL)", HolidayCalendarSystems.AM_LICH, "Nghỉ lễ toàn khách sạn (300% khi đi làm).");
            }
            else if (lunar.Month == 12 && lunar.Day >= 29)
            {
                var nextLunar = FromSolar(d.AddDays(1));
                var label = nextLunar.Month == 1 && nextLunar.Day == 1
                    ? $"Tất niên ({lunar.Day} Tết ÂL)"
                    : $"{lunar.Day} tháng Chạp (Tết ÂL)";
                AddOfficial(d, label, HolidayCalendarSystems.AM_LICH, "Kỳ nghỉ Tết Nguyên Đán toàn khách sạn.");
            }
            else if (lunar.Month == 1 && lunar.Day is >= 1 and <= 5)
            {
                AddOfficial(d, $"Mùng {lunar.Day} Tết Nguyên Đán", HolidayCalendarSystems.AM_LICH, "Kỳ nghỉ Tết Nguyên Đán toàn khách sạn.");
            }
        }

        // 3. Tự động gợi ý Nghỉ bù lễ cho khối Hành chính khi lễ Dương lịch / Giỗ Tổ rơi vào Chủ nhật.
        // Khối Hành chính vẫn làm việc Thứ 7 bình thường (chỉ nghỉ hằng tuần Chủ nhật), nên lễ rơi vào Thứ 7
        // không tự sinh nghỉ bù. Tết Nguyên Đán không tự sinh nghỉ bù vì theo thông báo riêng từng năm của Chính phủ.
        var compCandidates = entries.Values
            .Where(e => e.LoaiNgay == HolidayTypes.LE_CHINH_THUC
                && (e.HeLich != HolidayCalendarSystems.AM_LICH || e.TenNgayLe.Contains("Giỗ Tổ", StringComparison.OrdinalIgnoreCase)))
            .Where(e => e.Date.DayOfWeek == DayOfWeek.Sunday)
            .OrderBy(e => e.Date)
            .ToList();

        foreach (var holiday in compCandidates)
        {
            var candidate = holiday.Date.AddDays(1);
            while (candidate.DayOfWeek == DayOfWeek.Sunday || entries.ContainsKey(candidate))
            {
                candidate = candidate.AddDays(1);
            }

            if (candidate.Year != year)
            {
                continue;
            }

            entries[candidate] = new AutoHolidayEntry(
                candidate,
                $"Nghỉ bù {holiday.TenNgayLe}",
                HolidayTypes.NGHI_BU_LE,
                HolidayScopes.HANH_CHINH,
                HolidayCalendarSystems.NGHI_BU,
                true,
                $"Nghỉ bù do {holiday.TenNgayLe} ({holiday.Date:dd/MM}) rơi vào Chủ nhật. Chỉ áp dụng khối Hành chính (Thứ 7 vẫn làm việc bình thường); khối đi ca 24/7 làm việc bình thường.");
        }

        return entries.Values.OrderBy(e => e.Date).ToList();
    }

    /// <summary>
    /// Tổng hợp từ điển ngày lễ tự động (chưa gồm ghi đè CSDL) trong khoảng [<paramref name="start"/>, <paramref name="end"/>].
    /// Dùng chung cho <c>HolidayCalendarService</c> và bước fallback nội bộ khi không có kết nối CSDL.
    /// </summary>
    public static Dictionary<DateOnly, Services.ResolvedHolidayInfo> GetResolvedHolidaysInRange(
        DateOnly start,
        DateOnly end)
    {
        var resolved = new Dictionary<DateOnly, Services.ResolvedHolidayInfo>();
        if (end < start)
        {
            return resolved;
        }

        for (var year = start.Year; year <= end.Year; year++)
        {
            foreach (var auto in GetDefaultHolidaysForYear(year))
            {
                if (auto.Date < start || auto.Date > end)
                {
                    continue;
                }

                resolved[auto.Date] = new Services.ResolvedHolidayInfo(
                    Date: auto.Date,
                    TenNgayLe: auto.TenNgayLe,
                    LoaiNgay: auto.LoaiNgay,
                    PhamViApDung: auto.PhamViApDung,
                    HeLich: auto.HeLich,
                    ApDungHeSoLe: auto.ApDungHeSoLe,
                    DangHieuLuc: true,
                    LaTuyChinh: false,
                    TuDongSinh: true,
                    GhiChu: auto.GhiChu,
                    LunarDate: FromSolar(auto.Date));
            }
        }

        return resolved;
    }

    // =========================================================================
    // Thuật toán thiên văn Âm lịch Việt Nam (Hồ Ngọc Đức, UTC+7)
    // =========================================================================

    private static int JdFromDate(int dd, int mm, int yy)
    {
        var a = (14 - mm) / 12;
        var y = yy + 4800 - a;
        var m = mm + 12 * a - 3;
        var jd = dd + (153 * m + 2) / 5 + 365 * y + y / 4 - y / 100 + y / 400 - 32045;
        if (jd < 2299161)
        {
            jd = dd + (153 * m + 2) / 5 + 365 * y + y / 4 - 32083;
        }
        return jd;
    }

    private static double NewMoon(int k)
    {
        const double dr = Math.PI / 180.0;
        var t = k / 1236.85;
        var t2 = t * t;
        var t3 = t2 * t;
        var jd1 = 2415020.75933 + 29.53058868 * k + 0.0001178 * t2 - 0.000000155 * t3;
        jd1 += 0.00033 * Math.Sin((166.56 + 132.87 * t - 0.009173 * t2) * dr);

        var m = 359.2242 + 29.10535608 * k - 0.0000333 * t2 - 0.00000347 * t3;
        var mpr = 306.0253 + 385.81691806 * k + 0.0107306 * t2 + 0.00001236 * t3;
        var f = 21.2964 + 390.67050646 * k - 0.0016528 * t2 - 0.00000239 * t3;

        var c1 = (0.1734 - 0.000393 * t) * Math.Sin(m * dr) + 0.0021 * Math.Sin(2 * dr * m);
        c1 = c1 - 0.4068 * Math.Sin(mpr * dr) + 0.0161 * Math.Sin(dr * 2 * mpr);
        c1 -= 0.0004 * Math.Sin(dr * 3 * mpr);
        c1 = c1 + 0.0104 * Math.Sin(dr * 2 * f) - 0.0051 * Math.Sin(dr * (m + mpr));
        c1 = c1 - 0.0074 * Math.Sin(dr * (m - mpr)) + 0.0004 * Math.Sin(dr * (2 * f + m));
        c1 = c1 - 0.0004 * Math.Sin(dr * (2 * f - m)) - 0.0006 * Math.Sin(dr * (2 * f + mpr));
        c1 = c1 + 0.0010 * Math.Sin(dr * (2 * f - mpr)) + 0.0005 * Math.Sin(dr * (2 * mpr + m));

        double deltaT;
        if (t < -11)
        {
            deltaT = 0.001 + 0.000839 * t + 0.0002261 * t2 - 0.00000845 * t3 - 0.000000081 * t * t3;
        }
        else
        {
            deltaT = -0.000278 + 0.000265 * t + 0.000262 * t2;
        }

        return jd1 + c1 - deltaT;
    }

    private static double SunLongitude(double jdn)
    {
        const double dr = Math.PI / 180.0;
        var t = (jdn - 2451545.0) / 36525.0;
        var t2 = t * t;
        var m = 357.52910 + 35999.05030 * t - 0.0001559 * t2 - 0.00000048 * t * t2;
        var l0 = 280.46645 + 36000.76983 * t + 0.0003032 * t2;
        var dl = (1.914600 - 0.004817 * t - 0.000014 * t2) * Math.Sin(dr * m);
        dl += (0.019993 - 0.000101 * t) * Math.Sin(dr * 2 * m) + 0.000290 * Math.Sin(dr * 3 * m);
        var l = (l0 + dl) * dr;
        l -= Math.PI * 2 * Math.Floor(l / (Math.PI * 2));
        return l;
    }

    private static int GetSunLongitudeSegment(int dayNumber, double timeZone) =>
        (int)Math.Floor(SunLongitude(dayNumber - 0.5 - timeZone / 24.0) / Math.PI * 6);

    private static int GetNewMoonDay(int k, double timeZone) =>
        (int)Math.Floor(NewMoon(k) + 0.5 + timeZone / 24.0);

    private static int GetLunarMonth11(int yy, double timeZone)
    {
        var off = JdFromDate(31, 12, yy) - 2415021;
        var k = (int)Math.Floor(off / 29.530588853);
        var nm = GetNewMoonDay(k, timeZone);
        var sunLong = GetSunLongitudeSegment(nm, timeZone);
        if (sunLong >= 9)
        {
            nm = GetNewMoonDay(k - 1, timeZone);
        }
        return nm;
    }

    private static int GetLeapMonthOffset(int a11, double timeZone)
    {
        var k = (int)Math.Floor((a11 - 2415021.076998695) / 29.530588853 + 0.5);
        var i = 1;
        var arc = GetSunLongitudeSegment(GetNewMoonDay(k + i, timeZone), timeZone);
        int last;
        do
        {
            last = arc;
            i++;
            arc = GetSunLongitudeSegment(GetNewMoonDay(k + i, timeZone), timeZone);
        } while (arc != last && i < 14);
        return i - 1;
    }
}
