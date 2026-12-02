using Microsoft.EntityFrameworkCore;
using OvertimeHotel.HRM.Core.Constants;
using OvertimeHotel.HRM.Core.Models;

namespace OvertimeHotel.HRM.Data.Context;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // 25 DbSet ánh xạ 25 bảng CSDL chuẩn 3NF
    public DbSet<PhongBan> PhongBans => Set<PhongBan>();
    public DbSet<ChucVu> ChucVus => Set<ChucVu>();
    public DbSet<NhanVien> NhanViens => Set<NhanVien>();
    public DbSet<HopDong> HopDongs => Set<HopDong>();
    public DbSet<KhungLuongCapBac> KhungLuongCapBacs => Set<KhungLuongCapBac>();
    public DbSet<PhuLucLuong> PhuLucLuongs => Set<PhuLucLuong>();
    public DbSet<VaiTro> VaiTros => Set<VaiTro>();
    public DbSet<TaiKhoan> TaiKhoans => Set<TaiKhoan>();
    public DbSet<Quyen> Quyens => Set<Quyen>();
    public DbSet<VaiTroQuyen> VaiTroQuyens => Set<VaiTroQuyen>();
    public DbSet<CaLamViec> CaLamViecs => Set<CaLamViec>();
    public DbSet<PhanCa> PhanCas => Set<PhanCa>();
    public DbSet<ChamCong> ChamCongs => Set<ChamCong>();
    public DbSet<LoaiDon> LoaiDons => Set<LoaiDon>();
    public DbSet<DonTu> DonTus => Set<DonTu>();
    public DbSet<KyLuong> KyLuongs => Set<KyLuong>();
    public DbSet<CauHinhKhoanLuong> CauHinhKhoanLuongs => Set<CauHinhKhoanLuong>();
    public DbSet<CauHinhTangCa> CauHinhTangCas => Set<CauHinhTangCa>();
    public DbSet<CauHinhPhuCap> CauHinhPhuCaps => Set<CauHinhPhuCap>();
    public DbSet<CauHinhKhauTru> CauHinhKhauTrus => Set<CauHinhKhauTru>();
    public DbSet<PhieuLuong> PhieuLuongs => Set<PhieuLuong>();
    public DbSet<ChiTietPhieuLuong> ChiTietPhieuLuongs => Set<ChiTietPhieuLuong>();
    public DbSet<ChiTietTruBaoHiem> ChiTietTruBaoHiems => Set<ChiTietTruBaoHiem>();
    public DbSet<ChiTietTruThueTncn> ChiTietTruThueTncns => Set<ChiTietTruThueTncn>();
    public DbSet<ChiTietTruViPhamTamUng> ChiTietTruViPhamTamUngs => Set<ChiTietTruViPhamTamUng>();
    public DbSet<NhatKyQuanTri> NhatKyQuanTris => Set<NhatKyQuanTri>();
    public DbSet<YeuCauTaiKhoan> YeuCauTaiKhoans => Set<YeuCauTaiKhoan>();
    public DbSet<DuAn> DuAns => Set<DuAn>();
    public DbSet<PhanCongDuAn> PhanCongDuAns => Set<PhanCongDuAn>();
    public DbSet<NhuCauSuKien> NhuCauSuKiens => Set<NhuCauSuKien>();
    public DbSet<CongSuKien> CongSuKiens => Set<CongSuKien>();
    public DbSet<QuyetToanSuKien> QuyetToanSuKiens => Set<QuyetToanSuKien>();
    public DbSet<CongBoLichTuan> CongBoLichTuans => Set<CongBoLichTuan>();

    // Bổ sung theo PRD 3.4 (đổi ca), 3.5 (định biên tối thiểu), 4.5 (giải trình chấm công)
    public DbSet<YeuCauDoiCa> YeuCauDoiCas => Set<YeuCauDoiCa>();
    public DbSet<DinhBienCa> DinhBienCas => Set<DinhBienCa>();
    public DbSet<DinhBienNgay> DinhBienNgays => Set<DinhBienNgay>();
    public DbSet<GiaiTrinhChamCong> GiaiTrinhChamCongs => Set<GiaiTrinhChamCong>();

    // Bổ sung theo PRD 10.4 / TSK-24: Kế hoạch ngân sách lương được phê duyệt
    public DbSet<NganSachLuong> NganSachLuongs => Set<NganSachLuong>();

    // Lịch ngày lễ Dương/Âm & nghỉ bù (dùng chung Phân ca, Sự kiện và Tính lương)
    public DbSet<LichNgayLe> LichNgayLes => Set<LichNgayLe>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfiguration(new HotelEventConfiguration());
        modelBuilder.ApplyConfiguration(new HotelEventAssignmentConfiguration());
        EventOperationsConfiguration.Configure(modelBuilder);

        // 1. PHONG_BAN
        modelBuilder.Entity<PhongBan>(entity =>
        {
            entity.ToTable("phong_ban");
            entity.HasKey(e => e.MaPhongBan);
            entity.Property(e => e.MaPhongBan).HasColumnName("ma_phong_ban");
            entity.Property(e => e.TenPhongBan).HasColumnName("ten_phong_ban").HasMaxLength(150).IsRequired();
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);
            entity.HasIndex(e => e.TenPhongBan).IsUnique();
        });

        // 2. CHUC_VU
        modelBuilder.Entity<ChucVu>(entity =>
        {
            entity.ToTable("chuc_vu");
            entity.HasKey(e => e.MaChucVu);
            entity.Property(e => e.MaChucVu).HasColumnName("ma_chuc_vu");
            entity.Property(e => e.MaPhongBan).HasColumnName("ma_phong_ban");
            entity.Property(e => e.TenChucVu).HasColumnName("ten_chuc_vu").HasMaxLength(100).IsRequired();
            entity.Property(e => e.NhomLuong).HasColumnName("nhom_luong").HasMaxLength(20);
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);
            entity.Property(e => e.CheDoLamViec).HasColumnName("che_do_lam_viec")
                .HasMaxLength(20).HasDefaultValue(ShiftWorkModes.XOAY_CA).IsRequired();

            entity.HasOne(e => e.PhongBan)
                .WithMany(p => p.ChucVus)
                .HasForeignKey(e => e.MaPhongBan)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 3. NHAN_VIEN
        modelBuilder.Entity<NhanVien>(entity =>
        {
            entity.ToTable("nhan_vien");
            entity.HasKey(e => e.MaNhanVien);
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.MaPhongBan).HasColumnName("ma_phong_ban");
            entity.Property(e => e.MaChucVu).HasColumnName("ma_chuc_vu");
            entity.Property(e => e.Ho).HasColumnName("ho").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Ten).HasColumnName("ten").HasMaxLength(50).IsRequired();
            entity.Property(e => e.IsProfileComplete).HasColumnName("is_profile_complete").HasDefaultValue(true).IsConcurrencyToken();
            entity.Property(e => e.NgaySinh).HasColumnName("ngay_sinh");
            entity.Property(e => e.GioiTinh).HasColumnName("gioi_tinh").HasMaxLength(10);
            entity.Property(e => e.DienThoai).HasColumnName("dien_thoai").HasMaxLength(20).IsRequired();
            entity.Property(e => e.EmailCongVu).HasColumnName("email").HasMaxLength(100).IsRequired();
            entity.Property(e => e.EmailCaNhan).HasColumnName("email_ca_nhan").HasMaxLength(100);
            entity.Property(e => e.DiaChi).HasColumnName("dia_chi").HasMaxLength(255);
            entity.Property(e => e.TrinhDo).HasColumnName("trinh_do").HasMaxLength(50).IsRequired();
            entity.Property(e => e.NgayVaoLam).HasColumnName("ngay_vao_lam").IsRequired(false).IsConcurrencyToken();
            entity.Property(e => e.NgayThoiViec).HasColumnName("ngay_thoi_viec");
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("DANG_LAM").IsRequired();
            entity.Property(e => e.SoNguoiPhuThuoc).HasColumnName("so_nguoi_phu_thuoc").HasDefaultValue(0).IsRequired();

            entity.Ignore(e => e.HoTen);
            entity.HasIndex(e => e.EmailCongVu).IsUnique();
            entity.HasIndex(e => new { e.Ten, e.Ho }).HasDatabaseName("idx_nhan_vien_ten");

            entity.HasOne(e => e.PhongBan)
                .WithMany(p => p.NhanViens)
                .HasForeignKey(e => e.MaPhongBan)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.ChucVu)
                .WithMany(c => c.NhanViens)
                .HasForeignKey(e => e.MaChucVu)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 4. HOP_DONG
        modelBuilder.Entity<HopDong>(entity =>
        {
            entity.ToTable("hop_dong");
            entity.HasKey(e => e.MaHopDong);
            entity.Property(e => e.MaHopDong).HasColumnName("ma_hop_dong");
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.SoHopDong).HasColumnName("so_hop_dong").HasMaxLength(50).IsRequired();
            entity.Property(e => e.LoaiHopDong).HasColumnName("loai_hop_dong").HasMaxLength(50).IsRequired();
            entity.Property(e => e.NgayBatDau).HasColumnName("ngay_bat_dau").IsRequired();
            entity.Property(e => e.NgayKetThuc).HasColumnName("ngay_ket_thuc");
            entity.Property(e => e.LuongCoBan).HasColumnName("luong_co_ban").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.LuongNgoaiKhung).HasColumnName("luong_ngoai_khung").HasDefaultValue(false).IsRequired();
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("HIEU_LUC").IsRequired();
            entity.Property(e => e.HinhThucHopDong).HasColumnName("hinh_thuc_hop_dong").HasMaxLength(50).HasDefaultValue("CHINH_THUC").IsRequired();
            entity.Property(e => e.LoaiChamDut).HasColumnName("loai_cham_dut").HasMaxLength(30);
            entity.Property(e => e.LyDoChamDut).HasColumnName("ly_do_cham_dut").HasMaxLength(500);
            entity.Property(e => e.MaChucVuKyKet).HasColumnName("ma_chuc_vu_ky_ket");
            entity.Property(e => e.MaPhongBanKyKet).HasColumnName("ma_phong_ban_ky_ket");
            entity.Property(e => e.TrinhDoKyKet).HasColumnName("trinh_do_ky_ket").HasMaxLength(50);
            entity.HasOne<ChucVu>().WithMany().HasForeignKey(e => e.MaChucVuKyKet).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PhongBan>().WithMany().HasForeignKey(e => e.MaPhongBanKyKet).OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => e.SoHopDong).IsUnique();

            entity.HasOne(e => e.NhanVien)
                .WithMany(n => n.HopDongs)
                .HasForeignKey(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<KhungLuongCapBac>(entity =>
        {
            entity.ToTable("khung_luong_cap_bac");
            entity.HasKey(e => e.MaKhungLuong);
            entity.Property(e => e.MaKhungLuong).HasColumnName("ma_khung_luong");
            entity.Property(e => e.NhomChucVu).HasColumnName("nhom_chuc_vu").HasMaxLength(20).IsRequired();
            entity.Property(e => e.TrinhDo).HasColumnName("trinh_do").HasMaxLength(20);
            entity.Property(e => e.ThamNienTuThang).HasColumnName("tham_nien_tu_thang");
            entity.Property(e => e.ThamNienDenThang).HasColumnName("tham_nien_den_thang");
            entity.Property(e => e.LuongToiThieu).HasColumnName("luong_toi_thieu").HasPrecision(15, 2);
            entity.Property(e => e.LuongToiDa).HasColumnName("luong_toi_da").HasPrecision(15, 2);
        });

        modelBuilder.Entity<PhuLucLuong>(entity =>
        {
            entity.ToTable("phu_luc_luong");
            entity.HasKey(e => e.MaPhuLuc);
            entity.Property(e => e.MaPhuLuc).HasColumnName("ma_phu_luc");
            entity.Property(e => e.MaHopDong).HasColumnName("ma_hop_dong");
            entity.Property(e => e.NgayHieuLuc).HasColumnName("ngay_hieu_luc");
            entity.Property(e => e.LuongCoBanMoi).HasColumnName("luong_co_ban_moi").HasPrecision(15, 2);
            entity.Property(e => e.LuongNgoaiKhung).HasColumnName("luong_ngoai_khung").HasDefaultValue(false).IsRequired();
            entity.Property(e => e.LyDo).HasColumnName("ly_do").IsRequired();
            entity.Property(e => e.NguoiTao).HasColumnName("nguoi_tao").HasMaxLength(100).IsRequired();
            entity.Property(e => e.TaoLuc).HasColumnName("tao_luc").HasDefaultValueSql("now()");
            entity.Property(e => e.MaChucVuMoi).HasColumnName("ma_chuc_vu_moi");
            entity.Property(e => e.MaPhongBanMoi).HasColumnName("ma_phong_ban_moi");
            entity.HasIndex(e => new { e.MaHopDong, e.NgayHieuLuc }).IsUnique();
            entity.HasOne(e => e.HopDong).WithMany(h => h.PhuLucLuongs).HasForeignKey(e => e.MaHopDong).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ChucVu>().WithMany().HasForeignKey(e => e.MaChucVuMoi).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PhongBan>().WithMany().HasForeignKey(e => e.MaPhongBanMoi).OnDelete(DeleteBehavior.Restrict);
        });

        // 5. VAI_TRO
        modelBuilder.Entity<VaiTro>(entity =>
        {
            entity.ToTable("vai_tro");
            entity.HasKey(e => e.MaVaiTro);
            entity.Property(e => e.MaVaiTro).HasColumnName("ma_vai_tro");
            entity.Property(e => e.TenVaiTro).HasColumnName("ten_vai_tro").HasMaxLength(50).IsRequired();
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);
            entity.HasIndex(e => e.TenVaiTro).IsUnique();
        });

        // 6. TAI_KHOAN
        modelBuilder.Entity<TaiKhoan>(entity =>
        {
            entity.ToTable("tai_khoan");
            entity.HasKey(e => e.MaTaiKhoan);
            entity.Property(e => e.MaTaiKhoan).HasColumnName("ma_tai_khoan");
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.MaVaiTro).HasColumnName("ma_vai_tro");
            entity.Property(e => e.TenDangNhap).HasColumnName("ten_dang_nhap").HasMaxLength(50).IsRequired();
            entity.Property(e => e.MatKhauBam).HasColumnName("mat_khau_bam").HasMaxLength(255).IsRequired();
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasDefaultValue(true);
            entity.Property(e => e.PhienHopLeSau).HasColumnName("phien_hop_le_sau");

            entity.HasIndex(e => e.TenDangNhap).IsUnique();
            entity.HasIndex(e => e.MaNhanVien).IsUnique();

            entity.HasOne(e => e.NhanVien)
                .WithOne(n => n.TaiKhoan)
                .HasForeignKey<TaiKhoan>(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VaiTro)
                .WithMany(v => v.TaiKhoans)
                .HasForeignKey(e => e.MaVaiTro)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 7. QUYEN
        modelBuilder.Entity<Quyen>(entity =>
        {
            entity.ToTable("quyen");
            entity.HasKey(e => e.MaQuyen);
            entity.Property(e => e.MaQuyen).HasColumnName("ma_quyen");
            entity.Property(e => e.MaQuyenCode).HasColumnName("ma_quyen_code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.TenQuyen).HasColumnName("ten_quyen").HasMaxLength(150).IsRequired();
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);
            entity.HasIndex(e => e.MaQuyenCode).IsUnique();
        });

        // 8. VAI_TRO_QUYEN
        modelBuilder.Entity<VaiTroQuyen>(entity =>
        {
            entity.ToTable("vai_tro_quyen");
            entity.HasKey(e => new { e.MaVaiTro, e.MaQuyen });
            entity.Property(e => e.MaVaiTro).HasColumnName("ma_vai_tro");
            entity.Property(e => e.MaQuyen).HasColumnName("ma_quyen");

            entity.HasOne(e => e.VaiTro)
                .WithMany(v => v.VaiTroQuyens)
                .HasForeignKey(e => e.MaVaiTro)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Quyen)
                .WithMany(q => q.VaiTroQuyens)
                .HasForeignKey(e => e.MaQuyen)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 9. CA_LAM_VIEC
        modelBuilder.Entity<CaLamViec>(entity =>
        {
            entity.ToTable("ca_lam_viec");
            entity.HasKey(e => e.MaCa);
            entity.Property(e => e.MaCa).HasColumnName("ma_ca");
            entity.Property(e => e.TenCa).HasColumnName("ten_ca").HasMaxLength(50).IsRequired();
            entity.Property(e => e.GioBatDau).HasColumnName("gio_bat_dau").IsRequired();
            entity.Property(e => e.GioKetThuc).HasColumnName("gio_ket_thuc").IsRequired();
            entity.Property(e => e.QuaDem).HasColumnName("qua_dem").HasDefaultValue(false);
            entity.Property(e => e.GioLamChuan).HasColumnName("gio_lam_chuan")
                .HasPrecision(4, 2).HasDefaultValue(8.00m);
            entity.Property(e => e.LoaiCa).HasColumnName("loai_ca")
                .HasMaxLength(20).HasDefaultValue(ShiftWorkModes.XOAY_CA).IsRequired();
            entity.HasIndex(e => e.TenCa).IsUnique();
        });

        // 10. PHAN_CA
        modelBuilder.Entity<PhanCa>(entity =>
        {
            entity.ToTable("phan_ca");
            entity.HasKey(e => e.MaPhanCa);
            entity.Property(e => e.MaPhanCa).HasColumnName("ma_phan_ca");
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.MaCa).HasColumnName("ma_ca");
            entity.Property(e => e.NgayLamViec).HasColumnName("ngay_lam_viec").IsRequired();
            entity.Property(e => e.BatDauDuKien).HasColumnName("bat_dau_du_kien").IsRequired();
            entity.Property(e => e.KetThucDuKien).HasColumnName("ket_thuc_du_kien").IsRequired();
            entity.Property(e => e.GioTangCaDuKien).HasColumnName("gio_tang_ca_du_kien").HasPrecision(4, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.GhiChuOt).HasColumnName("ghi_chu_ot").HasMaxLength(255);
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("DA_PHAN").IsRequired();

            entity.HasIndex(e => e.NgayLamViec).HasDatabaseName("idx_phan_ca_ngay_lam_viec");
            entity.HasIndex(e => new { e.MaNhanVien, e.NgayLamViec }).HasDatabaseName("idx_phan_ca_nhanvien_ngay");
            entity.HasIndex(e => new { e.MaCa, e.NgayLamViec }).HasDatabaseName("idx_phan_ca_ca_ngay");
            entity.HasIndex(e => new { e.TrangThai, e.NgayLamViec }).HasDatabaseName("idx_phan_ca_trang_thai_ngay");

            entity.HasOne(e => e.NhanVien)
                .WithMany(n => n.PhanCas)
                .HasForeignKey(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CaLamViec)
                .WithMany(c => c.PhanCas)
                .HasForeignKey(e => e.MaCa)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 11. CHAM_CONG
        modelBuilder.Entity<ChamCong>(entity =>
        {
            entity.ToTable("cham_cong");
            entity.HasKey(e => e.MaChamCong);
            entity.Property(e => e.MaChamCong).HasColumnName("ma_cham_cong");
            entity.Property(e => e.MaPhanCa).HasColumnName("ma_phan_ca");
            entity.Property(e => e.GioCheckIn).HasColumnName("gio_check_in");
            entity.Property(e => e.GioCheckOut).HasColumnName("gio_check_out");
            entity.Property(e => e.PhutDiTre).HasColumnName("phut_di_tre").HasDefaultValue(0);
            entity.Property(e => e.PhutVeSom).HasColumnName("phut_ve_som").HasDefaultValue(0);
            entity.Property(e => e.GioTangCaOt).HasColumnName("gio_tang_ca_ot").HasPrecision(4, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("DUNG_GIO").IsRequired();
            entity.Property(e => e.PhuongThucCheckIn).HasColumnName("phuong_thuc_checkin").HasMaxLength(20);
            entity.Property(e => e.ToaDoCheckIn).HasColumnName("toa_do_checkin").HasMaxLength(50);
            entity.Property(e => e.ThietBiCheckIn).HasColumnName("thiet_bi_checkin").HasMaxLength(100);

            entity.HasIndex(e => e.MaPhanCa).IsUnique();

            entity.HasOne(e => e.PhanCa)
                .WithOne(p => p.ChamCong)
                .HasForeignKey<ChamCong>(e => e.MaPhanCa)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 12. LOAI_DON
        modelBuilder.Entity<LoaiDon>(entity =>
        {
            entity.ToTable("loai_don");
            entity.HasKey(e => e.MaLoaiDon);
            entity.Property(e => e.MaLoaiDon).HasColumnName("ma_loai_don");
            entity.Property(e => e.TenLoaiDon).HasColumnName("ten_loai_don").HasMaxLength(100).IsRequired();
            entity.Property(e => e.CoHuongLuong).HasColumnName("co_huong_luong").HasDefaultValue(false);
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);
            entity.HasIndex(e => e.TenLoaiDon).IsUnique();
        });

        // 13. DON_TU
        modelBuilder.Entity<DonTu>(entity =>
        {
            entity.ToTable("don_tu");
            entity.HasKey(e => e.MaDon);
            entity.Property(e => e.MaDon).HasColumnName("ma_don");
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.MaLoaiDon).HasColumnName("ma_loai_don");
            entity.Property(e => e.MaNguoiDuyet).HasColumnName("ma_nguoi_duyet");
            entity.Property(e => e.TuNgay).HasColumnName("tu_ngay").IsRequired();
            entity.Property(e => e.DenNgay).HasColumnName("den_ngay").IsRequired();
            entity.Property(e => e.LyDo).HasColumnName("ly_do").IsRequired();
            entity.Property(e => e.NgayGui).HasColumnName("ngay_gui").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("CHO_DUYET").IsRequired();
            entity.Property(e => e.PhanHoiDuyet).HasColumnName("phan_hoi_duyet").HasMaxLength(255);
            entity.Property(e => e.NgayDuyet).HasColumnName("ngay_duyet");

            entity.HasOne(e => e.NhanVien)
                .WithMany(n => n.DonTus)
                .HasForeignKey(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.LoaiDon)
                .WithMany(l => l.DonTus)
                .HasForeignKey(e => e.MaLoaiDon)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.NguoiDuyet)
                .WithMany(n => n.DonTuDaDuyets)
                .HasForeignKey(e => e.MaNguoiDuyet)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // 14. KY_LUONG
        modelBuilder.Entity<KyLuong>(entity =>
        {
            entity.ToTable("ky_luong");
            entity.HasKey(e => e.MaKyLuong);
            entity.Property(e => e.MaKyLuong).HasColumnName("ma_ky_luong");
            entity.Property(e => e.Thang).HasColumnName("thang").IsRequired();
            entity.Property(e => e.Nam).HasColumnName("nam").IsRequired();
            entity.Property(e => e.TuNgay).HasColumnName("tu_ngay").IsRequired();
            entity.Property(e => e.DenNgay).HasColumnName("den_ngay").IsRequired();
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("MO").IsRequired();
            entity.Property(e => e.NgayPhatHanhNhap).HasColumnName("ngay_phat_hanh_nhap");
            entity.Property(e => e.NguoiPhatHanhNhap).HasColumnName("nguoi_phat_hanh_nhap").HasMaxLength(100);
            entity.Property(e => e.HanPhanHoiNhap).HasColumnName("han_phan_hoi_nhap");
            entity.Property(e => e.NgayGuiDuyet).HasColumnName("ngay_gui_duyet");
            entity.Property(e => e.NguoiGuiDuyet).HasColumnName("nguoi_gui_duyet").HasMaxLength(100);
            entity.Property(e => e.NgayDuyet).HasColumnName("ngay_duyet");
            entity.Property(e => e.NguoiDuyet).HasColumnName("nguoi_duyet").HasMaxLength(100);
            entity.Property(e => e.LyDoTuChoi).HasColumnName("ly_do_tu_choi");
            entity.Property(e => e.NgayKhoaSo).HasColumnName("ngay_khoa_so");
            entity.Property(e => e.NguoiKhoaSo).HasColumnName("nguoi_khoa_so").HasMaxLength(100);

            entity.HasIndex(e => new { e.Thang, e.Nam }).IsUnique();
        });

        // 15. CAU_HINH_KHOAN_LUONG
        modelBuilder.Entity<CauHinhKhoanLuong>(entity =>
        {
            entity.ToTable("cau_hinh_khoan_luong");
            entity.HasKey(e => e.MaKhoan);
            entity.Property(e => e.MaKhoan).HasColumnName("ma_khoan");
            entity.Property(e => e.TenKhoan).HasColumnName("ten_khoan").HasMaxLength(150).IsRequired();
            entity.Property(e => e.LoaiKhoan).HasColumnName("loai_khoan").HasMaxLength(30).IsRequired();
            entity.Property(e => e.GiaTriMacDinh).HasColumnName("gia_tri_mac_dinh").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);

            entity.HasIndex(e => e.TenKhoan).IsUnique();
        });

        // 16. PHIEU_LUONG
        modelBuilder.Entity<PhieuLuong>(entity =>
        {
            entity.ToTable("phieu_luong");
            entity.HasKey(e => e.MaPhieuLuong);
            entity.Property(e => e.MaPhieuLuong).HasColumnName("ma_phieu_luong");
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.MaKyLuong).HasColumnName("ma_ky_luong");
            entity.Property(e => e.LuongCoBan).HasColumnName("luong_co_ban").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.NgayCongThucTe).HasColumnName("ngay_cong_thuc_te").HasPrecision(4, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.TienLuongCong).HasColumnName("tien_luong_cong").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.TienTangCa).HasColumnName("tien_tang_ca").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.TongPhuCap).HasColumnName("tong_phu_cap").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.TongThuong).HasColumnName("tong_thuong").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.TongKhauTru).HasColumnName("tong_khau_tru").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.ThucNhan).HasColumnName("thuc_nhan").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("NHAP").IsRequired();

            entity.HasIndex(e => new { e.MaNhanVien, e.MaKyLuong }).IsUnique();

            entity.HasOne(e => e.NhanVien)
                .WithMany(n => n.PhieuLuongs)
                .HasForeignKey(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.KyLuong)
                .WithMany(k => k.PhieuLuongs)
                .HasForeignKey(e => e.MaKyLuong)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 17. CHI_TIET_PHIEU_LUONG (Bảng trung gian điều phối)
        modelBuilder.Entity<ChiTietPhieuLuong>(entity =>
        {
            entity.ToTable("chi_tiet_phieu_luong");
            entity.HasKey(e => e.MaChiTiet);
            entity.Property(e => e.MaChiTiet).HasColumnName("ma_chi_tiet");
            entity.Property(e => e.MaPhieuLuong).HasColumnName("ma_phieu_luong");
            entity.Property(e => e.MaKhoan).HasColumnName("ma_khoan");
            entity.Property(e => e.MaLoaiOt).HasColumnName("ma_loai_ot");
            entity.Property(e => e.MaPhuCap).HasColumnName("ma_phu_cap");
            entity.Property(e => e.MaKhoanTru).HasColumnName("ma_khoan_tru");
            entity.Property(e => e.TenKhoanLuu).HasColumnName("ten_khoan_luu").HasMaxLength(150).IsRequired();
            entity.Property(e => e.LoaiKhoanLuu).HasColumnName("loai_khoan_luu").HasMaxLength(30).IsRequired();
            entity.Property(e => e.LoaiKhoan).HasColumnName("loai_khoan").HasMaxLength(30);
            entity.Property(e => e.SoTien).HasColumnName("so_tien").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.GhiChu).HasColumnName("ghi_chu").HasMaxLength(255);

            entity.HasOne(e => e.PhieuLuong)
                .WithMany(p => p.ChiTietPhieuLuongs)
                .HasForeignKey(e => e.MaPhieuLuong)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CauHinhKhoanLuong)
                .WithMany(c => c.ChiTietPhieuLuongs)
                .HasForeignKey(e => e.MaKhoan)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.CauHinhTangCa)
                .WithMany(c => c.ChiTietPhieuLuongs)
                .HasForeignKey(e => e.MaLoaiOt)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.CauHinhPhuCap)
                .WithMany(c => c.ChiTietPhieuLuongs)
                .HasForeignKey(e => e.MaPhuCap)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.CauHinhKhauTru)
                .WithMany(c => c.ChiTietPhieuLuongs)
                .HasForeignKey(e => e.MaKhoanTru)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 18. CAU_HINH_TANG_CA
        modelBuilder.Entity<CauHinhTangCa>(entity =>
        {
            entity.ToTable("cau_hinh_tang_ca");
            entity.HasKey(e => e.MaLoaiOt);
            entity.Property(e => e.MaLoaiOt).HasColumnName("ma_loai_ot");
            entity.Property(e => e.TenLoaiOt).HasColumnName("ten_loai_ot").HasMaxLength(100).IsRequired();
            entity.Property(e => e.HeSo).HasColumnName("he_so").HasPrecision(4, 2).IsRequired();
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);

            entity.HasIndex(e => e.TenLoaiOt).IsUnique();
        });

        // 19. CAU_HINH_PHU_CAP
        modelBuilder.Entity<CauHinhPhuCap>(entity =>
        {
            entity.ToTable("cau_hinh_phu_cap");
            entity.HasKey(e => e.MaPhuCap);
            entity.Property(e => e.MaPhuCap).HasColumnName("ma_phu_cap");
            entity.Property(e => e.TenPhuCap).HasColumnName("ten_phu_cap").HasMaxLength(150).IsRequired();
            entity.Property(e => e.LoaiTinh).HasColumnName("loai_tinh").HasMaxLength(30).IsRequired();
            entity.Property(e => e.MucDinhMuc).HasColumnName("muc_dinh_muc").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.ChiuThueTncn).HasColumnName("chiu_thue_tncn").HasDefaultValue(false);
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);

            entity.HasIndex(e => e.TenPhuCap).IsUnique();
        });

        // 20. CAU_HINH_KHAU_TRU
        modelBuilder.Entity<CauHinhKhauTru>(entity =>
        {
            entity.ToTable("cau_hinh_khau_tru");
            entity.HasKey(e => e.MaKhoanTru);
            entity.Property(e => e.MaKhoanTru).HasColumnName("ma_khoan_tru");
            entity.Property(e => e.TenKhoanTru).HasColumnName("ten_khoan_tru").HasMaxLength(150).IsRequired();
            entity.Property(e => e.LoaiKhoanTru).HasColumnName("loai_khoan_tru").HasMaxLength(30).IsRequired();
            entity.Property(e => e.TyLeHoacDinhMuc).HasColumnName("ty_le_hoac_dinh_muc").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.MoTa).HasColumnName("mo_ta").HasMaxLength(255);

            entity.HasIndex(e => e.TenKhoanTru).IsUnique();
        });

        // 21. CHI_TIET_TRU_BAO_HIEM
        modelBuilder.Entity<ChiTietTruBaoHiem>(entity =>
        {
            entity.ToTable("chi_tiet_tru_bao_hiem");
            entity.HasKey(e => e.MaChiTietBh);
            entity.Property(e => e.MaChiTietBh).HasColumnName("ma_chi_tiet_bh");
            entity.Property(e => e.MaChiTiet).HasColumnName("ma_chi_tiet");
            entity.Property(e => e.LuongDongBaoHiem).HasColumnName("luong_dong_bao_hiem").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TyLeBhxh).HasColumnName("ty_le_bhxh").HasPrecision(5, 2).HasDefaultValue(8.00m);
            entity.Property(e => e.TienBhxh).HasColumnName("tien_bhxh").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TyLeBhyt).HasColumnName("ty_le_bhyt").HasPrecision(5, 2).HasDefaultValue(1.50m);
            entity.Property(e => e.TienBhyt).HasColumnName("tien_bhyt").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TyLeBhtn).HasColumnName("ty_le_bhtn").HasPrecision(5, 2).HasDefaultValue(1.00m);
            entity.Property(e => e.TienBhtn).HasColumnName("tien_bhtn").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TongBaoHiem).HasColumnName("tong_bao_hiem").HasPrecision(15, 2).IsRequired();

            entity.HasOne(e => e.ChiTietPhieuLuong)
                .WithMany(c => c.ChiTietTruBaoHiems)
                .HasForeignKey(e => e.MaChiTiet)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 22. CHI_TIET_TRU_THUE_TNCN
        modelBuilder.Entity<ChiTietTruThueTncn>(entity =>
        {
            entity.ToTable("chi_tiet_tru_thue_tncn");
            entity.HasKey(e => e.MaChiTietThue);
            entity.Property(e => e.MaChiTietThue).HasColumnName("ma_chi_tiet_thue");
            entity.Property(e => e.MaChiTiet).HasColumnName("ma_chi_tiet");
            entity.Property(e => e.ThuNhapChiuThue).HasColumnName("thu_nhap_chiu_thue").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.GiamTruBanThan).HasColumnName("giam_tru_ban_than").HasPrecision(15, 2).HasDefaultValue(15500000.00m);
            entity.Property(e => e.SoNguoiPhuThuoc).HasColumnName("so_nguoi_phu_thuoc").HasDefaultValue(0);
            entity.Property(e => e.GiamTruPhuThuoc).HasColumnName("giam_tru_phu_thuoc").HasPrecision(15, 2).HasDefaultValue(0.00m);
            entity.Property(e => e.ThuNhapTinhThue).HasColumnName("thu_nhap_tinh_thue").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TienThue).HasColumnName("tien_thue").HasPrecision(15, 2).IsRequired();

            entity.HasOne(e => e.ChiTietPhieuLuong)
                .WithMany(c => c.ChiTietTruThueTncns)
                .HasForeignKey(e => e.MaChiTiet)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 23. CHI_TIET_TRU_VI_PHAM_TAM_UNG
        modelBuilder.Entity<ChiTietTruViPhamTamUng>(entity =>
        {
            entity.ToTable("chi_tiet_tru_vi_pham_tam_ung");
            entity.HasKey(e => e.MaChiTietVp);
            entity.Property(e => e.MaChiTietVp).HasColumnName("ma_chi_tiet_vp");
            entity.Property(e => e.MaChiTiet).HasColumnName("ma_chi_tiet");
            entity.Property(e => e.LoaiTru).HasColumnName("loai_tru").HasMaxLength(30).IsRequired();
            entity.Property(e => e.SoPhutViPham).HasColumnName("so_phut_vi_pham").HasDefaultValue(0);
            entity.Property(e => e.SoTienTru).HasColumnName("so_tien_tru").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.LyDoChiTiet).HasColumnName("ly_do_chi_tiet").HasMaxLength(255).IsRequired();

            entity.HasOne(e => e.ChiTietPhieuLuong)
                .WithMany(c => c.ChiTietTruViPhamTamUngs)
                .HasForeignKey(e => e.MaChiTiet)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 24. NHAT_KY_QUAN_TRI
        modelBuilder.Entity<NhatKyQuanTri>(entity =>
        {
            entity.ToTable("nhat_ky_quan_tri");
            entity.HasKey(e => e.MaNhatKy);
            entity.Property(e => e.MaNhatKy).HasColumnName("ma_nhat_ky");
            entity.Property(e => e.MaTaiKhoanThucHien).HasColumnName("ma_tai_khoan_thuc_hien");
            entity.Property(e => e.MaTaiKhoanBiTacDong).HasColumnName("ma_tai_khoan_bi_tac_dong");
            entity.Property(e => e.TenNguoiThucHien).HasColumnName("ten_nguoi_thuc_hien").HasMaxLength(100).IsRequired();
            entity.Property(e => e.TenTaiKhoanBiTacDong).HasColumnName("ten_tai_khoan_bi_tac_dong").HasMaxLength(100).IsRequired();
            entity.Property(e => e.HanhDong).HasColumnName("hanh_dong").HasMaxLength(40).IsRequired();
            entity.Property(e => e.NoiDung).HasColumnName("noi_dung").HasMaxLength(500).IsRequired();
            entity.Property(e => e.GiaTriCu).HasColumnName("gia_tri_cu").HasMaxLength(1000);
            entity.Property(e => e.GiaTriMoi).HasColumnName("gia_tri_moi").HasMaxLength(1000);
            entity.Property(e => e.LyDo).HasColumnName("ly_do").HasMaxLength(500);
            entity.Property(e => e.DiaChiIp).HasColumnName("dia_chi_ip").HasMaxLength(64);
            entity.Property(e => e.ThoiGian).HasColumnName("thoi_gian").HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();

            entity.HasIndex(e => e.ThoiGian).HasDatabaseName("idx_nhat_ky_quan_tri_thoi_gian");
            entity.HasIndex(e => e.MaTaiKhoanBiTacDong).HasDatabaseName("idx_nhat_ky_quan_tri_tai_khoan");

            entity.HasOne<TaiKhoan>()
                .WithMany()
                .HasForeignKey(e => e.MaTaiKhoanThucHien)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne<TaiKhoan>()
                .WithMany()
                .HasForeignKey(e => e.MaTaiKhoanBiTacDong)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // 25. YEU_CAU_TAI_KHOAN (Bảng trung gian: HR duyệt HĐ → IT cấp tài khoản)
        modelBuilder.Entity<YeuCauTaiKhoan>(entity =>
        {
            entity.ToTable("yeu_cau_tai_khoan");
            entity.HasKey(e => e.MaYeuCau);
            entity.Property(e => e.MaYeuCau).HasColumnName("ma_yeu_cau");
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien");
            entity.Property(e => e.MaHopDong).HasColumnName("ma_hop_dong");
            entity.Property(e => e.TenDangNhap).HasColumnName("ten_dang_nhap").HasMaxLength(50).IsRequired();
            entity.Property(e => e.MaVaiTro).HasColumnName("ma_vai_tro");
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("CHO_IT").IsRequired();
            entity.Property(e => e.NgayGui).HasColumnName("ngay_gui").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.MaNguoiGui).HasColumnName("ma_nguoi_gui");
            entity.Property(e => e.MaNguoiXuLy).HasColumnName("ma_nguoi_xu_ly");
            entity.Property(e => e.TenNguoiXuLyDaXoa).HasColumnName("ten_nguoi_xu_ly_da_xoa").HasMaxLength(50);
            entity.Property(e => e.NgayXuLy).HasColumnName("ngay_xu_ly");
            entity.Property(e => e.GhiChuTuChoi).HasColumnName("ghi_chu_tu_choi").HasMaxLength(500);
            entity.Property(e => e.MaTaiKhoan).HasColumnName("ma_tai_khoan");

            // Index là index CÓ ĐIỀU KIỆN, không phải UNIQUE thuần: chỉ những yêu
            // cầu còn mở (CHO_IT/DANG_XU_LY) mới khoá trùng tên đăng nhập. Yêu
            // cầu đã TU_CHOI rồi gửi lại vẫn phải dùng được đúng tên cũ, nếu
            // khoá cứng thì nhân viên không bao giờ sửa nổi lỗi khiến mình bị
            // từ chối.
            entity.HasIndex(e => e.TenDangNhap)
                .IsUnique()
                .HasFilter("trang_thai IN ('CHO_IT','DANG_XU_LY')")
                .HasDatabaseName("uq_yeu_cau_ten_dang_nhap_dang_mo");

            // Index phục vụ màn hình "hộp thư của IT": yêu cầu đang chờ, cũ nhất
            // lên đầu.
            entity.HasIndex(e => e.NgayGui)
                .HasFilter("trang_thai IN ('CHO_IT','DANG_XU_LY')")
                .HasDatabaseName("idx_yeu_cau_tai_khoan_cho_it");

            entity.HasOne(e => e.NhanVien)
                .WithMany(n => n.YeuCauTaiKhoanCuaNhanVien)
                .HasForeignKey(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Cascade);

            // Xoá hợp đồng không được xoá lịch sử IT đã xử lý — nên SetNull chứ
            // không Cascade, và cột FK cho phép NULL.
            entity.HasOne(e => e.HopDong)
                .WithMany(h => h.YeuCauTaiKhoans)
                .HasForeignKey(e => e.MaHopDong)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.VaiTro)
                .WithMany(v => v.YeuCauTaiKhoans)
                .HasForeignKey(e => e.MaVaiTro)
                .OnDelete(DeleteBehavior.Restrict);

            // Người gửi là nhân viên HR. Restrict: xoá hồ sơ nhân viên không
            // được xoá luôn dấu vết ai đã duyệt hợp đồng rồi gửi yêu cầu.
            entity.HasOne(e => e.NguoiGui)
                .WithMany(n => n.YeuCauTaiKhoanDaGui)
                .HasForeignKey(e => e.MaNguoiGui)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.NguoiXuLy)
                .WithMany(t => t.YeuCauTaiKhoanDaXuLy)
                .HasForeignKey(e => e.MaNguoiXuLy)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.TaiKhoanDuocCap)
                .WithMany(t => t.YeuCauTaiKhoanDuocTao)
                .HasForeignKey(e => e.MaTaiKhoan)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // 26. YEU_CAU_DOI_CA (PRD 3.4)
        // Ba khoá ngoại cùng trỏ về NHAN_VIEN nên bắt buộc phải khai báo tường minh;
        // để EF tự suy luận sẽ báo lỗi vì không biết navigation nào ứng với cột nào.
        modelBuilder.Entity<YeuCauDoiCa>(entity =>
        {
            entity.ToTable("yeu_cau_doi_ca");
            entity.HasKey(e => e.MaYeuCau);
            entity.Property(e => e.MaYeuCau).HasColumnName("ma_yeu_cau");
            entity.Property(e => e.MaPhanCaGui).HasColumnName("ma_phan_ca_gui").IsRequired();
            entity.Property(e => e.MaPhanCaNhan).HasColumnName("ma_phan_ca_nhan").IsRequired();
            entity.Property(e => e.MaNhanVienGui).HasColumnName("ma_nhan_vien_gui").IsRequired();
            entity.Property(e => e.MaNhanVienNhan).HasColumnName("ma_nhan_vien_nhan").IsRequired();
            entity.Property(e => e.LyDo).HasColumnName("ly_do").HasMaxLength(500).IsRequired();
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(20).HasDefaultValue("CHO_NGUOI_NHAN").IsRequired();
            entity.Property(e => e.BenTuChoi).HasColumnName("ben_tu_choi").HasMaxLength(20);
            entity.Property(e => e.PhanHoiNguoiNhan).HasColumnName("phan_hoi_nguoi_nhan").HasMaxLength(500);
            entity.Property(e => e.NgayNguoiNhanPhanHoi).HasColumnName("ngay_nguoi_nhan_phan_hoi");
            entity.Property(e => e.MaNguoiDuyet).HasColumnName("ma_nguoi_duyet");
            entity.Property(e => e.NgayGui).HasColumnName("ngay_gui").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.NgayDuyet).HasColumnName("ngay_duyet");
            entity.Property(e => e.PhanHoiDuyet).HasColumnName("phan_hoi_duyet").HasMaxLength(500);

            entity.HasOne(e => e.PhanCaGui)
                .WithMany(p => p.YeuCauDoiCaGui)
                .HasForeignKey(e => e.MaPhanCaGui)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.PhanCaNhan)
                .WithMany(p => p.YeuCauDoiCaNhan)
                .HasForeignKey(e => e.MaPhanCaNhan)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.NhanVienGui)
                .WithMany(n => n.YeuCauDoiCaDaGui)
                .HasForeignKey(e => e.MaNhanVienGui)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.NhanVienNhan)
                .WithMany(n => n.YeuCauDoiCaDaNhan)
                .HasForeignKey(e => e.MaNhanVienNhan)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.NguoiDuyet)
                .WithMany(n => n.YeuCauDoiCaDaDuyet)
                .HasForeignKey(e => e.MaNguoiDuyet)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // 27. DINH_BIEN_CA (PRD 3.5)
        modelBuilder.Entity<DinhBienCa>(entity =>
        {
            entity.ToTable("dinh_bien_ca");
            entity.HasKey(e => e.MaDinhBien);
            entity.Property(e => e.MaDinhBien).HasColumnName("ma_dinh_bien");
            entity.Property(e => e.MaCa).HasColumnName("ma_ca").IsRequired();
            entity.Property(e => e.MaChucVu).HasColumnName("ma_chuc_vu").IsRequired();
            entity.Property(e => e.MaPhongBan).HasColumnName("ma_phong_ban");
            entity.Property(e => e.SoNguoiToiThieu).HasColumnName("so_nguoi_toi_thieu").HasDefaultValue(1).IsRequired();

            // Khoá nghiệp vụ ba chiều: mỗi (ca, chức vụ, bộ phận) đúng một dòng.
            // Hai dòng cho cùng một bộ ba là dữ liệu mâu thuẫn, không biết lấy số nào.
            // Cột bộ phận nullable nên Postgres mặc định coi mọi NULL là khác nhau —
            // phải chỉ định NULLS NOT DISTINCT để hai dòng "dùng chung" của cùng một
            // cặp (ca, chức vụ) cũng bị chặn, đúng ý đồ thiết kế.
            entity.HasIndex(e => new { e.MaCa, e.MaChucVu, e.MaPhongBan })
                .IsUnique()
                .AreNullsDistinct(false)
                .HasDatabaseName("uq_dinh_bien_ca_ca_chuc_vu_phong_ban");

            entity.HasOne(e => e.CaLamViec)
                .WithMany(c => c.DinhBienCas)
                .HasForeignKey(e => e.MaCa)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ChucVu)
                .WithMany(c => c.DinhBienCas)
                .HasForeignKey(e => e.MaChucVu)
                .OnDelete(DeleteBehavior.Cascade);

            // Bộ phận NULL là "dùng chung mọi bộ phận" nên phải xoá theo khi bộ phận bị
            // xoá, để không còn dòng định biên trỏ vào mã bộ phận đã mất.
            entity.HasOne(e => e.PhongBan)
                .WithMany()
                .HasForeignKey(e => e.MaPhongBan)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 27b. DINH_BIEN_NGAY (PRD 3.5 — định biên riêng theo từng ngày)
        modelBuilder.Entity<DinhBienNgay>(entity =>
        {
            entity.ToTable("dinh_bien_ngay");
            entity.HasKey(e => e.MaDinhBienNgay);
            entity.Property(e => e.MaDinhBienNgay).HasColumnName("ma_dinh_bien_ngay");
            entity.Property(e => e.Ngay).HasColumnName("ngay").IsRequired();
            entity.Property(e => e.MaCa).HasColumnName("ma_ca").IsRequired();
            entity.Property(e => e.MaChucVu).HasColumnName("ma_chuc_vu").IsRequired();
            entity.Property(e => e.MaPhongBan).HasColumnName("ma_phong_ban");
            entity.Property(e => e.SoNguoiToiThieu).HasColumnName("so_nguoi_toi_thieu").HasDefaultValue(1).IsRequired();

            // Mỗi (ngày, ca, chức vụ, bộ phận) đúng một dòng. Hai dòng cho cùng một ô
            // là dữ liệu mâu thuẫn — khi đối chiếu không biết lấy số nào. Bộ phận
            // nullable nên cần NULLS NOT DISTINCT như bảng mức nền.
            entity.HasIndex(e => new { e.Ngay, e.MaCa, e.MaChucVu, e.MaPhongBan })
                .IsUnique()
                .AreNullsDistinct(false)
                .HasDatabaseName("uq_dinh_bien_ngay_duy_nhat");

            entity.HasOne(e => e.CaLamViec)
                .WithMany(c => c.DinhBienNgays)
                .HasForeignKey(e => e.MaCa)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ChucVu)
                .WithMany(c => c.DinhBienNgays)
                .HasForeignKey(e => e.MaChucVu)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.PhongBan)
                .WithMany()
                .HasForeignKey(e => e.MaPhongBan)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 28. GIAI_TRINH_CHAM_CONG (PRD 4.5)
        modelBuilder.Entity<GiaiTrinhChamCong>(entity =>
        {
            entity.ToTable("giai_trinh_cham_cong");
            entity.HasKey(e => e.MaGiaiTrinh);
            entity.Property(e => e.MaGiaiTrinh).HasColumnName("ma_giai_trinh");
            entity.Property(e => e.MaPhanCa).HasColumnName("ma_phan_ca").IsRequired();
            entity.Property(e => e.MaNhanVien).HasColumnName("ma_nhan_vien").IsRequired();
            entity.Property(e => e.GioDeXuatVao).HasColumnName("gio_de_xuat_vao");
            entity.Property(e => e.GioDeXuatRa).HasColumnName("gio_de_xuat_ra");
            entity.Property(e => e.LyDo).HasColumnName("ly_do").HasMaxLength(500).IsRequired();
            entity.Property(e => e.MinhChung).HasColumnName("minh_chung").HasMaxLength(500);
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(20).HasDefaultValue("CHO_QUAN_LY").IsRequired();
            entity.Property(e => e.MaQuanLyXacMinh).HasColumnName("ma_quan_ly_xac_minh");
            entity.Property(e => e.NgayQuanLyXacMinh).HasColumnName("ngay_quan_ly_xac_minh");
            entity.Property(e => e.YKienQuanLy).HasColumnName("y_kien_quan_ly").HasMaxLength(500);
            entity.Property(e => e.MaHrXacNhan).HasColumnName("ma_hr_xac_nhan");
            entity.Property(e => e.NgayHrXacNhan).HasColumnName("ngay_hr_xac_nhan");
            entity.Property(e => e.YKienHr).HasColumnName("y_kien_hr").HasMaxLength(500);
            entity.Property(e => e.NgayGui).HasColumnName("ngay_gui").HasDefaultValueSql("CURRENT_TIMESTAMP");

            // Mỗi ca chỉ nộp một giải trình đang mở — sau khi HR duyệt hoặc từ chối
            // người dùng mới nộp lại được. Chặn bằng index có điều kiện để không
            // vướng các giải trình cũ đã đóng.
            entity.HasIndex(e => e.MaPhanCa)
                .HasDatabaseName("uq_giai_trinh_dang_mo")
                .IsUnique()
                .HasFilter("trang_thai IN ('CHO_QUAN_LY', 'CHO_HR')");

            entity.HasOne(e => e.PhanCa)
                .WithMany()
                .HasForeignKey(e => e.MaPhanCa)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.NhanVien)
                .WithMany(n => n.GiaiTrinhChamCongDaGui)
                .HasForeignKey(e => e.MaNhanVien)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.QuanLyXacMinh)
                .WithMany(n => n.GiaiTrinhQuanLyXacMinh)
                .HasForeignKey(e => e.MaQuanLyXacMinh)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.HrXacNhan)
                .WithMany(n => n.GiaiTrinhHrXacNhan)
                .HasForeignKey(e => e.MaHrXacNhan)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Bổ sung theo PRD 10.4 / TSK-24: Kế hoạch ngân sách lương được phê duyệt
        modelBuilder.Entity<NganSachLuong>(entity =>
        {
            entity.ToTable("ngan_sach_luong");
            entity.HasKey(e => e.MaNganSach);
            entity.Property(e => e.MaNganSach).HasColumnName("ma_ngan_sach");
            entity.Property(e => e.Version).HasColumnName("version").HasDefaultValue(1L).IsConcurrencyToken();
            entity.Property(e => e.Nam).HasColumnName("nam").IsRequired();
            entity.Property(e => e.Thang).HasColumnName("thang");
            entity.Property(e => e.MaPhongBan).HasColumnName("ma_phong_ban");
            entity.Property(e => e.SoTienNganSach).HasColumnName("so_tien_ngan_sach").HasPrecision(15, 2).IsRequired();
            entity.Property(e => e.TrangThai).HasColumnName("trang_thai").HasMaxLength(30).HasDefaultValue("DRAFT").IsRequired();
            entity.Property(e => e.NguoiTao).HasColumnName("nguoi_tao");
            entity.Property(e => e.NgayTao).HasColumnName("ngay_tao").HasDefaultValueSql("now()");
            entity.Property(e => e.NguoiDuyet).HasColumnName("nguoi_duyet");
            entity.Property(e => e.NgayDuyet).HasColumnName("ngay_duyet");
            entity.Property(e => e.GhiChu).HasColumnName("ghi_chu");

            entity.HasOne(e => e.PhongBan)
                .WithMany()
                .HasForeignKey(e => e.MaPhongBan)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.NhanVienDuyet)
                .WithMany()
                .HasForeignKey(e => e.NguoiDuyet)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Lịch ngày lễ Dương/Âm & nghỉ bù (dùng chung Phân ca, Sự kiện và Tính lương)
        modelBuilder.Entity<LichNgayLe>(entity =>
        {
            entity.ToTable("lich_ngay_le");
            entity.HasKey(e => e.MaNgayLe);
            entity.Property(e => e.MaNgayLe).HasColumnName("ma_ngay_le");
            entity.Property(e => e.Ngay).HasColumnName("ngay").IsRequired();
            entity.Property(e => e.TenNgayLe).HasColumnName("ten_ngay_le").HasMaxLength(150).IsRequired();
            entity.Property(e => e.LoaiNgay).HasColumnName("loai_ngay").HasMaxLength(30).HasDefaultValue(HolidayTypes.LE_CHINH_THUC).IsRequired();
            entity.Property(e => e.PhamViApDung).HasColumnName("pham_vi_ap_dung").HasMaxLength(30).HasDefaultValue(HolidayScopes.TOAN_CONG_TY).IsRequired();
            entity.Property(e => e.HeLich).HasColumnName("he_lich").HasMaxLength(20).HasDefaultValue(HolidayCalendarSystems.DUONG_LICH).IsRequired();
            entity.Property(e => e.ApDungHeSoLe).HasColumnName("ap_dung_he_so_le").HasDefaultValue(true).IsRequired();
            entity.Property(e => e.TuDongSinh).HasColumnName("tu_dong_sinh").HasDefaultValue(false).IsRequired();
            entity.Property(e => e.DangHieuLuc).HasColumnName("dang_hieu_luc").HasDefaultValue(true).IsRequired();
            entity.Property(e => e.GhiChu).HasColumnName("ghi_chu").HasMaxLength(500);
            entity.Property(e => e.CapNhatLuc).HasColumnName("cap_nhat_luc").HasDefaultValueSql("now()").IsRequired();

            entity.HasIndex(e => e.Ngay).IsUnique();
        });
    }
}
