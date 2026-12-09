using Microsoft.EntityFrameworkCore;
using OvertimeHotel.HRM.Core.Policies;
using OvertimeHotel.HRM.Data.Context;

namespace OvertimeHotel.HRM.WebAdmin.Services;

public sealed record UnacceptedEventReminderItem(
    int Id,
    string Name,
    string Status,
    string StatusLabel,
    DateTime StartLocal,
    DateTime EndLocal,
    bool IsOverduePreviousMonth)
{
    public int TargetYear => StartLocal.Year;
    public int TargetMonth => StartLocal.Month;
    public DateOnly TargetDate => DateOnly.FromDateTime(StartLocal);
    public string Code => $"SK-{Id:D4}";
}

public sealed record MonthEndEventReminderSummary(
    DateOnly Today,
    bool IsMonthEndWindow,
    IReadOnlyList<UnacceptedEventReminderItem> Items)
{
    public int Count => Items.Count;
    public bool HasAlerts => Items.Count > 0;
}

public sealed class MonthEndEventAcceptanceReminderService(AppDbContext db)
{
    public static DateOnly VietnamToday =>
        DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

    /// <summary>
    /// Hai ngày cuối tháng theo lịch thực tế (ví dụ 30–31 với tháng 31 ngày, 29–30 với tháng 30 ngày,
    /// 27–28 hoặc 28–29 với tháng 2) để HR kịp nghiệm thu toàn bộ sự kiện trước khi tổng kết lương.
    /// </summary>
    public static bool IsMonthEndWindow(DateOnly today)
    {
        var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        return today.Day >= daysInMonth - 1;
    }

    /// <summary>
    /// Lấy danh sách sự kiện chưa nghiệm thu trong tháng hiện tại khi đang ở 2 ngày cuối tháng.
    /// Không báo các sự kiện của các tháng trước.
    /// </summary>
    public async Task<MonthEndEventReminderSummary> GetGlobalReminderAsync(DateOnly? asOfDate = null, CancellationToken ct = default)
    {
        var today = asOfDate ?? VietnamToday;
        var isMonthEnd = IsMonthEndWindow(today);
        if (!isMonthEnd)
        {
            return new MonthEndEventReminderSummary(today, false, []);
        }

        var items = await GetUnacceptedForMonthAsync(today.Year, today.Month, ct);
        return new MonthEndEventReminderSummary(today, true, items);
    }

    /// <summary>
    /// Lấy toàn bộ sự kiện chưa nghiệm thu (khác HOAN_THANH và HUY) thuộc một kỳ lương (tháng/năm).
    /// </summary>
    public async Task<IReadOnlyList<UnacceptedEventReminderItem>> GetUnacceptedForMonthAsync(int year, int month, CancellationToken ct = default)
    {
        var monthStart = new DateTime(year, month, 1);
        var monthStartUtc = HotelEventRules.ToUtc(monthStart);
        var nextMonthStartUtc = HotelEventRules.ToUtc(monthStart.AddMonths(1));

        var rows = await db.DuAns
            .AsNoTracking()
            .Where(d => d.TrangThai != "HOAN_THANH" && d.TrangThai != "HUY")
            .Where(d => d.NgayBatDau < nextMonthStartUtc && d.NgayKetThuc > monthStartUtc)
            .OrderBy(d => d.NgayBatDau)
            .Select(d => new { d.MaDuAn, d.TenDuAn, d.TrangThai, d.NgayBatDau, d.NgayKetThuc })
            .ToListAsync(ct);

        return rows.Select(r => new UnacceptedEventReminderItem(
            r.MaDuAn,
            r.TenDuAn,
            r.TrangThai,
            HotelEventRules.StatusLabels.GetValueOrDefault(r.TrangThai, r.TrangThai),
            HotelEventRules.Local(r.NgayBatDau),
            HotelEventRules.Local(r.NgayKetThuc),
            false)).ToList();
    }
}
