using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using static KhoLanh.Core.GiaCong.GiaCongCore;

namespace KhoLanh.Core.GiaCong;

/// <summary>
/// Module Gia công (1.395): sổ phiếu trong database "gia-cong" (SoCai = mọi dòng phiếu · DinhMuc = định mức chuẩn theo LSX).
/// Mỗi lần ghi đọc lại sổ mới nhất rồi thay đúng các dòng của phiếu (theo id) — không đè dòng máy khác vừa ghi.
/// </summary>
public sealed class GiaCongService
{
    public const string PermKey = "m25gc";
    private readonly Func<ISheetSource> _src;
    private readonly Session _session;
    private readonly AuditService _audit;
    private readonly object _lock = new();
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public GiaCongService(Func<ISheetSource> src, Session session, AuditService audit) { _src = src; _session = session; _audit = audit; }

    public bool CanView => _session.Can(PermKey, Perm.View);
    public bool CanEdit => _session.Can(PermKey, Perm.Edit);
    public bool CanExport => _session.Can(PermKey, Perm.Export);
    private void RequireEdit() { if (!CanEdit) throw new BusinessException("Tài khoản không có quyền sửa Gia công."); }

    public List<GcLine> Lines { get; private set; } = new();
    /// <summary>Định mức chuẩn theo LSX (kg nguyên liệu / 1 kg thành phẩm).</summary>
    public Dictionary<string, double> Chuan { get; private set; } = new();

    private JsonArray Read(string sheet) { try { return JsonNode.Parse(_src().Read(Db, sheet)) as JsonArray ?? new JsonArray(); } catch { return new JsonArray(); } }

    public void Load()
    {
        if (!CanView) throw new BusinessException("Tài khoản không có quyền xem Gia công.");
        Lines = ReadLines();
        Chuan = new();
        foreach (var o in Read(SNorms).OfType<JsonObject>()) if (S(o["lsx"]) is { Length: > 0 } k && Num(o["dinhMuc"]) is var d && d > 0) Chuan[k] = d;
    }
    private List<GcLine> ReadLines()
    {
        var seen = new HashSet<string>(); var o = new List<GcLine>();
        foreach (var r in Read(SLedger).OfType<JsonObject>()) { var l = FromStore(r); if (l.Id.Length == 0 || seen.Add(l.Id)) o.Add(l); }
        return o;
    }

    /// <summary>LSX đã biết (sổ gia công + định mức) và mặt hàng thành phẩm của nó (lần lên lại TP gần nhất).</summary>
    public Dictionary<string, string> LsxMatHang()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in Chuan.Keys) d[k] = "";
        foreach (var l in Lines.Where(l => l.Lsx.Length > 0).OrderBy(l => l.Ngay, StringComparer.Ordinal)) if (l.Loai == NhapTp && l.Ma.Length > 0) d[l.Lsx] = l.Ma; else d.TryAdd(l.Lsx, "");
        return d;
    }

    /// <summary>Lưu phiếu: draft = các dòng (cùng loại, cùng số); replacing = id dòng cũ của phiếu đang sửa (xóa những dòng không còn).</summary>
    public string SavePhieu(IList<GcLine> draft, IEnumerable<string>? replacing)
    {
        RequireEdit();
        if (draft.Count == 0) throw new BusinessException("Phiếu chưa có dòng nào.");
        var loai = draft[0].Loai; var so = draft[0].So.Trim();
        lock (_lock)
        {
            var cur = ReadLines();
            var rep = replacing?.ToHashSet() ?? new HashSet<string>();
            if (so.Length == 0) so = NextSo(cur, loai, draft[0].Ngay);
            else if (rep.Count == 0 && cur.Any(l => l.Loai == loai && l.So == so)) throw new BusinessException($"Số phiếu {so} đã có. Đổi số phiếu hoặc mở phiếu đó để sửa.");
            var luc = Now().ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
            foreach (var l in draft) { l.So = so; l.Loai = loai; if (l.Id.Length == 0) l.Id = NewId(); if (l.Nguoi.Length == 0) l.Nguoi = _session.Username; l.Luc = luc; }
            var errs = Check(cur, draft, rep);
            if (errs.Count > 0) throw new BusinessException("Phiếu chưa lưu được:\n" + string.Join("\n", errs.Take(8)));
            var ids = draft.Select(l => l.Id).ToHashSet();
            var keep = cur.Where(l => !rep.Contains(l.Id) && !ids.Contains(l.Id)).ToList(); keep.AddRange(draft);
            Write(keep);
            _audit.Log(_session.Username, "Gia công", $"{(rep.Count > 0 ? "Sửa" : "Lưu")} phiếu {LoaiTen[loai].ToLower()} {so} ({draft.Count} dòng, {draft.Sum(l => l.Net):#,0.##} kg)");
            Load();
            return so;
        }
    }

    public void DeletePhieu(string loai, string so)
    {
        RequireEdit();
        lock (_lock)
        {
            var cur = ReadLines(); var n = cur.RemoveAll(l => l.Loai == loai && l.So == so);
            if (n == 0) return;
            if (loai is Nhap or NhapTp)
            {   // xóa phiếu nhập làm tồn âm (đã xả / xuất từ đó) → chặn
                var neg = (loai == Nhap ? TonNl(cur) : TonTp(cur)).Where(t => t.Kien < -1e-6 || t.Net < -0.01).ToList();
                if (neg.Count > 0) throw new BusinessException($"Không xóa được: hàng của phiếu {so} đã được {(loai == Nhap ? "xả" : "xuất khẩu")} ({string.Join(", ", neg.Take(3).Select(t => t.Ma + " " + t.ViTri))}). Xóa phiếu xuất trước.");
            }
            Write(cur);
            _audit.Log(_session.Username, "Gia công", $"Xóa phiếu {LoaiTen[loai].ToLower()} {so} ({n} dòng)");
            Load();
        }
    }

    public void SaveChuan(IReadOnlyDictionary<string, double?> changes)
    {
        RequireEdit();
        lock (_lock)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var o in Read(SNorms).OfType<JsonObject>()) if (S(o["lsx"]) is { Length: > 0 } k && Num(o["dinhMuc"]) is var v && v > 0) d[k] = v;
            foreach (var (k, v) in changes) { if (v is { } x && x > 0) d[k] = x; else d.Remove(k); }
            _src().Write(Db, new Dictionary<string, JsonArray?> { [SNorms] = new JsonArray(d.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (JsonNode)new JsonObject { ["lsx"] = x.Key, ["dinhMuc"] = x.Value }).ToArray()) });
            _audit.Log(_session.Username, "Gia công", $"Lưu định mức chuẩn ({changes.Count} LSX)");
            Load();
        }
    }

    private void Write(List<GcLine> lines) =>
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SLedger] = new JsonArray(lines.Select(l => (JsonNode)ToStore(l)).ToArray()) });
}
