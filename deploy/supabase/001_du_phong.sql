-- Kho Lạnh: database dự phòng trên Supabase (bước 1 — PC máy chủ chép bản sao lên, chưa máy nào dùng).
-- Bảng nằm ở schema «kl» (không mở ra API). App chỉ gọi được các hàm public.kl_* bên dưới, hàm nào cũng kiểm mã truy cập.
-- Nội dung và tên bảng đã mã hóa ở PC trước khi gửi: Supabase chỉ thấy mã băm + khối nhị phân.

create schema if not exists kl;
revoke all on schema kl from public;

create table kl.may (
    id         int primary key default 1 check (id = 1),
    ma_bam     bytea not null,                         -- sha256 của mã truy cập (mã suy ra từ khóa LAN, không lưu mã thật)
    pc         text not null,                          -- mã máy đang làm máy chủ
    nhiem_ky   bigint not null default 0,              -- nhiệm kỳ máy chủ (LanService.Epoch)
    nhip       timestamptz not null default now(),     -- tín hiệu gần nhất của PC
    dong_bo    timestamptz                             -- lần gần nhất PC báo đã chép đủ
);

create table kl.bang (
    ma         text primary key check (ma ~ '^[0-9a-f]{64}$'),   -- HMAC(tên database + tên bảng)
    ver        bigint not null,
    bam        text not null check (bam ~ '^[0-9a-f]{64}$'),     -- HMAC(nội dung), để so khớp
    data       bytea not null,
    luc        timestamptz not null default now()
);

alter table kl.may enable row level security;
alter table kl.bang enable row level security;
revoke all on all tables in schema kl from public;

-- Mã đúng thì trả dòng máy chủ; sai hoặc chưa ghép thì báo lỗi.
create function kl.kiem(p_ma text) returns kl.may
language plpgsql stable set search_path = '' as $$
declare r kl.may;
begin
    select * into r from kl.may where id = 1;
    if r.id is null then raise exception 'KL_CHUA_GHEP'; end if;
    if p_ma is null or r.ma_bam is distinct from sha256(convert_to(p_ma, 'UTF8')) then raise exception 'KL_SAI_MA'; end if;
    return r;
end $$;

-- Máy chủ gọi trước khi chép. Lần đầu: ghi nhận mã. Máy khác chỉ thay được khi có nhiệm kỳ cao hơn.
create function public.kl_may_chu(p_ma text, p_pc text, p_nhiem_ky bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare r kl.may;
begin
    if length(coalesce(p_ma, '')) < 40 or length(coalesce(p_pc, '')) < 8 or p_nhiem_ky is null then raise exception 'KL_THIEU'; end if;
    insert into kl.may(id, ma_bam, pc, nhiem_ky) values (1, sha256(convert_to(p_ma, 'UTF8')), p_pc, p_nhiem_ky) on conflict (id) do nothing;
    perform kl.kiem(p_ma);
    update kl.may set pc = p_pc, nhiem_ky = p_nhiem_ky, nhip = now()
     where id = 1 and (pc = p_pc or p_nhiem_ky > nhiem_ky) returning * into r;
    if r.id is null then raise exception 'KL_MAY_KHAC'; end if;
    return jsonb_build_object('nhip', r.nhip, 'dong_bo', r.dong_bo, 'so_bang', (select count(*) from kl.bang),
        'dung_luong', pg_database_size(current_database()));
end $$;

-- Chép một nhóm bảng: [{"m": mã, "v": phiên bản, "b": mã băm, "d": base64 | null = xóa}]. p_xong = đã chép đủ tới lúc này.
create function public.kl_day(p_ma text, p_pc text, p_nhiem_ky bigint, p_bang jsonb, p_xong boolean default false) returns integer
language plpgsql security definer set search_path = '' as $$
declare r kl.may; n integer;
begin
    perform kl.kiem(p_ma);
    select * into r from kl.may where id = 1 for update;
    if r.pc <> p_pc or r.nhiem_ky <> p_nhiem_ky then raise exception 'KL_MAY_KHAC'; end if;
    delete from kl.bang b using jsonb_array_elements(p_bang) x where b.ma = x->>'m' and x->>'d' is null;
    insert into kl.bang(ma, ver, bam, data)
        select x->>'m', (x->>'v')::bigint, x->>'b', decode(x->>'d', 'base64') from jsonb_array_elements(p_bang) x where x->>'d' is not null
        on conflict (ma) do update set ver = excluded.ver, bam = excluded.bam, data = excluded.data, luc = now();
    get diagnostics n = row_count;
    update kl.may set nhip = now(), dong_bo = case when p_xong then now() else dong_bo end where id = 1;
    return n;
end $$;

-- Mục lục: mã bảng, phiên bản, mã băm, cỡ khối (để PC biết bảng nào lệch).
create function public.kl_muc_luc(p_ma text) returns jsonb
language plpgsql security definer set search_path = '' as $$
begin
    perform kl.kiem(p_ma);
    return (select coalesce(jsonb_agg(jsonb_build_object('m', ma, 'v', ver, 'b', bam, 'n', length(data))), '[]'::jsonb) from kl.bang);
end $$;

-- Tải nội dung một số bảng (để so lại từng bảng với PC).
create function public.kl_tai(p_ma text, p_bang text[]) returns jsonb
language plpgsql security definer set search_path = '' as $$
begin
    perform kl.kiem(p_ma);
    return (select coalesce(jsonb_agg(jsonb_build_object('m', ma, 'v', ver, 'b', bam, 'd', replace(encode(data, 'base64'), E'\n', ''))), '[]'::jsonb)
            from kl.bang where ma = any(p_bang));
end $$;

revoke all on function kl.kiem(text) from public;
revoke all on function public.kl_may_chu(text, text, bigint), public.kl_day(text, text, bigint, jsonb, boolean),
    public.kl_muc_luc(text), public.kl_tai(text, text[]) from public, authenticated;
grant execute on function public.kl_may_chu(text, text, bigint), public.kl_day(text, text, bigint, jsonb, boolean),
    public.kl_muc_luc(text), public.kl_tai(text, text[]) to anon;
