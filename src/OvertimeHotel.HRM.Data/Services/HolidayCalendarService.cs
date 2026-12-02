using Microsoft.EntityFrameworkCore;
using Npgsql;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.Core.Services;
using OvertimeHotel.HRM.Core.Utilities;
using OvertimeHotel.HRM.Data.Context;

namespace OvertimeHotel.HRM.Data.Services;

/// <summary>
/// Dịch vụ lịch ngày lễ Âm/Dương Việt Nam (UTC+7) kết hợp bảng ghi đè <c>public.lich_ngay_le</c>.
/// Tự chịu lỗi nếu bảng chưa tồn tại trên CSDL cloud (fallback về danh mục tự động).
/// </summary>
public sealed class HolidayCalendarService(AppDbContext context) : IHolidayCalendarService
{
    private readonly AppDbContext _context = context;

    public async Task<Dictionary<DateOnly, ResolvedHolidayInfo>> GetHolidaysInRangeAsync(
        DateOnly start,
        DateOnly end,
        bool includeDisabled = false,
        CancellationToken cancellationToken = default)
    {
        if (end < start)
        {
            return new Dictionary<DateOnly, ResolvedHolidayInfo>();
        }

        var merged = new Dictionary<DateOnly, ResolvedHolidayInfo>();

        // 1. Nạp danh mục tự động cho mọi năm giao với khoảng [start, end]
        for (var year = start.Year; year <= end.Year; year++)
        {
            foreach (var auto in VietnamLunarCalendar.GetDefaultHolidaysForYear(year))
            {
                if (auto.Date < start || auto.Date > end)
                {
                    continue;
                }

                merged[auto.Date] = new ResolvedHolidayInfo(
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
                    LunarDate: VietnamLunarCalendar.FromSolar(auto.Date));
            }
        }

        // 2. Đọc các dòng cấu hình / ghi đè trong CSDL (nếu bảng đã sẵn sàng)
        var dbRows = await LoadOverridesSafeAsync(start, end, cancellationToken);
        foreach (var row in dbRows)
        {
            var resolved = new ResolvedHolidayInfo(
                Date: row.Ngay,
                TenNgayLe: row.TenNgayLe,
                LoaiNgay: HolidayTypes.IsValid(row.LoaiNgay) ? row.LoaiNgay : HolidayTypes.LE_CHINH_THUC,
                PhamViApDung: HolidayScopes.IsValid(row.PhamViApDung) ? row.PhamViApDung : HolidayScopes.TOAN_CONG_TY,
                HeLich: HolidayCalendarSystems.IsValid(row.HeLich) ? row.HeLich : HolidayCalendarSystems.DUONG_LICH,
                ApDungHeSoLe: row.ApDungHeSoLe,
                DangHieuLuc: row.DangHieuLuc,
                LaTuyChinh: !row.TuDongSinh,
                TuDongSinh: row.TuDongSinh,
                GhiChu: row.GhiChu,
                LunarDate: VietnamLunarCalendar.FromSolar(row.Ngay));

            if (!resolved.DangHieuLuc && !includeDisabled)
            {
                merged.Remove(row.Ngay);
            }
            else
            {
                merged[row.Ngay] = resolved;
            }
        }

        return merged;
    }

    public async Task<IReadOnlyList<ResolvedHolidayInfo>> GetYearHolidaysAsync(
        int year,
        bool includeDisabled = true,
        CancellationToken cancellationToken = default)
    {
        var map = await GetHolidaysInRangeAsync(
            new DateOnly(year, 1, 1),
            new DateOnly(year, 12, 31),
            includeDisabled,
            cancellationToken);

        return map.Values.OrderBy(h => h.Date).ToList();
    }

    public bool IsHolidayForShift(
        DateOnly date,
        string? shiftWorkMode,
        IReadOnlyDictionary<DateOnly, ResolvedHolidayInfo> holidays)
    {
        return holidays.TryGetValue(date, out var info) && info.AppliesPayrollHolidayTo(shiftWorkMode);
    }

    public async Task<(bool Success, string Message)> UpsertOverrideAsync(
        HolidayOverrideInput input,
        CancellationToken cancellationToken = default)
    {
        var ten = (input.TenNgayLe ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(ten) || ten.Length > 150)
        {
            return (false, "Tên ngày lễ / nghỉ bù là bắt buộc (tối đa 150 ký tự).");
        }

        if (!HolidayTypes.IsValid(input.LoaiNgay))
        {
            return (false, "Loại ngày lễ không hợp lệ.");
        }

        if (!HolidayScopes.IsValid(input.PhamViApDung))
        {
            return (false, "Phạm vi áp dụng không hợp lệ.");
        }

        var heLich = HolidayCalendarSystems.IsValid(input.HeLich)
            ? input.HeLich
            : (input.LoaiNgay == HolidayTypes.NGHI_BU_LE ? HolidayCalendarSystems.NGHI_BU : HolidayCalendarSystems.DUONG_LICH);

        var ghiChu = string.IsNullOrWhiteSpace(input.GhiChu) ? null : input.GhiChu.Trim();
        if (ghiChu is { Length: > 500 })
        {
            ghiChu = ghiChu[..500];
        }

        try
        {
            var existing = await _context.LichNgayLes
                .FirstOrDefaultAsync(x => x.Ngay == input.Ngay, cancellationToken);

            if (existing is null)
            {
                _context.LichNgayLes.Add(new LichNgayLe
                {
                    Ngay = input.Ngay,
                    TenNgayLe = ten,
                    LoaiNgay = input.LoaiNgay,
                    PhamViApDung = input.PhamViApDung,
                    HeLich = heLich,
                    ApDungHeSoLe = input.ApDungHeSoLe,
                    TuDongSinh = false,
                    DangHieuLuc = input.DangHieuLuc,
                    GhiChu = ghiChu,
                    CapNhatLuc = DateTimeOffset.UtcNow
                });
            }
            else
            {
                existing.TenNgayLe = ten;
                existing.LoaiNgay = input.LoaiNgay;
                existing.PhamViApDung = input.PhamViApDung;
                existing.HeLich = heLich;
                existing.ApDungHeSoLe = input.ApDungHeSoLe;
                existing.TuDongSinh = false;
                existing.DangHieuLuc = input.DangHieuLuc;
                existing.GhiChu = ghiChu;
                existing.CapNhatLuc = DateTimeOffset.UtcNow;
            }

            await _context.SaveChangesAsync(cancellationToken);
            return (true, $"Đã lưu cấu hình ngày lễ {input.Ngay:dd/MM/yyyy} ({ten}).");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return (false, "Bảng lich_ngay_le chưa được khởi tạo trên CSDL. Vui lòng chạy migration 20261202_lich_ngay_le.sql.");
        }
    }

    public async Task<(bool Success, string Message)> DeleteOverrideAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var existing = await _context.LichNgayLes
                .FirstOrDefaultAsync(x => x.Ngay == date, cancellationToken);

            if (existing is null)
            {
                return (true, $"Ngày {date:dd/MM/yyyy} đang dùng lịch tự động mặc định.");
            }

            _context.LichNgayLes.Remove(existing);
            await _context.SaveChangesAsync(cancellationToken);
            return (true, $"Đã khôi phục ngày {date:dd/MM/yyyy} về lịch tự động mặc định.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return (false, "Bảng lich_ngay_le chưa được khởi tạo trên CSDL.");
        }
    }

    public async Task<(bool Success, string Message)> SyncYearToDatabaseAsync(
        int year,
        CancellationToken cancellationToken = default)
    {
        if (year < 1900 || year > 2100)
        {
            return (false, "Năm đồng bộ phải trong khoảng 1900–2100.");
        }

        try
        {
            var start = new DateOnly(year, 1, 1);
            var end = new DateOnly(year, 12, 31);
            var existingMap = await _context.LichNgayLes
                .Where(x => x.Ngay >= start && x.Ngay <= end)
                .ToDictionaryAsync(x => x.Ngay, cancellationToken);

            var defaults = VietnamLunarCalendar.GetDefaultHolidaysForYear(year);
            var added = 0;

            foreach (var item in defaults)
            {
                if (existingMap.ContainsKey(item.Date))
                {
                    continue; // Giữ nguyên cấu hình đã lưu (đặc biệt ngày HR đã chỉnh tay)
                }

                _context.LichNgayLes.Add(new LichNgayLe
                {
                    Ngay = item.Date,
                    TenNgayLe = item.TenNgayLe,
                    LoaiNgay = item.LoaiNgay,
                    PhamViApDung = item.PhamViApDung,
                    HeLich = item.HeLich,
                    ApDungHeSoLe = item.ApDungHeSoLe,
                    TuDongSinh = true,
                    DangHieuLuc = true,
                    GhiChu = item.GhiChu,
                    CapNhatLuc = DateTimeOffset.UtcNow
                });
                added++;
            }

            if (added > 0)
            {
                await _context.SaveChangesAsync(cancellationToken);
            }

            return (true, added > 0
                ? $"Đã đồng bộ {added} ngày lễ & nghỉ bù tự động năm {year} vào CSDL."
                : $"Lịch ngày lễ năm {year} đã được đồng bộ đầy đủ trong CSDL.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return (false, "Bảng lich_ngay_le chưa được khởi tạo trên CSDL.");
        }
    }

    private async Task<List<LichNgayLe>> LoadOverridesSafeAsync(
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _context.LichNgayLes
                .AsNoTracking()
                .Where(x => x.Ngay >= start && x.Ngay <= end)
                .OrderBy(x => x.Ngay)
                .ToListAsync(cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return [];
        }
    }
}
