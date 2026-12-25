-- Kho Lạnh: database dự phòng, bước 3 (PC 1.491) — máy con được phép thì LƯU được khi máy chủ tắt.
-- Chạy sau 002_may_con_xem.sql. Chỉ thêm cột / bảng / hàm: máy còn ở 1.490 vẫn chạy như cũ.
-- Phần sửa ban đêm nằm ở bảng riêng kl.dem, KHÔNG đụng bản sao của máy chủ (kl.bang). Máy chủ bật lại thì gộp về rồi mới xóa ở đây.

alter table kl.may add column dong boolean not null default false,   -- máy chủ báo đã thoát app
                   add column dem_so bigint not null default 0;      -- tăng mỗi lần kl.dem đổi, không bao giờ lùi

create table kl.dem (
    ma     text primary key check (ma ~ '^[0-9a-f]{64}$'),
    ver    bigint not null,                    -- = dem_so lúc ghi
    goc    bytea,                              -- khối của máy chủ lúc bắt đầu sửa đêm (null = máy chủ chưa có bảng này)
    data   bytea not null,
    luc    timestamptz not null default now()
);
alter table kl.dem enable row level security;
revoke all on kl.dem from public;

create or replace function public.kl_may_chu(p_ma text, p_pc text, p_nhiem_ky bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare r kl.may;
begin
    if length(coalesce(p_ma, '')) < 40 or length(coalesce(p_pc, '')) < 8 or p_nhiem_ky is null then raise exception 'KL_THIEU'; end if;
    insert into kl.may(id, ma_bam, pc, nhiem_ky) values (1, sha256(convert_to(p_ma, 'UTF8')), p_pc, p_nhiem_ky) on conflict (id) do nothing;
    perform kl.kiem(p_ma);
    update kl.may set pc = p_pc, nhiem_ky = p_nhiem_ky, nhip = now(), dong = false
     where id = 1 and (pc = p_pc or p_nhiem_ky > nhiem_ky) returning * into r;
    if r.id is null then raise exception 'KL_MAY_KHAC'; end if;
    return jsonb_build_object('nhip', r.nhip, 'dong_bo', r.dong_bo, 'so_bang', (select count(*) from kl.bang),
        'dung_luong', pg_database_size(current_database()), 'dem', (select count(*) from kl.dem));
end $$;

create or replace function public.kl_chep(p_ma text, p_pc text, p_nhiem_ky bigint, p_bang jsonb, p_xong boolean, p_seq bigint) returns integer
language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if p_seq is null then raise exception 'KL_THIEU'; end if;
    n := public.kl_day(p_ma, p_pc, p_nhiem_ky, p_bang, p_xong);
    update kl.may set dong = false, ky_xong = case when p_xong then p_nhiem_ky else ky_xong end, seq = case when p_xong then p_seq else seq end where id = 1;
    return n;
end $$;

create or replace function public.kl_trang_thai(p_ma text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare r kl.may;
begin
    r := kl.kiem(p_ma);
    return jsonb_build_object('ky', r.nhiem_ky, 'ky_xong', r.ky_xong, 'seq', r.seq,
        'nhip', floor(extract(epoch from r.nhip) * 1000)::bigint, 'dong_bo', floor(extract(epoch from r.dong_bo) * 1000)::bigint,
        'dem_so', r.dem_so, 'dong', r.dong or r.nhip < now() - interval '150 seconds');
end $$;

-- Máy chủ thoát app: máy con được lưu ngay, không phải chờ hết tín hiệu.
create function public.kl_dong(p_ma text, p_pc text, p_nhiem_ky bigint) returns void
language plpgsql security definer set search_path = '' as $$
begin
    perform kl.kiem(p_ma);
    update kl.may set dong = true where id = 1 and pc = p_pc and nhiem_ky = p_nhiem_ky;
end $$;

create function public.kl_dem_muc(p_ma text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare r kl.may;
begin
    r := kl.kiem(p_ma);
    return jsonb_build_object('so', r.dem_so, 'ds',
        (select coalesce(jsonb_agg(jsonb_build_object('m', ma, 'v', ver, 'n', length(data) + coalesce(length(goc), 0))), '[]'::jsonb) from kl.dem));
end $$;

create function public.kl_dem_tai(p_ma text, p_bang text[], p_goc boolean) returns jsonb
language plpgsql security definer set search_path = '' as $$
begin
    perform kl.kiem(p_ma);
    return (select coalesce(jsonb_agg(jsonb_build_object('m', ma, 'v', ver, 'd', replace(encode(data, 'base64'), E'\n', ''),
                'g', case when p_goc then replace(encode(goc, 'base64'), E'\n', '') end)), '[]'::jsonb)
            from kl.dem where ma = any(p_bang));
end $$;

-- Máy con lưu một bảng. p_ver = phiên bản đêm máy này đang có (0 = chưa ai sửa đêm nay); máy khác vừa lưu trước thì trả ok = false để tải về gộp rồi gửi lại.
create function public.kl_dem_ghi(p_ma text, p_ky bigint, p_seq bigint, p_bang text, p_ver bigint, p_d text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare r kl.may; v bigint;
begin
    perform kl.kiem(p_ma);
    if p_bang is null or p_d is null or p_ver is null then raise exception 'KL_THIEU'; end if;
    select * into r from kl.may where id = 1 for update;
    if not r.dong and r.nhip >= now() - interval '150 seconds' then raise exception 'KL_MAY_CHU_MO'; end if;
    if r.ky_xong is distinct from r.nhiem_ky or r.nhiem_ky is distinct from p_ky or r.seq is distinct from p_seq then raise exception 'KL_NEN_CU'; end if;
    if pg_database_size(current_database()) > 450 * 1048576::bigint then raise exception 'KL_DAY'; end if;
    select ver into v from kl.dem where ma = p_bang;
    if coalesce(v, 0) <> p_ver then return jsonb_build_object('ok', false, 'so', r.dem_so); end if;
    update kl.may set dem_so = dem_so + 1 where id = 1 returning * into r;
    insert into kl.dem(ma, ver, goc, data) values (p_bang, r.dem_so, (select data from kl.bang where ma = p_bang), decode(p_d, 'base64'))
        on conflict (ma) do update set ver = excluded.ver, data = excluded.data, luc = now();
    return jsonb_build_object('ok', true, 'so', r.dem_so);
end $$;

-- Máy chủ đã gộp xong (và đã chép kết quả lên kl.bang) → xóa đúng phiên bản đã gộp.
create function public.kl_dem_xoa(p_ma text, p_pc text, p_nhiem_ky bigint, p_ds jsonb) returns integer
language plpgsql security definer set search_path = '' as $$
declare r kl.may; n integer;
begin
    perform kl.kiem(p_ma);
    select * into r from kl.may where id = 1 for update;
    if r.pc <> p_pc or r.nhiem_ky <> p_nhiem_ky then raise exception 'KL_MAY_KHAC'; end if;
    delete from kl.dem d using jsonb_array_elements(p_ds) x where d.ma = x->>'m' and d.ver = (x->>'v')::bigint;
    get diagnostics n = row_count;
    if n > 0 then update kl.may set dem_so = dem_so + 1 where id = 1; end if;
    return n;
end $$;

revoke all on function public.kl_dong(text, text, bigint), public.kl_dem_muc(text), public.kl_dem_tai(text, text[], boolean),
    public.kl_dem_ghi(text, bigint, bigint, text, bigint, text), public.kl_dem_xoa(text, text, bigint, jsonb) from public, authenticated;
grant execute on function public.kl_dong(text, text, bigint), public.kl_dem_muc(text), public.kl_dem_tai(text, text[], boolean),
    public.kl_dem_ghi(text, bigint, bigint, text, bigint, text), public.kl_dem_xoa(text, text, bigint, jsonb) to anon;
