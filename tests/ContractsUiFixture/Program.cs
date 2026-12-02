using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.FileProviders;
using OvertimeHotel.HRM.Core.Models;
using OvertimeHotel.HRM.WebAdmin.Controllers;
using OvertimeHotel.HRM.WebAdmin.Models;
using OvertimeHotel.HRM.WebAdmin.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OvertimeHotel.HRM.Data.Context;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews(options => options.Conventions.Add(new FixtureControllerNames())).AddApplicationPart(typeof(HopDongController).Assembly);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<AiContextTokenService>();
builder.Services.AddSingleton<AiChatbotUrlBuilder>();
builder.Services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase("ContractUiFixture"));
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.PhongBans.AddRange(new PhongBan { MaPhongBan = 1, TenPhongBan = "Ban Giám Đốc" }, new PhongBan { MaPhongBan = 2, TenPhongBan = "Tiền sảnh" });
    db.ChucVus.AddRange(new ChucVu { MaChucVu = 1, MaPhongBan = 1, NhomLuong = "TONG_GIAM_DOC", TenChucVu = "Tổng Giám Đốc" },
        new ChucVu { MaChucVu = 2, NhomLuong = "QUAN_LY", TenChucVu = "Trưởng Bộ Phận" },
        new ChucVu { MaChucVu = 4, MaPhongBan = 2, NhomLuong = "NHAN_VIEN", TenChucVu = "Lễ tân" });
    var salaryBandId = 1;
    foreach (var degree in new[] { "Trung cấp", "Cao đẳng", "Đại học" })
    {
        var minimum = degree == "Trung cấp" ? 6_000_000m : degree == "Cao đẳng" ? 7_000_000m : 8_000_000m;
        for (var tier = 0; tier < 3; tier++)
            db.KhungLuongCapBacs.Add(new KhungLuongCapBac { MaKhungLuong = salaryBandId++, NhomChucVu = "NHAN_VIEN", TrinhDo = degree,
                ThamNienTuThang = tier == 0 ? 0 : tier == 1 ? 12 : 36, ThamNienDenThang = tier == 0 ? 12 : tier == 1 ? 36 : null,
                LuongToiThieu = minimum + tier * 1_000_000m, LuongToiDa = minimum + tier * 1_000_000m + 2_000_000m });
    }
    for (var tier = 0; tier < 3; tier++)
        db.KhungLuongCapBacs.Add(new KhungLuongCapBac { MaKhungLuong = salaryBandId++, NhomChucVu = "QUAN_LY",
            ThamNienTuThang = tier == 0 ? 0 : tier == 1 ? 12 : 36, ThamNienDenThang = tier == 0 ? 12 : tier == 1 ? 36 : null,
            LuongToiThieu = 12_000_000m + tier * 2_000_000m, LuongToiDa = tier == 2 ? 22_000_000m : 16_000_000m + tier * 2_000_000m });
    db.KhungLuongCapBacs.Add(new KhungLuongCapBac { MaKhungLuong = salaryBandId, NhomChucVu = "TONG_GIAM_DOC", LuongToiThieu = 25_000_000m, LuongToiDa = 40_000_000m });
    db.NhanViens.Add(new NhanVien { MaNhanVien = 10, Ho = "Nguyễn", Ten = "An", MaPhongBan = 1, MaChucVu = 1,
        IsProfileComplete = false, TrinhDo = "Đại học", EmailCongVu = "an@example.test", NgayVaoLam = new(2020, 1, 1) });
    db.HopDongs.Add(new HopDong { MaHopDong = 7, MaNhanVien = 10, SoHopDong = "HDLD-2026/07/OTH",
        NgayBatDau = new(2020, 1, 1), NgayKetThuc = new(2030, 1, 1), LoaiHopDong = "KHONG_XAC_DINH_THOI_HAN", LuongCoBan = 35000000 });
    db.SaveChanges();
}
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.GetFullPath("../../src/OvertimeHotel.HRM.WebAdmin/wwwroot"))
});
app.MapControllers();
// Only the fixture's attribute routes are executable. Database uses isolated memory, never production startup.
app.Run();

[Route("HopDong")]
public sealed class ContractsFixtureController(AppDbContext db) : Controller
{
    private static HopDongFormViewModel Form(int id = 7) => new()
    {
        EmployeeId = 10, EmployeeName = "Nguyễn An", DepartmentId = 1, PositionId = 1,
        PersonalEmail = "an@example.test",
        DepartmentOptions = [new("Ban Giám Đốc", "1"), new("Tiền sảnh", "2")],
        PositionOptions = [new("Tổng Giám Đốc", "1")],
        Contract = new() { MaHopDong = id, MaNhanVien = 10, SoHopDong = "HDLD-2026/07/OTH",
            LoaiHopDong = "XAC_DINH_THOI_HAN_1_NAM", NgayBatDau = new(2026, 1, 1),
            NgayKetThuc = new(2027, 1, 1), LuongCoBan = 35000000 }
    };

    private void Prepare(HopDongFormViewModel model)
    {
        RouteData.Values["controller"] = "HopDong";
        ViewBag.DepartmentOptions = model.DepartmentOptions;
        ViewBag.PositionOptions = model.PositionOptions;
    }

    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(bool isPartial = false, bool occupiedGm = false, int? employeeId = null)
    {
        if (employeeId.HasValue)
        {
            var controller = new HopDongController(db, NullLogger<HopDongController>.Instance)
                { ControllerContext = ControllerContext, TempData = TempData, Url = Url };
            return await controller.Index(null, null, employeeId: employeeId);
        }
        if (occupiedGm) TempData["Error"] = "Hệ thống đã có Tổng Giám Đốc trong thời gian này. Không thể tạo thêm Tổng Giám Đốc.";
        var form = Form(); Prepare(form);
        var model = new HopDongIndexViewModel
        {
            CreateContractForm = Form(0), TotalContracts = 1, TotalFilteredContracts = 1,
            ActiveContracts = 1, PageSize = 10, PageNumber = 1, TotalPages = 1,
            Contracts = [new() { Contract = form.Contract, EmployeeName = form.EmployeeName,
                DepartmentName = "Ban Giám Đốc", PositionName = "Tổng Giám Đốc", State = "HIEU_LUC" }]
        };
        return isPartial ? PartialView("/Views/HopDong/_ContractTablePartial.cshtml", model)
            : View("/Views/HopDong/Index.cshtml", model);
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(HopDongFormViewModel model)
    {
        RouteData.Values["controller"] = "HopDong";
        var controller = new HopDongController(db, NullLogger<HopDongController>.Instance)
            { ControllerContext = ControllerContext, TempData = TempData, Url = Url };
        return await controller.Create(model);
    }

    [HttpGet("Edit/{id}")]
    public IActionResult Edit(int id, bool probation = false)
    {
        var model = Form(id);
        if (probation) { model.Contract.HinhThucHopDong = "THU_VIEC"; model.Contract.NgayKetThuc = new(2026, 1, 31); }
        Prepare(model);
        if (Request.Headers.XRequestedWith == "XMLHttpRequest")
        {
            ViewData["IsContractModal"] = true;
            return PartialView("/Views/HopDong/_EditContractModalContent.cshtml", model);
        }
        return View("/Views/HopDong/Edit.cshtml", model);
    }

    [HttpPost("Edit/{id}")]
    [ValidateAntiForgeryToken]
    public IActionResult Save(int id, HopDongFormViewModel model)
    {
        model.DepartmentOptions = Form().DepartmentOptions;
        model.PositionOptions = Form().PositionOptions;
        Prepare(model); ViewData["IsContractModal"] = true;
        if (model.Contract.SoHopDong == "TRUNG-MA")
        {
            ModelState.AddModelError("Contract.SoHopDong", "Mã hợp đồng đã tồn tại.");
            Response.StatusCode = 422;
            return PartialView("/Views/HopDong/_EditContractModalContent.cshtml", model);
        }
        return Json(new { success = true, message = "Đã cập nhật hợp đồng thử nghiệm." });
    }

    [HttpPost("Delete/{id}")]
    [ValidateAntiForgeryToken]
    public IActionResult Delete(int id) => Json(new { success = true, message = "Đã xóa hợp đồng thử nghiệm." });

    [HttpGet("GenerateContractNumber")]
    public Task<IActionResult> Number(string? hinhThuc)
        => new HopDongController(db, NullLogger<HopDongController>.Instance).GenerateContractNumber(hinhThuc);

    [HttpGet("SalaryQuote")]
    public Task<IActionResult> Quote(int? positionId, string? education, DateOnly startDate, int? employeeId)
        => new HopDongController(db, NullLogger<HopDongController>.Instance).SalaryQuote(positionId, education, startDate, employeeId);

    [HttpGet("SalaryReviews")]
    public IActionResult Reviews(bool empty = false)
    {
        var rows = new List<HopDongController.SalaryReviewItem>
        {
            new(2333, "Nguyễn Ngọc Linh", 10, null, null, null, "Chưa có mức lương hợp lệ; cần kiểm tra hợp đồng/phụ lục."),
            new(2335, "Trần Minh Anh", 12, 8000000, 8000000, 10000000, "Đã đến mốc thâm niên xét lương.")
        };
        if (empty) rows.Clear();
        if (Request.Headers.XRequestedWith == "XMLHttpRequest") return PartialView("/Views/HopDong/_SalaryReviewList.cshtml", rows);
        return View("/Views/HopDong/SalaryReviews.cshtml", rows);
    }

    [HttpGet("SalaryAmendments"), ActionName("SalaryAmendments")]
    public IActionResult Amendments(int id, bool expired = false) => PartialView("/Views/HopDong/_SalaryAmendments.cshtml", new HopDongSalaryAmendmentsViewModel
    {
        ContractId = id, EmployeeId = 10, ContractNumber = "HDLD-2026/07/OTH", Education = "Trung cấp", PositionId = 4, DepartmentId = 2,
        CanAdd = !expired, NextMonthOutsideContract = expired,
        DepartmentOptions = [new("Tiền sảnh", "2")], PositionOptions = [new("Lễ tân", "4")],
        Items = [new() { EffectiveDate = new(2026, 2, 1), Salary = 8000000, Reason = "Xét thâm niên", PositionName = "Lễ tân" }]
    });

    [HttpGet("DetailsModal/{id}")]
    public async Task<IActionResult> DetailsModal(int id)
    {
        RouteData.Values["controller"] = "HopDong";
        var controller = new HopDongController(db, NullLogger<HopDongController>.Instance)
            { ControllerContext = ControllerContext, TempData = TempData, Url = Url };
        var result = await controller.DetailsModal(id);
        if (result is PartialViewResult view) view.ViewName = "/Views/HopDong/_ContractDetailsModalContent.cshtml";
        return result;
    }

}

public sealed class PositionsFixtureController(AppDbContext db) : Controller
{
    [HttpGet("/ChucVu/GetByDepartment")]
    public Task<IActionResult> Positions(int? departmentId)
    {
        var controller = new ChucVuController(db, NullLogger<ChucVuController>.Instance) { ControllerContext = ControllerContext };
        return controller.GetByDepartment(departmentId);
    }
}

[Route("CauHinhLuong")]
public sealed class PayrollConfigFixtureController(AppDbContext db, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : Controller
{
    [HttpGet("")]
    [HttpGet("Index")]
    public async Task<IActionResult> Index(CauHinhLuongCategory category = CauHinhLuongCategory.TangCa, string? bandsMode = null)
    {
        var actual = new CauHinhLuongController(db, cache, NullLogger<CauHinhLuongController>.Instance) { ControllerContext = ControllerContext };
        var result = (ViewResult)await actual.Index(category);
        var model = (CauHinhLuongListViewModel)result.Model!;
        if (bandsMode == "empty") model.SalaryBands.Clear();
        if (bandsMode == "error") model.SalaryBandsError = "Không thể tải khung lương. Vui lòng tải lại trang để thử lại.";
        return View("/Views/CauHinhLuong/Index.cshtml", model);
    }
}

// Real employee completion actions, isolated from application startup and production data.
[Route("NhanVien")]
public sealed class EmployeesFixtureController(AppDbContext db) : Controller
{
    private NhanVienController Real() => new(db, NullLogger<NhanVienController>.Instance)
        { ControllerContext = ControllerContext, TempData = TempData, Url = Url };

    [HttpGet("Print")]
    public async Task<IActionResult> Print()
    {
        var result = (ViewResult)await Real().Print();
        result.ViewName = "/Views/NhanVien/Print.cshtml";
        return result;
    }

    [HttpGet("/fixture/print-employees")]
    public async Task<IActionResult> PrintEmployees()
    {
        if (!await db.NhanViens.AnyAsync(x => x.MaNhanVien == 1000))
        {
            for (var id = 3; id <= 9; id++) db.PhongBans.Add(new PhongBan { MaPhongBan = id, TenPhongBan = $"Phòng thử {id}" });
            for (var i = 0; i < 55; i++) db.NhanViens.Add(new NhanVien { MaNhanVien = 1000 + i, Ho = "Nhân viên", Ten = $"Thử {i:D2}",
                MaPhongBan = i < 52 ? 2 : 3, MaChucVu = 4, TrangThai = "DANG_LAM", IsProfileComplete = true });
            db.NhanViens.AddRange(new NhanVien { MaNhanVien = 1100, Ho = "Đã", Ten = "Thôi việc", MaPhongBan = 2, TrangThai = "DA_THOI_VIEC" },
                new NhanVien { MaNhanVien = 1101, Ho = "Chưa", Ten = "Hoàn tất", MaPhongBan = 2, IsProfileComplete = false });
            await db.SaveChangesAsync();
        }
        return await Print();
    }

    [HttpGet("ProfileModal/{id}")]
    public async Task<IActionResult> ProfileModal(int id)
    {
        var result = await Real().ProfileModal(id);
        if (result is PartialViewResult view) view.ViewName = "/Views/NhanVien/_EmployeeProfileModalContent.cshtml";
        return result;
    }

    [HttpGet("/fixture/salary-profile")]
    public async Task<IActionResult> SalaryProfile()
    {
        if (!await db.NhanViens.AnyAsync(x => x.MaNhanVien == 900))
        {
            var month = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
            db.NhanViens.Add(new NhanVien { MaNhanVien = 900, Ho = "Kiểm thử", Ten = "Lương", MaPhongBan = 2, MaChucVu = 2,
                TrangThai = "DANG_LAM", HopDongs = [new HopDong { MaHopDong = 900, SoHopDong = "HD-TEST-LUONG", NgayBatDau = month.AddMonths(-3),
                LuongCoBan = 10_000_000m, MaChucVuKyKet = 4, PhuLucLuongs = [
                    new PhuLucLuong { MaPhuLuc = 900, NgayHieuLuc = month.AddMonths(-1), LuongCoBanMoi = 12_000_000m, MaChucVuMoi = 2, LyDo = "Thăng chức" },
                    new PhuLucLuong { MaPhuLuc = 901, NgayHieuLuc = month.AddMonths(1), LuongCoBanMoi = 15_000_000m, LyDo = "Điều chỉnh sắp tới" }]
                }] });
            await db.SaveChangesAsync();
        }
        return await ProfileModal(900);
    }

    [HttpGet("Create")]
    public Task<IActionResult> Create(string entryMode = "FROM_CONTRACT", int? contractId = null)
        => Real().Create(entryMode, contractId);

    [HttpGet("")]
    [HttpGet("Index")]
    public Task<IActionResult> Index(string? status = null) => Real().Index(null, null, null, status, null);

    [HttpGet("Edit/{id}")]
    public Task<IActionResult> Edit(int id) => Real().Edit(id);

    [HttpPost("Edit/{id}"), ValidateAntiForgeryToken]
    public Task<IActionResult> SaveEdit(int id, NhanVienFormViewModel model) => Real().Edit(id, model);

    [HttpGet("/fixture/employees")]
    public async Task<IActionResult> State() => Json(await db.NhanViens.AsNoTracking().OrderBy(x => x.MaNhanVien)
        .Select(x => new { id=x.MaNhanVien, name=x.Ho+" "+x.Ten, x.TrangThai, x.NgayVaoLam, x.IsProfileComplete, contracts=x.HopDongs.Count }).ToListAsync());

    [HttpPost("Delete/{id}"), ActionName("Delete"), ValidateAntiForgeryToken]
    public Task<IActionResult> Hide(int id) => Real().Delete(id);

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(NhanVienFormViewModel model)
    {
        RouteData.Values["controller"] = "NhanVien";
        var controller = new NhanVienController(db, NullLogger<NhanVienController>.Instance)
            { ControllerContext = ControllerContext, TempData = TempData, Url = Url };
        return await controller.Create(model);
    }
}

public sealed class FixtureControllerNames : Microsoft.AspNetCore.Mvc.ApplicationModels.IControllerModelConvention
{
    public void Apply(Microsoft.AspNetCore.Mvc.ApplicationModels.ControllerModel controller)
    {
        if (controller.ControllerType == typeof(ContractsFixtureController)) controller.ControllerName = "HopDong";
        if (controller.ControllerType == typeof(EmployeesFixtureController)) controller.ControllerName = "NhanVien";
    }
}
