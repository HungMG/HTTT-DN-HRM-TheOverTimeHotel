-- Deploy with the matching Web Admin code, after 20261117_it_head_direct_grant.sql.
BEGIN;
ALTER TABLE public.tai_khoan
 ADD COLUMN ma_phu_luc_cap_quyen_it bigint REFERENCES public.phu_luc_luong(ma_phu_luc) ON DELETE RESTRICT,
 ADD COLUMN ma_nguoi_cap_quyen_it integer REFERENCES public.tai_khoan(ma_tai_khoan) ON DELETE SET NULL,
 ADD COLUMN thoi_gian_cap_quyen_it timestamptz;

-- A non-null grant time distinguishes an existing grandfathered grant with no
-- appointment amendment from an account that has never been granted access.
UPDATE public.tai_khoan t SET
 ma_phu_luc_cap_quyen_it=g.ma_phu_luc,
 ma_nguoi_cap_quyen_it=g.ma_nguoi_cap,
 thoi_gian_cap_quyen_it=g.thoi_gian_cap
FROM public.it_head_grant g WHERE t.ma_nhan_vien=g.ma_nhan_vien;

CREATE OR REPLACE FUNCTION public.hrm_it_head_access(p_employee integer) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,public AS $$
 SELECT EXISTS(SELECT 1 FROM public.nhan_vien n JOIN public.tai_khoan t USING(ma_nhan_vien)
  JOIN public.vai_tro v USING(ma_vai_tro)
  WHERE n.ma_nhan_vien=p_employee AND n.trang_thai='DANG_LAM' AND n.ma_chuc_vu=2
   AND t.trang_thai AND v.ten_vai_tro='IT' AND t.thoi_gian_cap_quyen_it IS NOT NULL
   AND t.ma_phu_luc_cap_quyen_it IS NOT DISTINCT FROM public.hrm_it_head_position_event(p_employee))
$$;

-- Table-level UPDATE privileges also apply to new columns. Guard them even if
-- an existing deployment grants authenticated users access to other columns.
CREATE FUNCTION public.hrm_protect_it_head_grant_columns() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog,public AS $$
BEGIN
 IF current_user IN ('anon', 'authenticated') AND
    (NEW.ma_phu_luc_cap_quyen_it IS DISTINCT FROM CASE WHEN TG_OP='UPDATE' THEN OLD.ma_phu_luc_cap_quyen_it ELSE NULL END
     OR NEW.ma_nguoi_cap_quyen_it IS DISTINCT FROM CASE WHEN TG_OP='UPDATE' THEN OLD.ma_nguoi_cap_quyen_it ELSE NULL END
     OR NEW.thoi_gian_cap_quyen_it IS DISTINCT FROM CASE WHEN TG_OP='UPDATE' THEN OLD.thoi_gian_cap_quyen_it ELSE NULL END) THEN
  RAISE EXCEPTION 'Cannot modify IT head grant columns' USING ERRCODE='42501';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER hrm_protect_it_head_grant_columns BEFORE INSERT OR UPDATE ON public.tai_khoan
 FOR EACH ROW EXECUTE FUNCTION public.hrm_protect_it_head_grant_columns();

DROP TABLE public.it_head_grant;
NOTIFY pgrst, 'reload schema';
COMMIT;
