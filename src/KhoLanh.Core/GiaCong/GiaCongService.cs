using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using static KhoLanh.Core.GiaCong.GiaCongCore;

namespace KhoLanh.Core.GiaCong;

/// <summary>
/// Module Gia công rút gọn (1.403): database "gia-cong" — DanhSach (dòng nguyên liệu / thành phẩm chọn từ Tồn kho An An) + XuatNL (nhật ký xuất nguyên liệu).
/// Mỗi lần ghi đọc lại sheet mới nhất rồi thêm / sửa / xóa đúng dòng theo id — không đè dòng máy khác vừa ghi. Không đụng tồn An An.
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

    public List<GcItem> Items { get; private set; } = new();
    public List<GcXuat> Xuats { get; private set; } = new();
    public IEnumerable<GcItem> NlItems => Items.Where(i => i.Loai == Nl);
    public IEnumerable<GcItem> TpItems => Items.Where(i => i.Loai == Tp);

    private JsonArray Read(string sheet) { try { return JsonNode.Parse(_src().Read(Db, sheet)) as JsonArray ?? new JsonArray(); } catch { return new JsonArray(); } }
    private List<GcItem> ReadItems() { var seen = new HashSet<string>(); return Read(SList).OfType<JsonObject>().Select(ItemFrom).Where(i => i.Id.Length == 0 || seen.Add(i.Id)).ToList(); }
    private List<GcXuat> ReadXuats() { var seen = new HashSet<string>(); return Read(SXuat).OfType<JsonObject>().Select(XuatFrom).Where(x => x.Id.Length == 0 || seen.Add(x.Id)).ToList(); }
    private void WriteItems(List<GcItem> l) => _src().Write(Db, new Dictionary<string, JsonArray?> { [SList] = new JsonArray(l.Select(i => (JsonNode)ToStore(i)).ToArray()) });
    private void WriteXuats(List<GcXuat> l) => _src().Write(Db, new Dictionary<string, JsonArray?> { [SXuat] = new JsonArray(l.Select(x => (JsonNode)ToStore(x)).ToArray()) });
    private string Luc() => Now().ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    public void Load()
    {
        if (!CanView) throw new BusinessException("Tài khoản không có quyền xem Gia công.");
        Items = ReadItems(); Xuats = ReadXuats();
    }

    /// <summary>Thêm dòng (bỏ dòng trùng khóa cùng loại). Trả số dòng thêm được.</summary>
    public int AddItems(IEnumerable<GcItem> add)
    {
        RequireEdit();
        lock (_lock)
        {
            var cur = ReadItems(); var list = add.ToList(); var n = 0;
            foreach (var loai in new[] { Nl, Tp })
            {
                var neu = NewOnly(cur.Where(i => i.Loai == loai), list.Where(i => i.Loai == loai));
                foreach (var i in neu) { i.Id = NewId(); i.Nguoi = _session.Username; i.Luc = Luc(); cur.Add(i); n++; }
            }
            if (n > 0)
            {
                WriteItems(cur);
                _audit.Log(_session.Username, "Gia công", $"Thêm {n} dòng {(list.All(i => i.Loai == Tp) ? "thành phẩm" : "nguyên liệu")} từ Tồn kho An An");
            }
            Load(); return n;
        }
    }

    public void RemoveItems(IEnumerable<string> ids)
    {
        RequireEdit();
        lock (_lock)
        {
            var set = ids.ToHashSet(); var cur = ReadItems(); var gone = cur.Where(i => set.Contains(i.Id)).ToList();
            if (gone.Count == 0) return;
            cur.RemoveAll(i => set.Contains(i.Id)); WriteItems(cur);
            _audit.Log(_session.Username, "Gia công", $"Bỏ {gone.Count} dòng khỏi danh sách ({string.Join(", ", gone.Take(5).Select(i => i.Ma))})");
            Load();
        }
    }

    /// <summary>Sửa thành phẩm: LSX / có tính định mức / số kg chụp lại (null = giữ).</summary>
    public void UpdateTp(IReadOnlyDictionary<string, (string? Lsx, bool? Tinh, double? Kien, double? Kg)> changes, string what)
    {
        RequireEdit();
        lock (_lock)
        {
            var cur = ReadItems(); var n = 0;
            foreach (var i in cur.Where(i => i.Loai == Tp && changes.ContainsKey(i.Id)))
            {
                var c = changes[i.Id];
                if (c.Lsx is { } l) i.Lsx = l.Trim(); if (c.Tinh is { } t) i.Tinh = t; if (c.Kien is { } k) i.Kien = k; if (c.Kg is { } g) i.Kg = g;
                n++;
            }
            if (n == 0) return;
            WriteItems(cur); _audit.Log(_session.Username, "Gia công", $"{what} ({n} dòng thành phẩm)");
            Load();
        }
    }

    /// <summary>Ghi 1 lần xuất nguyên liệu (nhiều dòng cùng ngày + LSX).</summary>
    public void GhiXuat(IList<GcXuat> draft)
    {
        RequireEdit();
        var errs = Check(draft);
        if (errs.Count > 0) throw new BusinessException(string.Join("\n", errs));
        lock (_lock)
        {
            var cur = ReadXuats(); var luc = Luc();
            foreach (var x in draft) { x.Id = NewId(); x.Nguoi = _session.Username; x.Luc = luc; x.Lsx = x.Lsx.Trim(); cur.Add(x); }
            WriteXuats(cur);
            _audit.Log(_session.Username, "Gia công", $"Xuất nguyên liệu {Dmy(draft[0].Ngay)} cho LSX {draft[0].Lsx}: {draft.Count} dòng, {draft.Sum(x => x.Kien):#,0.##} kiện / {draft.Sum(x => x.Kg):#,0.##} kg");
            Load();
        }
    }

    public void XoaXuat(IEnumerable<string> ids)
    {
        RequireEdit();
        lock (_lock)
        {
            var set = ids.ToHashSet(); var cur = ReadXuats(); var gone = cur.Where(x => set.Contains(x.Id)).ToList();
            if (gone.Count == 0) return;
            cur.RemoveAll(x => set.Contains(x.Id)); WriteXuats(cur);
            _audit.Log(_session.Username, "Gia công", $"Xóa {gone.Count} dòng nhật ký xuất ({gone.Sum(x => x.Kg):#,0.##} kg)");
            Load();
        }
    }
}
