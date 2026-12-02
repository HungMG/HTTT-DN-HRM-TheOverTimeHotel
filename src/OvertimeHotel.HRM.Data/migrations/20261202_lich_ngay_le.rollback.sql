-- Rollback for 20261202_lich_ngay_le.sql
BEGIN;

DROP TABLE IF EXISTS public.lich_ngay_le;
NOTIFY pgrst, 'reload schema';

COMMIT;
