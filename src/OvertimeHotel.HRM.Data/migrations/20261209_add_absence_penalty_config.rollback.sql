-- Rollback cho 20261209_add_absence_penalty_config.sql
DELETE FROM public.cau_hinh_khau_tru
WHERE ma_khoan_tru = 7
  AND ten_khoan_tru = 'Phạt vi phạm bỏ ca không phép';
