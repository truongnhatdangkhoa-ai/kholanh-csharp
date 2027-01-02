using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Dapper;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Lan;

/// <summary>
/// 1.491 — lưu ban đêm khi máy chủ tắt (bước 3 của database dự phòng; phần nói chuyện với Supabase ở <c>DuPhong/DuPhongService.BanDem.cs</c>).
///  - Máy con ghi vào sổ chờ như cũ, rồi gửi bản đã gộp lên Supabase. Mục đã gửi VẪN nằm trong sổ chờ (<c>dem_op</c> = mã lần sửa đã gửi) cho tới khi
///    máy chủ xác nhận: Supabase hỏng thì phần sửa vẫn còn trên máy.
///  - Bản đêm của máy khác được phủ lên bảng trên máy, giữ nguyên số phiên bản của máy chủ; <c>lan_dem</c> nhớ bảng nào đang bị phủ để lần nối lại so đủ mọi bảng.
///  - Máy chủ gộp bản đêm bằng đúng đường của sổ chờ (<see cref="ApplySyncItem"/>) và đánh dấu mọi mã lần sửa trong đó → máy con gửi lại thì không gộp hai lần.
/// </summary>
public sealed partial class LanService
{
    /// <summary>Một bản đêm. <paramref name="Json"/> null = bảng bị xóa; <paramref name="Ops"/> = mã các lần sửa đã nằm trong bản này.
    /// <paramref name="Phieu"/> (1.538) = bảng phiếu khớp với bảng tồn này: máy chủ mở lại đúng lúc phiếu chưa kịp gửi thì vẫn biết tồn đã trừ những phiếu nào.</summary>
    internal sealed record BanDem(string Db, string Sheet, long Ver, string? Json, List<string> Ops, List<string> Ai, string May, string? Phieu = null);
    internal sealed record HangCho(string Db, string Sheet, string Op, string? Data, string? Goc, string Ai, string Prev, string DemOp);

    /// <summary>Máy con: Quản trị cho tài khoản đang đăng nhập lưu khi máy chủ tắt.</summary>
    public Func<bool>? DemDuocGhi { get; set; }
    /// <summary>Máy chủ: đang chờ lấy bản đêm về, máy con khoan gửi phần đã nằm trong bản đêm.</summary>
    public Func<bool>? DemChoLay { get; set; }
    /// <summary>Đang dùng bản dự phòng và phần sửa được gửi ngay cho máy khác.</summary>
    public bool LuuDem => DungDuPhong && DemDuocGhi?.Invoke() == true;

    private readonly ConcurrentDictionary<string, long> _lop = new();      // bảng → số lần bị máy khác thay nội dung lúc máy chủ tắt
    private readonly ConcurrentDictionary<string, long> _docLop = new();   // … lúc màn hình đọc bảng gần nhất
    private DateTime _demGuiLai = DateTime.MinValue;

    private void NhoDocLop(string db, string sheet) => _docLop[K(db, sheet)] = _lop.GetValueOrDefault(K(db, sheet));

    /// <summary>Lưu lúc máy chủ tắt: bảng vừa nhận bản của máy khác mà màn hình còn giữ bản cũ → báo trùng như khi có máy chủ (nếu không sẽ xóa mất dòng của họ).</summary>
    private void KiemLop(string db, IEnumerable<string> sheets)
    {
        if (!DungDuPhong) return;
        foreach (var s in sheets)
        {
            var k = K(db, s);
            if ((_docLop.TryGetValue(k, out var d) && d < _lop.GetValueOrDefault(k))
                || (_readVersions.TryGetValue(k, out var v) && !HasPending(db, s) && Exists(db, s) && _store.ReadVersioned(db, s).Version != v))
                throw new SheetConflictException(db, s);
        }
    }

    internal List<HangCho> HangChoDem()
    {
        lock (_dataLock)   // bảng tồn + bảng phiếu ghi hai lệnh liền nhau: đừng đọc vào giữa
        {
        using var c = _db.Open();
        return c.Query<(string, string, string, string?, string?, string, string, string)>(
                "SELECT db_key, sheet, op_id, data, base_data, username, prev_ops, dem_op FROM lan_pending ORDER BY created_at")
            .Select(x => new HangCho(x.Item1, x.Item2, x.Item3, x.Item4, x.Item5, x.Item6, x.Item7, x.Item8)).ToList();
        }
    }

    /// <summary>Mã lần sửa đã từng nằm trên Supabase (kể cả sau đó người dùng sửa tiếp).</summary>
    private HashSet<string> OpTungGuiDem()
    {
        using var c = _db.Open();
        return c.Query<string>("SELECT op_id FROM lan_pending WHERE dem_op <> ''").ToHashSet();
    }

    /// <summary>Số bảng chưa sang được máy khác (không tính bảng đã nằm trên bản dự phòng khi máy chủ tắt).</summary>
    public int ChuaGui()
    {
        if (!DungDuPhong) return PendingCount();
        using var c = _db.Open();
        return (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM lan_pending WHERE dem_op <> op_id");
    }

    internal bool CoLop() { using var c = _db.Open(); return c.ExecuteScalar<long>("SELECT COUNT(*) FROM lan_dem") > 0; }
    internal List<(string Db, string Sheet)> DsLop() { using var c = _db.Open(); return c.Query<(string, string)>("SELECT db_key, sheet FROM lan_dem").ToList(); }
    private void BoLop() { if (CoLop()) { using var c = _db.Open(); c.Execute("DELETE FROM lan_dem"); } }

    /// <summary>Tài khoản đã sửa có quyền sửa bảng này không (máy con tự kiểm trước khi gửi; máy chủ kiểm lại lúc gộp).</summary>
    internal bool DuocSua(string ai, string db) { try { RequireRemote(ai, db, write: true); return true; } catch (BusinessException) { return false; } }

    internal void DanhDauGui(string op) => MarkSent(new[] { op });

    /// <summary>
    /// Phủ bản đêm lên bảng trên máy. Bảng máy này đang sửa mà lần sửa CHƯA nằm trong bản đêm thì giữ nguyên (sẽ gộp lúc gửi).
    /// <paramref name="vuaGui"/> = mã lần sửa máy này vừa gửi thành công. Trả true nếu nội dung bảng trên máy đổi.
    /// </summary>
    internal bool DatLop(BanDem b, string vuaGui = "")
    {
        lock (_dataLock)
        {
            if (Online || Serving) return false;
            using var c = _db.Open();
            if (vuaGui.Length > 0) c.Execute("UPDATE lan_pending SET dem_op=@vuaGui WHERE db_key=@Db AND sheet=@Sheet", new { vuaGui, b.Db, b.Sheet });
            var op = c.QuerySingleOrDefault<string>("SELECT op_id FROM lan_pending WHERE db_key=@Db AND sheet=@Sheet", new { b.Db, b.Sheet });
            if (op is not null)
            {
                if (!b.Ops.Contains(op)) return false;
                // lần sửa này đã nằm trong bản đêm: mục chờ mang luôn nội dung đã gộp, các lần gửi trước không cần nhớ nữa
                c.Execute("UPDATE lan_pending SET data=@Json, sent=1, dem_op=@op, prev_ops='[]' WHERE op_id=@op", new { b.Json, op });
            }
            c.Execute("INSERT OR IGNORE INTO lan_dem(db_key, sheet) VALUES(@Db, @Sheet)", new { b.Db, b.Sheet });
            return ThayNoiDung(b.Db, b.Sheet, b.Json, null);
        }
    }

    /// <summary>Bản đêm không còn trên Supabase (máy chủ đã lấy về): bảng trở lại bản của máy chủ. Mục chờ của máy này vẫn giữ tới khi máy chủ xác nhận.</summary>
    internal bool GoLop(string db, string sheet, string? json, long ver)
    {
        lock (_dataLock)
        {
            if (Online || Serving) return false;
            using var c = _db.Open();
            if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM lan_pending WHERE db_key=@db AND sheet=@sheet AND dem_op<>op_id", new { db, sheet }) > 0) return false;
            c.Execute("DELETE FROM lan_dem WHERE db_key=@db AND sheet=@sheet", new { db, sheet });
            return ThayNoiDung(db, sheet, json, ver);
        }
    }

    private bool ThayNoiDung(string db, string sheet, string? json, long? ver)
    {
        var co = Exists(db, sheet); var (cu, v) = _store.ReadVersioned(db, sheet);
        if ((co ? cu : null) == json && (ver is null || ver == v)) return false;
        _store.SetExact(db, sheet, json, ver ?? v); Touch(db, sheet);
        if ((co ? cu : null) == json) return false;
        _lop.AddOrUpdate(K(db, sheet), 1, (_, n) => n + 1);
        return true;
    }

    internal void BaoDoi(IReadOnlyCollection<string> dbs)
    {
        if (dbs.Count > 0) try { DuLieuMoi?.Invoke(dbs); } catch { /* người nghe lỗi không ảnh hưởng đồng bộ */ }
        Raise();
    }

    /// <summary>Máy chủ: gộp các bản đêm vào database chính. Làm lại lần nữa cũng vô hại (đánh dấu theo phiên bản đêm).</summary>
    internal void GopBanDem(IEnumerable<(BanDem Ban, string? Goc)> ds, Func<string, string, string?>? banGoc = null)
    {
        var het = ds.OrderBy(x => PhieuMerge.CuaPhieu(x.Ban.Db, x.Ban.Sheet) is null ? 0 : 1).ToList();
        var tonCho = new HashSet<string>();   // bảng tồn vừa thành «Trùng sửa» → bảng phiếu đi cùng cũng chờ
        lock (_dataLock)
        foreach (var (b, goc) in het)
            {
                if (!Serving || _frozen) throw new BusinessException("Máy này vừa thôi làm máy chủ, chưa gộp phần lưu ban đêm.");
                var opId = $"dem:{b.Db}/{b.Sheet}:{b.Ver}";
                if (Applied(opId)) continue;
                var ai = b.Ai.LastOrDefault() ?? ""; var may = b.May + " (lưu lúc máy chủ tắt)";
                var cam = b.Ai.Count == 0 ? "?" : b.Ai.FirstOrDefault(x => !DuocSua(x, b.Db));
                var cap = PhieuMerge.CuaTon(b.Db, b.Sheet); PhieuMerge.Kem? kem = null;
                if (cap is not null)
                {
                    string? Cur(string sh) => Exists(cap.Db, sh) ? _store.ReadVersioned(cap.Db, sh).Json : null;
                    var cp = het.FirstOrDefault(x => x.Ban.Db == cap.Db && x.Ban.Sheet == cap.Phieu);
                    // 1.538: bảng phiếu chưa kịp gửi, hoặc gửi trước lần trừ tồn sau cùng → theo danh sách phiếu đi kèm bảng tồn
                    if (b.Phieu is not null && (cp.Ban is null || cp.Ban.Ver < b.Ver)) kem = new(cp.Ban is null ? banGoc?.Invoke(cap.Db, cap.Phieu) : cp.Goc, b.Phieu, Cur(cap.Phieu), Cur(cap.Meta));
                    else if (cp.Ban is { } bp && !Applied($"dem:{bp.Db}/{bp.Sheet}:{bp.Ver}")) kem = new(cp.Goc, bp.Json, Cur(cap.Phieu), Cur(cap.Meta));
                }
                var cho = PhieuMerge.CuaPhieu(b.Db, b.Sheet) is { } c2 && tonCho.Contains(K(c2.Db, c2.Ton)) && PhieuMerge.CoTru(b.Db, b.Sheet, goc, b.Json);
                var r = cam is not null ? null : ApplySyncItem(new JsonObject { ["op"] = opId, ["db"] = b.Db, ["sheet"] = b.Sheet, ["bv"] = -1L, ["bd"] = goc, ["d"] = b.Json }, ai, may, false, kem, cho);
                if (cap is not null && (r is null || r["st"]?.ToString() is "loi" or "xungdot")) tonCho.Add(K(b.Db, b.Sheet));
                if (r is null || r["st"]?.ToString() == "loi")
                    LogConflict(may, ai, b.Db, b.Sheet, "cho", goc, b.Json, Exists(b.Db, b.Sheet) ? _store.ReadVersioned(b.Db, b.Sheet).Json : null, null,
                        r?["note"]?.ToString() ?? $"tài khoản \"{cam}\" không có quyền sửa bảng này trên máy chủ");
                using var c = _db.Open(); using var tx = c.BeginTransaction();
                var at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                foreach (var op in b.Ops.Append(opId)) c.Execute("INSERT OR IGNORE INTO lan_applied(op_id, at) VALUES(@op, @at)", new { op, at }, tx);
                tx.Commit();
                Log("Nhận phần lưu ban đêm", $"{b.Db} › {b.Sheet}: {string.Join(", ", b.Ai.Distinct())} · {(r is null ? "chờ Quản trị chọn" : r["st"] + " " + r["note"])}");
            }
        Raise();
    }
}
