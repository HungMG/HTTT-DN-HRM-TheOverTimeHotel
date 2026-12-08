-- ====================================================================================
-- MIGRATION: 20261209_add_absence_penalty_config.sql
-- Mục đích: Đưa định mức phạt bỏ ca không phép (200.000đ/ca) vào bảng cau_hinh_khau_tru
--           để HR/Admin cấu hình động thay vì chỉ dùng hằng số trong code.
-- ====================================================================================

INSERT INTO public.cau_hinh_khau_tru (ma_khoan_tru, ten_khoan_tru, loai_khoan_tru, ty_le_hoac_dinh_muc, mo_ta)
SELECT 7,
       'Phạt vi phạm bỏ ca không phép',
       'VI_PHAM',
       200000.00,
       'Định mức phạt cố định 200.000 đ cho mỗi ca bỏ làm không phép (không tính ngày công)'
WHERE NOT EXISTS (
    SELECT 1
    FROM public.cau_hinh_khau_tru
    WHERE ma_khoan_tru = 7
       OR ten_khoan_tru ILIKE '%bỏ ca%'
);

SELECT setval(
    pg_get_serial_sequence('public.cau_hinh_khau_tru', 'ma_khoan_tru'),
    GREATEST(COALESCE((SELECT MAX(ma_khoan_tru) FROM public.cau_hinh_khau_tru), 1), 7)
);
