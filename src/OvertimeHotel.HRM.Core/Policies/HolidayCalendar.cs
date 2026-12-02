using System.Globalization;

namespace OvertimeHotel.HRM.Core.Policies;

/// <summary>
/// Quy tắc xác định ngày Lễ, Tết theo Dương lịch và Âm lịch Việt Nam
/// dùng chung cho động cơ tính lương và giao diện đối soát phiếu lương.
/// </summary>
public static class HolidayCalendar
{
    private static readonly ChineseLunisolarCalendar LunarCalendar = new();

    public static bool IsHoliday(DateOnly date) => GetHolidayName(date) is not null;

    public static string? GetHolidayName(DateOnly date)
    {
        if (date.Month == 1 && date.Day == 1) return "Tết Dương lịch (01/01)";
        if (date.Month == 4 && date.Day == 30) return "Ngày Chiến thắng (30/04)";
        if (date.Month == 5 && date.Day == 1) return "Quốc tế Lao động (01/05)";
        if (date.Month == 9 && date.Day is 1 or 2 or 3) return "Quốc khánh (02/09)";

        try
        {
            var dt = date.ToDateTime(TimeOnly.MinValue);
            var lYear = LunarCalendar.GetYear(dt);
            var lMonth = LunarCalendar.GetMonth(dt);
            var lDay = LunarCalendar.GetDayOfMonth(dt);
            var leapMonth = LunarCalendar.GetLeapMonth(lYear);

            var actualMonth = lMonth;
            if (leapMonth > 0 && lMonth >= leapMonth)
            {
                if (lMonth == leapMonth)
                    return null; // Tháng nhuận không tính lễ chính
                actualMonth = lMonth - 1;
            }

            if (actualMonth == 3 && lDay == 10) return "Giỗ Tổ Hùng Vương (10/03 ÂL)";
            if ((actualMonth == 12 && lDay >= 29) || (actualMonth == 1 && lDay is >= 1 and <= 5))
                return $"Tết Nguyên Đán ({lDay:D2}/{actualMonth:D2} ÂL)";
        }
        catch
        {
            // Tránh ngắt tiến trình nếu ngày vượt quá biên hỗ trợ của ChineseLunisolarCalendar
        }

        return null;
    }
}
