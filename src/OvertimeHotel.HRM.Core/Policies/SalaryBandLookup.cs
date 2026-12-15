using System.Text;
using OvertimeHotel.HRM.Core.Models;

namespace OvertimeHotel.HRM.Core.Policies;

/// <summary>Matches salary grades without changing the employee's recorded qualification.</summary>
public static class SalaryBandLookup
{
    public static string? EducationGrade(string? education)
    {
        var value = education?.Trim().Normalize(NormalizationForm.FormC);
        if (string.IsNullOrEmpty(value)) return null;
        // Only explicit degree prefixes qualify. Do not infer a degree from certificates,
        // job titles or unsupported higher qualifications.
        foreach (var grade in new[] { "Trung cấp", "Cao đẳng", "Đại học" })
            if (string.Equals(value, grade, StringComparison.OrdinalIgnoreCase)
                || value.StartsWith(grade + " ", StringComparison.OrdinalIgnoreCase)) return grade;
        return null;
    }

    public static KhungLuongCapBac? Find(IEnumerable<KhungLuongCapBac> bands, string? group, string? education, int tenureMonths)
    {
        if (group == null || tenureMonths < 0) return null;
        var grade = EducationGrade(education);
        return bands.SingleOrDefault(x => x.NhomChucVu == group &&
            (group != "NHAN_VIEN" || (grade != null && x.TrinhDo == grade)) &&
            (x.ThamNienTuThang == null || x.ThamNienTuThang <= tenureMonths) &&
            (x.ThamNienDenThang == null || tenureMonths < x.ThamNienDenThang));
    }

    public const decimal MaxSalaryAmount = 1_000_000_000m;

    public sealed record SalaryBandValidationError(int? BandId, string Message);

    public static IReadOnlyList<SalaryBandValidationError> ValidateBands(IReadOnlyList<KhungLuongCapBac> bands)
    {
        var errors = new List<SalaryBandValidationError>();
        if (bands.Count == 0)
        {
            errors.Add(new(null, "Chưa có dữ liệu khung lương cấp bậc."));
            return errors;
        }

        foreach (var b in bands)
        {
            if (b.LuongToiThieu <= 0)
                errors.Add(new(b.MaKhungLuong, "Lương tối thiểu phải lớn hơn 0."));
            if (b.LuongToiDa < b.LuongToiThieu)
                errors.Add(new(b.MaKhungLuong, "Lương tối đa phải lớn hơn hoặc bằng lương tối thiểu."));
            if (b.LuongToiThieu > MaxSalaryAmount || b.LuongToiDa > MaxSalaryAmount)
                errors.Add(new(b.MaKhungLuong, "Mức lương không được vượt quá 1.000.000.000 đ/tháng."));
            if (decimal.Truncate(b.LuongToiThieu) != b.LuongToiThieu || decimal.Truncate(b.LuongToiDa) != b.LuongToiDa)
                errors.Add(new(b.MaKhungLuong, "Mức lương phải là số nguyên VNĐ."));
        }

        static string TenureLabel(int? months) => months switch
        {
            0 => "Dưới 1 năm",
            12 => "Từ 1 đến dưới 3 năm",
            36 => "Từ 3 năm trở lên",
            _ => "Không phân theo thâm niên"
        };

        // 1. Thâm niên cao hơn không được thấp hơn thâm niên trước đó trong cùng nhóm & trình độ.
        foreach (var group in bands.Where(x => x.ThamNienTuThang.HasValue).GroupBy(x => (x.NhomChucVu, x.TrinhDo)))
        {
            var ordered = group.OrderBy(x => x.ThamNienTuThang).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1];
                var next = ordered[i];
                if (next.LuongToiThieu < prev.LuongToiThieu || next.LuongToiDa < prev.LuongToiDa)
                    errors.Add(new(next.MaKhungLuong,
                        $"Mức tối thiểu và tối đa của bậc {TenureLabel(next.ThamNienTuThang)} không được thấp hơn bậc {TenureLabel(prev.ThamNienTuThang)}."));
            }
        }

        // 2. Trong nhóm Nhân viên cùng mốc thâm niên: Trung cấp <= Cao đẳng <= Đại học.
        var nvBands = bands.Where(x => x.NhomChucVu == "NHAN_VIEN" && x.ThamNienTuThang.HasValue).ToList();
        foreach (var tier in nvBands.GroupBy(x => x.ThamNienTuThang!.Value))
        {
            var tc = tier.FirstOrDefault(x => x.TrinhDo == "Trung cấp");
            var cd = tier.FirstOrDefault(x => x.TrinhDo == "Cao đẳng");
            var dh = tier.FirstOrDefault(x => x.TrinhDo == "Đại học");
            var label = TenureLabel(tier.Key);

            if (tc != null && cd != null && (tc.LuongToiThieu > cd.LuongToiThieu || tc.LuongToiDa > cd.LuongToiDa))
                errors.Add(new(tc.MaKhungLuong, $"{label}: khung lương trình độ Trung cấp không được cao hơn Cao đẳng."));
            if (cd != null && dh != null && (cd.LuongToiThieu > dh.LuongToiThieu || cd.LuongToiDa > dh.LuongToiDa))
                errors.Add(new(cd.MaKhungLuong, $"{label}: khung lương trình độ Cao đẳng không được cao hơn Đại học."));
        }

        // 3. Nhóm Quản lý >= Nhân viên (Đại học) ở cùng mốc thâm niên, và mọi bậc Nhân viên <= Quản lý (Dưới 1 năm).
        var qlBands = bands.Where(x => x.NhomChucVu == "QUAN_LY" && x.ThamNienTuThang.HasValue).ToList();
        var qlEntry = qlBands.OrderBy(x => x.ThamNienTuThang).FirstOrDefault();
        foreach (var ql in qlBands)
        {
            var dh = nvBands.FirstOrDefault(x => x.ThamNienTuThang == ql.ThamNienTuThang && x.TrinhDo == "Đại học");
            if (dh != null && (ql.LuongToiThieu < dh.LuongToiThieu || ql.LuongToiDa < dh.LuongToiDa))
                errors.Add(new(ql.MaKhungLuong,
                    $"{TenureLabel(ql.ThamNienTuThang)}: khung lương Quản lý không được thấp hơn Nhân viên Đại học."));
        }
        if (qlEntry != null)
        {
            foreach (var nv in nvBands.Where(x => x.LuongToiThieu > qlEntry.LuongToiThieu || x.LuongToiDa > qlEntry.LuongToiDa))
                errors.Add(new(nv.MaKhungLuong,
                    $"Khung lương Nhân viên ({nv.TrinhDo}, {TenureLabel(nv.ThamNienTuThang)}) không được cao hơn Quản lý ({TenureLabel(qlEntry.ThamNienTuThang)})."));
        }

        // 4. Tổng Giám Đốc >= mức cao nhất của Quản lý (bảo vệ trần fallback khi thỏa thuận ngoài khung).
        var gm = bands.FirstOrDefault(x => x.NhomChucVu == "TONG_GIAM_DOC");
        if (gm != null && qlBands.Count > 0)
        {
            var maxQlMin = qlBands.Max(x => x.LuongToiThieu);
            var maxQlMax = qlBands.Max(x => x.LuongToiDa);
            if (gm.LuongToiThieu < maxQlMin || gm.LuongToiDa < maxQlMax)
                errors.Add(new(gm.MaKhungLuong, "Khung lương Tổng Giám Đốc không được thấp hơn mức cao nhất của nhóm Quản lý."));
        }

        return errors;
    }
}
