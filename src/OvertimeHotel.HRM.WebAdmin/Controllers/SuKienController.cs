using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.Core.Policies;
using OvertimeHotel.HRM.Core.Services;
using OvertimeHotel.HRM.Data.Context;
using OvertimeHotel.HRM.Data.Services;
using OvertimeHotel.HRM.WebAdmin.Models;
using OvertimeHotel.HRM.WebAdmin.Security;

namespace OvertimeHotel.HRM.WebAdmin.Controllers;

[Authorize(Policy = PermissionCodes.ManageHotelEvents)]
public class SuKienController(
    AppDbContext db,
    IHotelEventService events,
    IHolidayCalendarService holidayService,
    OvertimeHotel.HRM.WebAdmin.Services.MonthEndEventAcceptanceReminderService reminderService,
    ILogger<SuKienController> logger) : Controller
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

    private async Task<EventActor?> ActorAsync()
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        var account = await db.TaiKhoans.AsNoTracking().Include(x => x.VaiTro).Include(x => x.NhanVien)
            .SingleOrDefaultAsync(x => x.MaTaiKhoan == id && x.TrangThai);
        var role = account?.VaiTro?.TenVaiTro.ToUpperInvariant() switch
        {
            "ADMIN" => "Admin", "HR" => "HR", "MANAGER" => "Manager", "IT" => "IT", _ => ""
        };
        return account == null || role == "" || account.NhanVien?.TrangThai != "DANG_LAM"
            ? null : new EventActor(account.MaNhanVien, account.MaTaiKhoan, role, account.TenDangNhap, true);
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? year, int? month, DateOnly? date, int? eventId = null, string? tab = null)
    {
        var actor = await ActorAsync();
        if (actor == null) return Forbid();
        var selected = date ?? Today;
        var y = Math.Clamp(year ?? selected.Year, 1900, 2100);
        var m = Math.Clamp(month ?? selected.Month, 1, 12);
        var first = new DateOnly(y, m, 1);
        var gridStart = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        if (selected < gridStart || selected >= gridStart.AddDays(42)) selected = first;
        var model = new EventCalendarViewModel
        {
            Year = y,
            Month = m,
            SelectedDate = selected,
            CanCreate = actor.CanManageEvents,
            CanManageHolidays = User.IsInRole("Admin") || User.IsInRole("HR"),
            OpenEventId = eventId is > 0 ? eventId : null,
            OpenEventTab = tab is "overview" or "staff" or "acceptance" ? tab : null
        };
        try
        {
            model.Events = await events.ListAsync(actor, HotelEventRules.ToUtc(gridStart.ToDateTime(TimeOnly.MinValue)),
                HotelEventRules.ToUtc(gridStart.AddDays(42).ToDateTime(TimeOnly.MinValue)));
            model.Holidays = await holidayService.GetHolidaysInRangeAsync(gridStart, gridStart.AddDays(41));
            if (actor.CanManageEvents)
            {
                model.MonthEndAcceptanceReminder = await reminderService.GetGlobalReminderAsync(Today);
            }
        }
        catch (NpgsqlException ex)
        {
            logger.LogError(ex, "Không thể tải lịch sự kiện.");
            model.DatabaseReady = false;
            model.CanCreate = false;
            TempData["Error"] = "Chưa thể tải lịch sự kiện. Vui lòng kiểm tra kết nối và migration 20261015_hotel_events.sql.";
        }
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Create(DateOnly? date, int? returnYear, int? returnMonth, DateOnly? returnDate, DateOnly? endDate, bool popup = false)
    {
        var actor = await ActorAsync();
        if (actor?.CanManageEvents != true) return Forbid();
        var day = date ?? HotelEventRules.EarliestEventDate(DateTimeOffset.UtcNow);
        if (!HotelEventRules.CanCreateOn(day, DateTimeOffset.UtcNow))
            return UnprocessableEntity(HotelEventRules.EventSchedulingDeadlineMessage);
        var model = new EventFormViewModel
        {
            IsPopup = popup,
            Input = new EventInput { HourlyCompensation = true, Start = day.ToDateTime(new TimeOnly(9, 0)), End = (endDate is { } last && last >= day ? last : day).ToDateTime(new TimeOnly(17, 0)) }
        };
        SetContext(model, returnYear, returnMonth, returnDate ?? day);
        await FormAsync(model, actor);
        return popup ? PartialView("_CreateEventPopup", model) : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(EventFormViewModel model)
    {
        model.Input.Id = 0;
        model.Input.Version = 0;
        model.Input.CalculateBudgetAtAcceptance = true;
        model.Input.HourlyCompensation = true;
        return SaveAsync(model, "Create");
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, int? returnYear, int? returnMonth, DateOnly? returnDate, bool popup = false)
    {
        var actor = await ActorAsync();
        if (actor?.CanManageEvents != true) return Forbid();
        var item = await events.GetAsync(actor, id);
        if (item == null) return NotFound();
        if (item.TrangThai != "LEN_KE_HOACH") return Forbid();
        var model = new EventFormViewModel
        {
            IsPopup = popup,
            Input = new EventInput
            {
                Id = id, Version = item.Version, Name = item.TenDuAn, Type = item.LoaiDuAn, Venue = item.DiaDiem,
                Start = HotelEventRules.Local(item.NgayBatDau), End = HotelEventRules.Local(item.NgayKetThuc),
                ManagerId = item.MaNguoiQuanLy, ExpectedGuests = item.SoKhachDuKien, Budget = item.NganSachPhuCap,
                CalculateBudgetAtAcceptance = item.TinhPhuCapKhiNghiemThu, Description = item.MoTa,
                HourlyCompensation = item.TinhTheoGio
            }
        };
        SetContext(model, returnYear, returnMonth, returnDate ?? DateOnly.FromDateTime(model.Input.Start));
        await FormAsync(model, actor);
        return popup ? PartialView("_EditEventSubform", model) : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, EventFormViewModel model) => id != model.Input.Id
        ? Task.FromResult<IActionResult>(BadRequest()) : SaveAsync(model, "Edit");

    private async Task<IActionResult> SaveAsync(EventFormViewModel model, string view)
    {
        var actor = await ActorAsync();
        if (actor?.CanManageEvents != true) return Forbid();
        SetContext(model, model.ReturnYear, model.ReturnMonth, model.ReturnDate);
        if (ModelState.IsValid)
        {
            try
            {
                await events.SaveAsync(actor, model.Input);
                if (model.IsPopup && view == "Edit")
                {
                    var details = await DetailsAsync(actor, model.Input.Id, null, model.ReturnYear, model.ReturnMonth, model.ReturnDate, "overview");
                    if (details != null)
                    {
                        details.IsPopup = true;
                        ViewData["EventSuccess"] = "Đã lưu sự kiện.";
                        return PartialView("_EventDetailsContent", details);
                    }
                }
                TempData["Success"] = "Đã lưu sự kiện.";
                var selectedStart = model.ReturnDate.ToDateTime(TimeOnly.MinValue);
                var day = DateOnly.FromDateTime(model.Input.Start);
                var returnFirst = new DateOnly(model.ReturnYear, model.ReturnMonth, 1);
                var returnGrid = returnFirst.AddDays(-(((int)returnFirst.DayOfWeek + 6) % 7));
                var keepContext = model.ReturnDate >= returnGrid && model.ReturnDate < returnGrid.AddDays(42)
                    && model.Input.Start < selectedStart.AddDays(1) && model.Input.End > selectedStart;
                var redirectUrl = Url.Action(nameof(Index), new {
                    year = keepContext ? model.ReturnYear : day.Year,
                    month = keepContext ? model.ReturnMonth : day.Month,
                    date = (keepContext ? model.ReturnDate : day).ToString("yyyy-MM-dd")
                });
                return model.IsPopup ? Json(new { redirectUrl }) : Redirect(redirectUrl!);
            }
            catch (EventOperationException ex)
            {
                if (ex.Forbidden) return Forbid();
                ModelState.AddModelError(ex.Field, ex.Message);
            }
            catch (DbUpdateException ex)
            {
                logger.LogWarning(ex, "Không thể lưu sự kiện.");
                ModelState.AddModelError("", "Không thể lưu sự kiện. Dữ liệu có thể đã thay đổi; vui lòng tải lại và kiểm tra tên hoặc lịch địa điểm.");
            }
        }
        await FormAsync(model, actor);
        return model.IsPopup
            ? PartialView(view == "Edit" ? "_EditEventSubform" : "_CreateEventPopup", model)
            : View(view, model);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, int? returnYear, int? returnMonth, DateOnly? returnDate, string tab = "overview", bool popup = false, int? paymentPeriodId = null)
    {
        var actor = await ActorAsync();
        if (actor == null) return Forbid();
        var model = await DetailsAsync(actor, id, null, returnYear, returnMonth, returnDate, tab);
        if (model == null) return NotFound();
        // Chi tiết sự kiện chỉ mở dạng popup trên lịch. URL truy cập trực tiếp
        // (bookmark, liên kết từ phân ca, Ctrl+click) được đưa về lịch của
        // tháng sự kiện để bấm chip mở popup, thay vì dựng trang riêng.
        if (!popup)
        {
            var start = HotelEventRules.Local(model.Event.NgayBatDau);
            return RedirectToAction(nameof(Index), new { year = start.Year, month = start.Month, date = start.ToString("yyyy-MM-dd"), eventId = id, tab });
        }
        model.IsPopup = popup;
        model.PaymentPeriodId = paymentPeriodId;
        return PartialView("_EventDetailsContent", model);
    }

    [HttpGet]
    public async Task<IActionResult> Assignment(int id, int[] employeeIds, string department,
        int? returnYear, int? returnMonth, DateOnly? returnDate)
    {
        var actor = await ActorAsync();
        if (actor == null) return Forbid();
        var model = await DetailsAsync(actor, id, null, returnYear, returnMonth, returnDate, "staff", assignmentOptions: true);
        if (model == null) return NotFound();
        if (!model.CanManage || HotelEventRules.IsEventLockedForStaffing(model.Event, DateTimeOffset.UtcNow)) return Forbid();
        if (employeeIds.Length == 0 || employeeIds.Distinct().Count() != employeeIds.Length
            || !HotelEventRules.GetAllowedDepartments(model.Event.LoaiDuAn).Contains(department)
            || employeeIds.Any(employeeId => !model.Employees.Any(n => n.MaNhanVien == employeeId
                && HotelEventRules.ResolveDepartmentCode(n) == department)
                || (!model.Event.TinhTheoGio && model.Event.PhanCongs.Any(p => p.MaNhanVien == employeeId))
                || (model.Event.TinhTheoGio && !model.Shifts.Any(s => s.MaNhanVien == employeeId)))) return BadRequest();
        model.IsPopup = true;
        model.SelectedDepartment = department;
        model.Assignments = employeeIds.Select(employeeId => new EventAssignmentInput { EmployeeId = employeeId }).ToList();
        return PartialView("_AssignmentPopup", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Assign(int id, EventDetailsViewModel model) => MutateAsync(id, model, "staff", a => events.AssignAsync(a, id, model.Assignment), assignmentPopup: true);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> AssignMany(int id, EventDetailsViewModel model)
    {
        foreach (var input in model.Assignments)
        {
            input.Start = model.Assignment.Start;
            input.End = model.Assignment.End;
            input.Allowance = model.Assignment.Allowance;
        }
        return MutateAsync(id, model, "staff", a => events.AssignManyAsync(a, id, model.Assignment.Version, model.Assignments), assignmentPopup: true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Review(int id, EventDetailsViewModel model) => MutateAsync(id, model, "acceptance", a => events.ReviewAsync(a, id, model.Review));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> RemoveAssignment(int id, int assignmentId, long version, EventDetailsViewModel model) =>
        MutateAsync(id, model, "staff", a => events.RemoveAssignmentAsync(a, id, assignmentId, version));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Status(int id, long version, string status, string? reason, EventDetailsViewModel model) =>
        MutateAsync(id, model, "overview", a => events.ChangeStatusAsync(a, id, version, status, reason));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Accept(int id, long version, EventDetailsViewModel model) =>
        MutateAsync(id, model, "acceptance", a => events.AcceptAsync(a, id, version));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> SaveNeed(int id, EventDetailsViewModel model) =>
        MutateAsync(id, model, "overview", a => events.SaveNeedAsync(a, id, model.Need));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteNeed(int id, int needId, long version, string reason, EventDetailsViewModel model) =>
        MutateAsync(id, model, "overview", a => events.DeleteNeedAsync(a, id, needId, version, reason));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> RecordWork(int id, EventDetailsViewModel model) =>
        MutateAsync(id, model, "acceptance", a => events.RecordWorkAsync(a, id, model.Work));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteWork(int id, int workId, long version, string reason, EventDetailsViewModel model) =>
        MutateAsync(id, model, "acceptance", a => events.DeleteWorkAsync(a, id, workId, version, reason));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> EndParticipation(int id, int assignmentId, long version, DateTime end, string reason, EventDetailsViewModel model) =>
        MutateAsync(id, model, "staff", a => events.EndParticipationAsync(a, id, assignmentId, version, end, reason));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Stop(int id, long version, DateTime end, string reason, EventDetailsViewModel model) =>
        MutateAsync(id, model, "overview", a => events.StopAsync(a, id, version, end, reason));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> AcceptHourly(int id, long version, int paymentPeriodId, string previewToken, EventDetailsViewModel model) =>
        MutateAsync(id, model, "acceptance", a => events.AcceptHourlyAsync(a, id, version, paymentPeriodId, previewToken));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> EnsurePaymentPeriod(int id, int month, int year, EventDetailsViewModel model) =>
        MutateAsync(id, model, "acceptance", async a => { model.PaymentPeriodId = await events.EnsurePaymentPeriodAsync(a, month, year); });

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> ReconcileLegacy(int id, long version, int paymentPeriodId, string reason, EventDetailsViewModel model) =>
        MutateAsync(id, model, "acceptance", a => events.ReconcileLegacyAsync(a, id, version, paymentPeriodId, reason));

    private async Task<IActionResult> MutateAsync(int id, EventDetailsViewModel model, string tab, Func<EventActor, Task> operation, bool assignmentPopup = false)
    {
        var actor = await ActorAsync();
        if (actor == null) return Forbid();
        // Scope is checked before loading staff/history or attempting a mutation.
        if (await events.GetAsync(actor, id) == null) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                await operation(actor);
                if (model.IsPopup)
                {
                    ModelState.Clear();
                    var updated = await DetailsAsync(actor, id, null, model.ReturnYear, model.ReturnMonth, model.ReturnDate, tab);
                    if (updated == null) return NotFound();
                    updated.IsPopup = true;
                    updated.PaymentPeriodId = model.PaymentPeriodId;
                    ViewData["EventSuccess"] = "Đã cập nhật sự kiện.";
                    return PartialView("_EventDetailsContent", updated);
                }
                TempData["Success"] = "Đã cập nhật sự kiện.";
                return RedirectToAction(nameof(Details), new { id, model.ReturnYear, model.ReturnMonth, returnDate = model.ReturnDate.ToString("yyyy-MM-dd"), tab, paymentPeriodId = model.PaymentPeriodId });
            }
            catch (EventOperationException ex)
            {
                if (ex.Forbidden) return Forbid();
                ModelState.AddModelError(ex.Field, ex.Message);
            }
            catch (DbUpdateException ex)
            {
                logger.LogWarning(ex, "Không thể cập nhật sự kiện {EventId}.", id);
                ModelState.AddModelError("", "Dữ liệu sự kiện vừa thay đổi hoặc có lịch trùng. Vui lòng tải lại trước khi thử lại.");
            }
        }
        var result = await DetailsAsync(actor, id, model, model.ReturnYear, model.ReturnMonth, model.ReturnDate, tab, assignmentOptions: assignmentPopup);
        if (result == null) return NotFound();
        result.IsPopup = model.IsPopup;
        if (model.IsPopup) return PartialView(assignmentPopup ? "_AssignmentPopup" : "_EventDetailsContent", result);
        // Nhánh không popup chỉ còn khi JS bị tắt (mọi form chi tiết đều gửi
        // IsPopup=true): đưa về lịch thay vì dựng trang chi tiết riêng.
        var fallbackStart = HotelEventRules.Local(result.Event.NgayBatDau);
        return RedirectToAction(nameof(Index), new { year = fallbackStart.Year, month = fallbackStart.Month, date = fallbackStart.ToString("yyyy-MM-dd") });
    }

    private async Task<EventFormViewModel> FormAsync(EventFormViewModel model, EventActor actor)
    {
        model.ExistingType = model.Input.Id == 0 ? null : (await events.GetOverviewAsync(actor, model.Input.Id))?.LoaiDuAn;
        model.Managers = (await events.ManagersAsync()).Select(x => new SelectListItem(x.HoTen, x.MaNhanVien.ToString())).ToList();
        model.HourlyEventRate = await events.HourlyEventRateAsync();
        return model;
    }

    private async Task<EventDetailsViewModel?> DetailsAsync(EventActor actor, int id, EventDetailsViewModel? previous,
        int? returnYear, int? returnMonth, DateOnly? returnDate, string tab, bool assignmentOptions = false)
    {
        var item = await events.GetOverviewAsync(actor, id);
        if (item == null) return null;
        var staffLoadFailed = false;
        try
        {
            var complete = await events.GetAsync(actor, id);
            if (complete == null) return null;
            item = complete;
        }
        catch (Exception ex) when (ex is not EventOperationException && ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Không thể tải phân công nhân sự cho sự kiện {Id}.", id);
            staffLoadFailed = true;
        }
        var mutable = !staffLoadFailed && item.TrangThai is not ("HOAN_THANH" or "HUY");
        IReadOnlyList<NhanVien> employees = [];
        IReadOnlyList<PhanCa> shifts = [];
        if (mutable && assignmentOptions)
        {
            employees = await events.EmployeesAsync();
            shifts = item.TinhTheoGio ? await events.AvailableShiftsAsync(actor, id) : await events.ShiftsAsync(item);
        }
        var nowUtc = DateTimeOffset.UtcNow;
        var model = new EventDetailsViewModel
        {
            Event = item,
            CanManage = mutable,
            CanEdit = mutable && actor.CanManageEvents && item.TrangThai == "LEN_KE_HOACH" && !HotelEventRules.IsEventLockedForStaffing(item, nowUtc),
            HourlyEventRate = await events.HourlyEventRateAsync(),
            CanAccept = mutable && actor.CanManageEvents && item.TrangThai == "CHO_NGHIEM_THU",
            StaffLoadFailed = staffLoadFailed,
            Employees = employees,
            Shifts = shifts,
            IsOffice = actor.CanManageEvents,
            Need = previous?.Need ?? new EventNeedInput { Version = item.Version, Count = 1 },
            Work = previous?.Work ?? new EventWorkInput { Version = item.Version },
            PayPreview = item.TinhTheoGio && !staffLoadFailed ? await events.PreviewAsync(actor, id) : null,
            PaymentPeriods = actor.CanManageEvents ? await events.PaymentPeriodsAsync(actor) : [],
            PaymentPeriodId = previous?.PaymentPeriodId,
            Tab = tab is "staff" or "acceptance" ? tab : "overview",
            Assignment = previous?.Assignment ?? new EventAssignmentInput
            {
                Start = HotelEventRules.Local(item.NgayBatDau),
                End = HotelEventRules.Local(item.NgayKetThuc), Version = item.Version
            },
            SelectedDepartment = previous?.SelectedDepartment,
            Assignments = previous?.Assignments ?? [],
            Review = previous?.Review ?? new EventReviewInput { Version = item.Version },
            ReturnYear = Math.Clamp(returnYear is > 0 ? returnYear.Value : HotelEventRules.Local(item.NgayBatDau).Year, 1900, 2100),
            ReturnMonth = Math.Clamp(returnMonth is > 0 ? returnMonth.Value : HotelEventRules.Local(item.NgayBatDau).Month, 1, 12),
            ReturnDate = returnDate is { Year: > 1 } ? returnDate.Value : DateOnly.FromDateTime(HotelEventRules.Local(item.NgayBatDau))
        };
        if (model.Assignment.EmployeeId > 0)
        {
            var emp = model.Employees.FirstOrDefault(e => e.MaNhanVien == model.Assignment.EmployeeId);
            model.SelectedDepartment = HotelEventRules.ResolveDepartmentCode(emp);
            ModelState.Remove(nameof(model.SelectedDepartment));
        }
        return model;
    }

    private static void SetContext(EventFormViewModel model, int? year, int? month, DateOnly? date)
    {
        var selected = date is { Year: >= 1900 and <= 2100 } ? date.Value : Today;
        model.ReturnYear = Math.Clamp(year is > 0 ? year.Value : selected.Year, 1900, 2100);
        model.ReturnMonth = Math.Clamp(month is > 0 ? month.Value : selected.Month, 1, 12);
        model.ReturnDate = selected;
    }
}
