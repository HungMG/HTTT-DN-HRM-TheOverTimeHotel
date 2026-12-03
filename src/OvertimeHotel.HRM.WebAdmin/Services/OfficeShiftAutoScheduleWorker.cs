using Microsoft.EntityFrameworkCore;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.Core.Policies;
using OvertimeHotel.HRM.Core.Services;
using OvertimeHotel.HRM.Data.Context;

namespace OvertimeHotel.HRM.WebAdmin.Services;

public sealed record OfficeShiftAutoScheduleResult(
    DateOnly WeekStart,
    int EligibleEmployeeCount,
    int AddedCount,
    int SkippedExistingCount,
    int SkippedPastOrEndedCount,
    int SkippedHolidayCount,
    int SkippedLeaveCount,
    int SkippedNoContractCount,
    int SkippedConflictCount,
    string? OfficeShiftName = null,
    string? ErrorMessage = null);

/// <summary>
/// Tự động phân Ca Hành chính cố định từ Thứ Hai đến Thứ Bảy (6 ngày/tuần, 26 công chuẩn/tháng)
/// cho toàn bộ nhân sự thuộc chức danh chế độ <see cref="ShiftWorkModes.HANH_CHINH"/>.
/// Tự động bỏ qua Chủ Nhật, ngày lễ / nghỉ bù áp dụng cho Hành chính, ngày đã có đơn nghỉ phép duyệt,
/// và ngày nhân sự không còn hợp đồng hiệu lực.
/// </summary>
public sealed class OfficeShiftAutoScheduler(
    AppDbContext context,
    IHolidayCalendarService holidayService,
    ILogger<OfficeShiftAutoScheduler> logger)
{
    public async Task<OfficeShiftAutoScheduleResult> ScheduleWeekAsync(
        DateOnly weekDate,
        bool reactivateCancelled = false,
        int? actorAccountId = null,
        string? actorName = null,
        CancellationToken cancellationToken = default)
    {
        var weekStart = HourlyEventRules.WeekStart(weekDate);
        var weekEndSat = weekStart.AddDays(5);

        return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2026101509)", cancellationToken);

            var officeShift = await context.CaLamViecs
                .AsNoTracking()
                .Where(c => c.LoaiCa == ShiftWorkModes.HANH_CHINH)
                .OrderBy(c => c.MaCa)
                .FirstOrDefaultAsync(cancellationToken);

            if (officeShift == null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new OfficeShiftAutoScheduleResult(
                    weekStart, 0, 0, 0, 0, 0, 0, 0, 0,
                    ErrorMessage: "Chưa cấu hình Ca Hành chính (HANH_CHINH) trong danh mục ca làm việc.");
            }

            var employees = await context.NhanViens
                .AsNoTracking()
                .Include(n => n.ChucVu)
                .Include(n => n.HopDongs)
                .Where(n => n.IsProfileComplete
                    && n.TrangThai == "DANG_LAM"
                    && n.ChucVu != null
                    && n.ChucVu.CheDoLamViec == ShiftWorkModes.HANH_CHINH)
                .OrderBy(n => n.MaNhanVien)
                .ToListAsync(cancellationToken);

            if (employees.Count == 0)
            {
                await transaction.CommitAsync(cancellationToken);
                return new OfficeShiftAutoScheduleResult(
                    weekStart, 0, 0, 0, 0, 0, 0, 0, 0, OfficeShiftName: officeShift.TenCa);
            }

            var empIds = employees.Select(e => e.MaNhanVien).ToList();
            var holidays = await holidayService.GetHolidaysInRangeAsync(
                weekStart, weekEndSat, includeDisabled: false, cancellationToken);

            var approvedLeaves = await context.DonTus
                .AsNoTracking()
                .Where(d => empIds.Contains(d.MaNhanVien))
                .Where(ReportPolicy.ApprovedLeaveFilter(weekStart, weekEndSat))
                .Select(d => new { d.MaNhanVien, d.TuNgay, d.DenNgay })
                .ToListAsync(cancellationToken);

            var existingRows = await context.PhanCas
                .Where(p => empIds.Contains(p.MaNhanVien)
                    && p.NgayLamViec >= weekStart.AddDays(-1)
                    && p.NgayLamViec <= weekStart.AddDays(7))
                .ToListAsync(cancellationToken);

            var activeWindowsByEmp = existingRows
                .Where(p => p.TrangThai != "DA_HUY")
                .GroupBy(p => p.MaNhanVien)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(p => new ShiftSchedulingPolicy.ShiftWindow(
                        p.BatDauDuKien,
                        p.KetThucDuKien.AddHours((double)p.GioTangCaDuKien))).ToList());

            var activeDatesByEmp = existingRows
                .Where(p => p.TrangThai != "DA_HUY")
                .GroupBy(p => p.MaNhanVien)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(p => p.NgayLamViec).ToHashSet());

            var sameShiftLookup = existingRows
                .Where(p => p.MaCa == officeShift.MaCa && p.NgayLamViec >= weekStart && p.NgayLamViec <= weekEndSat)
                .GroupBy(p => (p.MaNhanVien, p.NgayLamViec))
                .ToDictionary(g => g.Key, g => g.First());

            var nowVn = ShiftSchedulingPolicy.VietnamNow();
            var today = DateOnly.FromDateTime(nowVn);

            int addedCount = 0;
            int skippedExistingCount = 0;
            int skippedPastOrEndedCount = 0;
            int skippedHolidayCount = 0;
            int skippedLeaveCount = 0;
            int skippedNoContractCount = 0;
            int skippedConflictCount = 0;

            // Tự động xếp từ Thứ Hai (offset 0) đến Thứ Bảy (offset 5); Chủ Nhật luôn nghỉ.
            for (int dayOffset = 0; dayOffset < 6; dayOffset++)
            {
                var workDate = weekStart.AddDays(dayOffset);
                var startDateTime = workDate.ToDateTime(officeShift.GioBatDau);
                var endDateTime = officeShift.QuaDem
                    ? workDate.AddDays(1).ToDateTime(officeShift.GioKetThuc)
                    : workDate.ToDateTime(officeShift.GioKetThuc);

                if (workDate < today || (workDate == today && endDateTime <= nowVn))
                {
                    skippedPastOrEndedCount += employees.Count;
                    continue;
                }

                string? holidayName = holidayService.IsHolidayForShift(workDate, officeShift.LoaiCa, holidays)
                    && holidays.TryGetValue(workDate, out var holidayInfo)
                    ? holidayInfo.TenNgayLe
                    : null;

                var dayCheck = ShiftSchedulingPolicy.ValidateOfficeShiftDay(officeShift.LoaiCa, workDate, holidayName);
                if (dayCheck.HasConflict)
                {
                    skippedHolidayCount += employees.Count;
                    continue;
                }

                var shiftStart = new DateTimeOffset(startDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();
                var shiftEnd = new DateTimeOffset(endDateTime, ShiftSchedulingPolicy.VietnamOffset).ToUniversalTime();

                foreach (var emp in employees)
                {
                    if (!ContractAttendancePolicy.HasValidContractOn(emp, workDate))
                    {
                        skippedNoContractCount++;
                        continue;
                    }

                    if (approvedLeaves.Any(l => l.MaNhanVien == emp.MaNhanVien && l.TuNgay <= workDate && l.DenNgay >= workDate))
                    {
                        skippedLeaveCount++;
                        continue;
                    }

                    sameShiftLookup.TryGetValue((emp.MaNhanVien, workDate), out var existingSameShift);
                    if (existingSameShift != null)
                    {
                        if (existingSameShift.TrangThai != "DA_HUY" || !reactivateCancelled)
                        {
                            skippedExistingCount++;
                            continue;
                        }
                    }

                    if (!activeDatesByEmp.TryGetValue(emp.MaNhanVien, out var empWorkDates))
                    {
                        empWorkDates = new HashSet<DateOnly>();
                        activeDatesByEmp[emp.MaNhanVien] = empWorkDates;
                    }

                    var weeklyConflict = ShiftSchedulingPolicy.ValidateWeeklyWorkDays(empWorkDates, workDate);
                    if (weeklyConflict.HasConflict)
                    {
                        skippedConflictCount++;
                        continue;
                    }

                    if (!activeWindowsByEmp.TryGetValue(emp.MaNhanVien, out var empWindows))
                    {
                        empWindows = new List<ShiftSchedulingPolicy.ShiftWindow>();
                        activeWindowsByEmp[emp.MaNhanVien] = empWindows;
                    }

                    var windowConflict = ShiftSchedulingPolicy.ValidateAssignment(empWindows, shiftStart, shiftEnd);
                    if (windowConflict.HasConflict)
                    {
                        skippedConflictCount++;
                        continue;
                    }

                    var shift = existingSameShift ?? new PhanCa
                    {
                        MaNhanVien = emp.MaNhanVien,
                        MaCa = officeShift.MaCa,
                        NgayLamViec = workDate
                    };
                    shift.BatDauDuKien = shiftStart;
                    shift.KetThucDuKien = shiftEnd;
                    shift.GioTangCaDuKien = 0;
                    shift.TrangThai = "DA_PHAN";
                    shift.DaCongBo = true;

                    if (existingSameShift == null)
                    {
                        context.PhanCas.Add(shift);
                    }

                    empWorkDates.Add(workDate);
                    empWindows.Add(new ShiftSchedulingPolicy.ShiftWindow(shiftStart, shiftEnd));
                    addedCount++;
                }
            }

            if (addedCount > 0)
            {
                var safeActor = string.IsNullOrWhiteSpace(actorName) ? "Hệ thống tự động" : actorName.Trim();
                if (safeActor.Length > 100) safeActor = safeActor[..100];

                context.NhatKyQuanTris.Add(new NhatKyQuanTri
                {
                    MaTaiKhoanThucHien = actorAccountId,
                    TenNguoiThucHien = safeActor,
                    TenTaiKhoanBiTacDong = $"TUAN-{weekStart:yyyy-MM-dd}",
                    HanhDong = "TU_DONG_PHAN_CA_HC",
                    NoiDung = $"Tự động phân {addedCount} lượt {officeShift.TenCa} (T2–T7) cho {employees.Count} nhân sự khối Hành chính tuần {weekStart:dd/MM}–{weekEndSat:dd/MM/yyyy}."
                });

                await context.SaveChangesAsync(cancellationToken);
                logger.LogInformation(
                    "Đã tự động phân {Added} lượt Ca Hành chính tuần {WeekStart} (nhân sự đủ điều kiện: {Employees}, bỏ qua lễ: {Holidays}, nghỉ phép: {Leaves}).",
                    addedCount, weekStart, employees.Count, skippedHolidayCount, skippedLeaveCount);
            }

            await transaction.CommitAsync(cancellationToken);

            return new OfficeShiftAutoScheduleResult(
                WeekStart: weekStart,
                EligibleEmployeeCount: employees.Count,
                AddedCount: addedCount,
                SkippedExistingCount: skippedExistingCount,
                SkippedPastOrEndedCount: skippedPastOrEndedCount,
                SkippedHolidayCount: skippedHolidayCount,
                SkippedLeaveCount: skippedLeaveCount,
                SkippedNoContractCount: skippedNoContractCount,
                SkippedConflictCount: skippedConflictCount,
                OfficeShiftName: officeShift.TenCa);
        });
    }
}

/// <summary>
/// Worker chạy nền tự động sinh Ca Hành chính cố định (T2–T7) cho tuần hiện tại và tuần kế tiếp,
/// giúp HR không cần xếp thủ công các ca văn phòng cố định hàng tuần.
/// </summary>
public sealed class OfficeShiftAutoScheduleWorker(
    IServiceScopeFactory scopes,
    ILogger<OfficeShiftAutoScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var scheduler = scope.ServiceProvider.GetRequiredService<OfficeShiftAutoScheduler>();
                var currentWeek = HourlyEventRules.WeekStart(ShiftSchedulingPolicy.VietnamToday());
                var nextWeek = currentWeek.AddDays(7);

                await scheduler.ScheduleWeekAsync(currentWeek, reactivateCancelled: false, cancellationToken: stoppingToken);
                await scheduler.ScheduleWeekAsync(nextWeek, reactivateCancelled: false, cancellationToken: stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể tự động phân Ca Hành chính định kỳ; sẽ thử lại ở chu kỳ sau.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
