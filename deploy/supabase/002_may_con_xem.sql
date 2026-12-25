-- Kho Lạnh: database dự phòng, bước 2 — máy con tự nhận dữ liệu từ bản sao khi máy chủ tắt. Chạy SAU 001_du_phong.sql.
-- Máy con chỉ dùng bản sao khi máy chủ đã chép ĐỦ trong nhiệm kỳ hiện tại (ky_xong = nhiem_ky) và biết chép tới số thứ tự nào (seq).

alter table kl.may add column ky_xong bigint, add column seq bigint;

-- Thay kl_day (giữ kl_day cho app 1.489): thêm p_seq = số thứ tự của máy chủ mà bản sao đã có đủ khi p_xong.
create function public.kl_chep(p_ma text, p_pc text, p_nhiem_ky bigint, p_bang jsonb, p_xong boolean, p_seq bigint) returns integer
language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if p_seq is null then raise exception 'KL_THIEU'; end if;
    n := public.kl_day(p_ma, p_pc, p_nhiem_ky, p_bang, p_xong);
    if p_xong then update kl.may set ky_xong = p_nhiem_ky, seq = p_seq where id = 1; end if;
    return n;
end $$;

-- Máy con hỏi trước khi tải. Giờ trả về là mili giây UTC.
create function public.kl_trang_thai(p_ma text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare r kl.may;
begin
    r := kl.kiem(p_ma);
    return jsonb_build_object('ky', r.nhiem_ky, 'ky_xong', r.ky_xong, 'seq', r.seq,
        'nhip', floor(extract(epoch from r.nhip) * 1000)::bigint, 'dong_bo', floor(extract(epoch from r.dong_bo) * 1000)::bigint);
end $$;

revoke all on function public.kl_chep(text, text, bigint, jsonb, boolean, bigint), public.kl_trang_thai(text) from public, authenticated;
grant execute on function public.kl_chep(text, text, bigint, jsonb, boolean, bigint), public.kl_trang_thai(text) to anon;
