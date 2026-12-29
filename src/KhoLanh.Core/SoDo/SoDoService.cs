using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.TongHop;
using KhoLanh.Core.ViTri;
using KhoLanh.Core.ViTri;
using static KhoLanh.Core.SoDo.SoDoCore;
using Lock = KhoLanh.Core.SoDo.SoDoCore.Lock;

namespace KhoLanh.Core.SoDo;

/// <summary>
/// Module Sơ đồ kho (C#, theo "Sơ đồ kho" — so-do-vi-tri.js của app cũ). Dùng chung dữ liệu với app cũ:
///   • Tồn: database "ton-vi-tri-an-an" (ViTri + ViTriMeta) — CHỈ ĐỌC.
///   • Ghi: database "so-do-vi-tri": CauHinh (dãy / khoang / tầng từng khu), QuyCach (đơn vị kiện / gói, gói/kiện theo mã 21 ký tự),
///     KhoaKK + KhoaKK_D (khóa kiểm kê: số liệu lúc khóa của từng kho / khu / dãy).
/// </summary>
public sealed partial class SoDoService
{
    public const string Db = "so-do-vi-tri", SheetCfg = "CauHinh", SheetQc = "QuyCach", SheetLock = "KhoaKK", SheetLockD = "KhoaKK_D", PermKey = "m8";

    private readonly Func<ISheetSource> _src;
    private readonly Session _session;
    private readonly AuditService _audit;
    private readonly EntryService _entry;

    public SoDoService(Func<ISheetSource> source, Session session, AuditService audit, EntryService entry) { _src = source; _session = session; _audit = audit; _entry = entry; }

    public bool CanView => _session.Can(PermKey, Perm.View);
    public bool CanEdit => _session.Can(PermKey, Perm.Edit);
    public bool CanExport => _session.Can(PermKey, Perm.Export);
    private void RequireView() { if (!CanView) throw new BusinessException("Tài khoản không có quyền xem Sơ đồ kho."); }
    private void RequireEdit() { if (!CanEdit) throw new BusinessException("Tài khoản không có quyền sửa Sơ đồ kho (cấu hình kho, quy cách, lưu trữ phiếu in vị trí)."); }
    private void RequireExport() { if (!CanExport) throw new BusinessException("Tài khoản không có quyền xuất file Sơ đồ kho."); }
    private string UserName => _session.CurrentUser is { } u ? (u.FullName.Length > 0 ? u.FullName : u.Username) : "";
    private void Log(string action, string detail) => _audit.Log(_session.Username, "Sơ đồ kho: " + action, detail);

    // ------------------------------------------------------------------ trạng thái

    public List<StockRow> Live { get; private set; } = new();         // tồn hiện tại (Tồn theo vị trí)
    public List<StockRow> Rows { get; private set; } = new();         // dùng cho sơ đồ (đã áp khóa kiểm kê)
    public Cfg Config { get; private set; } = DefaultCfg();
    public Dictionary<string, Qc> QcMap { get; private set; } = new();
    public List<Lock> Locks { get; private set; } = new();
    public Dictionary<string, List<StockRow>> Snaps { get; private set; } = new();
    public List<Diff> LockDiff { get; private set; } = new();
    public Built B { get; private set; } = new();
    public string DataDate { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public bool Loaded { get; private set; }
    private Dictionary<string, string> _size = new();
    private AnhXa _ax = AnhXa.Defaults();
    private readonly Dictionary<string, string> _labelCache = new();

    // ------------------------------------------------------------------ đọc / lưu

    private JsonArray Read(string db, string sheet)
    {
        try { return JsonNode.Parse(_src().Read(db, sheet)) as JsonArray ?? new JsonArray(); } catch { return new JsonArray(); }
    }
    private static string S(JsonNode? n) => ViTriService.S(n);
    private static double Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? (double.IsFinite(d) ? d : 0) : (DoiChieu.DcxEngine.ParseNum(S(n)) ?? 0);
    private static JsonNode? JsonOf(string? s)
    {
        var t = (s ?? "").Trim(); if (t.StartsWith("__JSON__", StringComparison.Ordinal)) t = t[8..];
        try { return JsonNode.Parse(t); } catch { return null; }
    }

    /// <summary>1.449: Ngày nhập theo số RO đầu Lô (bảng nạp ở Tồn vị trí › Nạp file).</summary>
    public NgayNhapRo.Map Ro { get; private set; } = NgayNhapRo.Map.Empty;
    public string NgayNhap(string? lo) => Ro.NgayOf(lo);
    /// <summary>1.486: loại nhập theo số RO đầu Lô, như cột Loại nhập ở Tồn vị trí.</summary>
    public string LoaiNhap(string? lo) => Ro.LoaiOf(lo);

    public void Load()
    {
        RequireView();
        LoadForRead();
    }
    /// <summary>Đọc dữ liệu không xét quyền Sơ đồ kho — cho Đối chiếu kiểm kê (chỉ đọc).</summary>
    internal void LoadForRead()
    {
        Live = Read(ViTriService.Db, ViTriService.SheetRows).OfType<JsonObject>()
            .Select(o => new StockRow { Ma = S(o["Mã hàng"]), Ten = S(o["Tên hàng"]), Lo = S(o["Lô (Batch)"]).Trim(), Vt = S(o["Vị trí"]), Sl = Num(o["SL Tồn"]), Tl = Num(o["T.Lượng"]) })
            .Where(r => r.Ma.Trim().Length > 0).ToList();
        try { Ro = NgayNhapRo.Load(_src()); } catch { Ro = NgayNhapRo.Map.Empty; }   // 1.449
        var meta = Read(ViTriService.Db, ViTriService.SheetMeta);
        var mj = meta.Count > 0 && meta[0] is JsonObject mo ? JsonOf(S(mo["data"])) as JsonObject : null;
        DataDate = S(mj?["dataDate"]); FileName = S(mj?["fileName"]);
        // 1.459: phiếu xuất đã trừ khỏi ViTri — để Kiểm tra vị trí dựng lại tồn theo file gốc
        ImportedAt = mj?["importedAt"] is JsonValue iv && iv.TryGetValue<double>(out var ia) ? ia : 0;
        var sl = Read(ViTriService.Db, ViTriService.SheetSlips);
        try { SlipTra = KiemTraViTri.TonGoc.FromSlips(sl.Count > 0 && sl[0] is JsonObject so ? JsonOf(S(so["data"])) : null, ImportedAt); } catch { SlipTra = new(); }
        var cf = Read(Db, SheetCfg);
        Config = cf.Count > 0 && cf[0] is JsonObject co && JsonOf(S(co["json"])) is JsonObject cj ? CleanCfg(cj) : DefaultCfg();
        QcMap = new();
        foreach (var r in Read(Db, SheetQc).OfType<JsonObject>())
        {
            var id = S(r["id"]).Trim().ToUpperInvariant(); if (id.Length == 0) continue;
            QcMap[id] = new Qc { Dv = S(r["dv"]) == "gói" ? "gói" : "kiện", Gk = (int)Num(r["gk"]), Saved = true, Ts = S(r["ts"]) };
        }
        Locks = Read(Db, SheetLock).OfType<JsonObject>()
            .Select(r => new Lock { Id = S(r["id"]), Kho = S(r["kho"]).ToUpperInvariant(), Khu = S(r["khu"]).ToUpperInvariant(), D = (int)Num(r["d"]), Ts = S(r["ts"]), By = S(r["by"]), Note = S(r["note"]) })
            .Where(l => l.Id.Length > 0 && l.Kho.Length > 0 && l.Khu.Length > 0).ToList();
        Snaps = Locks.ToDictionary(l => l.Id, _ => new List<StockRow>());
        foreach (var r in Read(Db, SheetLockD).OfType<JsonObject>())
            if (Snaps.TryGetValue(S(r["lk"]), out var a))
                a.Add(new StockRow { Ma = S(r["ma"]), Ten = S(r["ten"]), Lo = S(r["lo"]), Vt = S(r["vt"]), Sl = Num(r["sl"]), Tl = Num(r["tl"]) });
        LoadDictionaries();
        LoadTam();
        Rebuild();
        Loaded = true;
    }

    /// <summary>Từ điển Size (Mã hóa › 8. Size) + Ánh xạ tên hàng (tiền tố) của Tổng hợp — để ra mã rút gọn và nhóm pallet.</summary>
    private void LoadDictionaries()
    {
        var dict = new Dictionary<string, string>();
        foreach (var e in TongHopService.FixedCatalog().GetValueOrDefault(8) ?? new()) dict[e.Code.Trim().ToUpperInvariant()] = e.Name.Trim();
        foreach (var r in Read(TongHopService.Db, "MaHoa").OfType<JsonObject>())
            if (S(r["Tổ hợp"]) == "8") { var c = S(r["Mã"]).Trim().ToUpperInvariant(); if (c.Length > 0) dict[c] = S(r["Tên"]).Trim(); }
        _size = dict;
        AnhXa? ax; try { ax = AnhXa.FromSheets(Read(TongHopService.Db, "AnhXaTen"), Read(TongHopService.Db, "AnhXaCauHinh")); } catch { ax = null; }
        _ax = ax ?? AnhXa.Defaults();
        _labelCache.Clear();
    }

    /// <summary>1.73 (K2): mã mọi vị trí theo Sơ đồ kho (cấu hình + vị trí có trong dữ liệu) — không xét quyền, cho Nhập liệu báo "vị trí lạ".
    /// Rỗng khi chưa có cấu hình lẫn dữ liệu vị trí.</summary>
    /// <summary>1.380: đọc lại sơ đồ + tồn theo vị trí (không xét quyền Sơ đồ kho) — cho popup chọn vị trí ở Nhập kiểm kê.</summary>
    public void ReloadForRead() => LoadForRead();
    /// <summary>Size của mã (theo từ điển Size / tên hàng) — chữ ngắn trong ô popup và cột Size.</summary>
    public string SizeOf(string ma, string ten) => SizeParts(ma, ten).Size;

    public HashSet<string> AllCodes()
    {
        if (!Loaded) LoadForRead();
        return B.Pos.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>1.459: <c>importedAt</c> của lần nạp Tồn theo vị trí hiện tại + các dòng phiếu đang trừ tồn (xem <see cref="KiemTraViTri.TonGoc"/>).</summary>
    public double ImportedAt { get; private set; }
    public List<KiemTraViTri.TonGoc.Tra> SlipTra { get; private set; } = new();
    public sealed record Goc(Built B, int NPhieu, double SlCong, int NThieu);
    /// <summary>1.459: sơ đồ theo TỒN FILE GỐC (cộng lại phiếu xuất của app đã trừ), vẫn áp khóa kiểm kê (số chụp lúc khóa cũng cộng lại phiếu trừ trước lúc khóa).
    /// Chỉ cho Kiểm tra vị trí — Sơ đồ kho / popup vẫn dùng tồn đã trừ.</summary>
    public Goc BuildGoc()
    {
        var act = KiemTraViTri.TonGoc.Active(SlipTra, ImportedAt);
        var live = KiemTraViTri.TonGoc.Restore(Live, act);
        var snaps = new Dictionary<string, List<StockRow>>();
        foreach (var l in Locks)
        {
            var tra = KiemTraViTri.TonGoc.ForLock(SlipTra, ImportedAt, l.Ts);
            snaps[l.Id] = KiemTraViTri.TonGoc.Restore(Snaps.GetValueOrDefault(l.Id) ?? new(), tra).Rows;
        }
        var rows = ApplyLocks(live.Rows, Locks, snaps).Rows;
        return new Goc(Build(rows, Config, QcOf, GrpOf), live.NPhieu, live.Added, live.Missing);
    }

    public void Rebuild()
    {
        (Rows, LockDiff) = ApplyLocks(Live, Locks, Snaps);
        B = Build(Rows, Config, QcOf, GrpOf);
    }

    // 1.242: chỉ mã thuộc «Thành Phẩm Tạm» (phân loại Tồn kho An An) mới cần khai gói / kiện; mã khác mặc định kiện — không tính là thiếu quy cách.
    public HashSet<string> TamSet { get; private set; } = new();
    /// <summary>1.257: mã thuộc phân loại Thành Phẩm Chính / Thành Phẩm Tạm (Tồn kho An An) — KHÔNG dùng mã rút gọn, luôn hiện mã 21 ký tự.</summary>
    public HashSet<string> FullMaSet { get; private set; } = new();
    public bool KeepFullMa(string ma) => FullMaSet.Contains(KeyMa(ma));
    /// <summary>1.438: mã thuộc Thành Phẩm Chính (phân loại Tồn kho An An) — kiểm theo mã, không theo vị trí (Kiểm tra vị trí bỏ qua).</summary>
    public HashSet<string> TpcSet { get; private set; } = new();
    public bool TamKnown { get; private set; }
    private static readonly Qc ImplicitKien = new() { Dv = "kiện", Gk = 0, Saved = true, Ts = "" };
    private void LoadTam()
    {
        TamSet = new(); FullMaSet = new(); TpcSet = new(); TamKnown = false;
        try
        {
            var meta = Read("ton-kho-an-an", "LoadDataMeta"); var mj = meta.Count > 0 && meta[0] is JsonObject mo ? JsonOf(S(mo["data"])) as JsonObject : null;
            var headers = (mj?["headers"] as JsonArray ?? new JsonArray()).Select(x => x?.ToString() ?? "").ToList(); if (headers.Count == 0) return;
            var rows = Read("ton-kho-an-an", "LoadData").OfType<JsonObject>().Select(o => Enumerable.Range(0, headers.Count).Select(i => o["c" + i]?.ToString() ?? "").ToArray()).ToList();
            if (rows.Count == 0) return;
            var grp = KiemKe.PhanLoaiM1.Classify(headers, rows, KiemKe.PhanLoaiM1.MovedOf(headers, rows, KiemKe.PhanLoaiM1.ManualOf(mj), Read("ton-kho-an-an", KhoLanh.Core.TonKho.ChuyenMa.Sheet)), KiemKe.PhanLoaiM1.CustomOf(Read("ton-kho-an-an", "DieuKienTuThem")), KiemKe.PhanLoaiM1.RulesOf(Read("ton-kho-an-an", "QuyTacPhanBo")), KhoLanh.Core.TonKho.QuyTacPhanBo.MaHoaOf(Read("tong-hop", "MaHoa"))).Primary;
            foreach (var st in KiemKe.KiemKeCore.MakeStock(headers, rows, grp))
            {
                if (st.Nhom == "tptam") TamSet.Add(KeyMa(st.Ma));
                if (st.Nhom is "tptam" or "tpc") FullMaSet.Add(KeyMa(st.Ma));
                if (st.Nhom == "tpc") TpcSet.Add(KeyMa(st.Ma));
            }
            TamKnown = true;
        }
        catch { TamSet = new(); FullMaSet = new(); TpcSet = new(); TamKnown = false; }
    }
    /// <summary>Mã này có cần khai quy cách gói / kiện không (chưa biết phân loại An An → cần như cũ).</summary>
    public bool NeedQc(string ma) => !TamKnown || TamSet.Contains(KeyMa(ma));
    public bool IsImplicitKien(string ma) => TamKnown && !TamSet.Contains(KeyMa(ma)) && !QcMap.ContainsKey(KeyMa(ma));
    private DateTime _qcAt = DateTime.MinValue;
    /// <summary>1.267: số kiện của (mã, SL) theo Quy cách — đọc bảng Quy cách riêng (không cần quyền / không nạp cả sơ đồ), nhớ 20 giây.</summary>
    public double KienOfMa(string ma, double sl)
    {
        RefreshQcKien();
        return SoDoCore.KienOf(sl, _qcKien.GetValueOrDefault(KeyMa(ma)));
    }
    /// <summary>1.338: chỉ mã Thành phẩm tạm (tính gói) mới có chữ; mã kiện / phân loại khác → "". 1.321: chữ «(24 kiện)» / «(4 kiện + 3 gói)» ghi thêm sau số lượng của mã dạng gói; mã kiện / chưa khai quy cách → "".</summary>
    public string KienText(string ma, double sl) { RefreshQcKien(); if (TamKnown && !TamSet.Contains(KeyMa(ma))) return ""; return SoDoCore.KienText(sl, _qcKien.GetValueOrDefault(KeyMa(ma))); }
    private void RefreshQcKien()
    {
        if ((DateTime.UtcNow - _qcAt).TotalSeconds > 20)
        {
            try
            {
                var m = new Dictionary<string, Qc>();
                foreach (var r in Read(Db, SheetQc).OfType<JsonObject>())
                { var id = S(r["id"]).Trim().ToUpperInvariant(); if (id.Length > 0) m[id] = new Qc { Dv = S(r["dv"]) == "gói" ? "gói" : "kiện", Gk = (int)Num(r["gk"]), Saved = true }; }
                _qcKien = m;
            }
            catch { }
            _qcAt = DateTime.UtcNow;
        }
    }
    private Dictionary<string, Qc> _qcKien = new();
    public Qc? QcOf(string ma) { var k = KeyMa(ma); return QcMap.TryGetValue(k, out var q) ? q : TamKnown && !TamSet.Contains(k) ? ImplicitKien : null; }
    /// <summary>1.264: tên có «(x kg x n)» mà x ≥ 6 kg (10 kg, 9 kg…) là kiện lớn — gợi ý quy cách hàng loạt KHÔNG đặt thành gói.</summary>
    public const double GoiKgMax = 6;
    public string DvOf(string ma) => QcOf(ma)?.Dv ?? "kiện";

    /// <summary>(tiền tố, size, nhãn) theo quy tắc size-label.js: mã phải đủ 21 ký tự, size từ ký tự 14–17 (hoặc NN/NNN trong tên).</summary>
    public (string Pre, string Size, string Tag) SizeParts(string ma, string ten)
    {
        var m = KeyMa(ma); if (m.Length != 21) return ("", "", "");
        var code = m.Substring(13, 4); string size;
        if (code == "XXXX") size = "";
        else if (_size.TryGetValue(code, out var nm)) size = Regex.Replace(nm.Trim(), @"^size\s+", "", RegexOptions.IgnoreCase).Trim();
        else { var mm = Regex.Match(ten ?? "", @"\d{1,3}\s*\/\s*\d{1,3}"); size = mm.Success ? Regex.Replace(mm.Value, @"\s+", "") : ""; }
        if (size.Length == 0) return ("", "", "");
        var pre = ""; try { pre = _ax.ShortPrefix(m); } catch { pre = ""; }
        return (pre, size, pre.Length > 0 ? pre + " " + size : size);
    }
    /// <summary>Mã rút gọn: "BTP 31/40 (1.8kg x6)"; không quy ra được → "".</summary>
    public string Label(string ma, string ten)
    {
        if (_labelCache.TryGetValue(ma, out var c)) return c;
        var p = SizeParts(ma, ten); var g = GoiY(ten);
        var s = p.Tag.Length > 0 ? p.Tag + (g is { } gy ? " (" + gy.Text + ")" : "") : "";
        _labelCache[ma] = s; return s;
    }
    /// <summary>1.336: như <see cref="LabelParts"/> nhưng mã Thành phẩm chính / tạm (<see cref="KeepFullMa"/>) KHÔNG rút gọn (Tag rỗng) — cùng luật Phiếu in vị trí (<c>KkMa</c>).</summary>
    public (string Tag, string Kg) LabelPartsKk(string ma, string ten)
    {
        if (!Loaded) LoadForRead();
        var p = LabelParts(ma, ten);
        return KeepFullMa(ma) ? ("", p.Kg) : p;
    }
    /// <summary>1.213: tách "NL 90 (8kg x1)" thành mã rút gọn "NL 90" + trọng lượng "8 kg" (Phiếu In vị trí: 2 cột riêng). Không có nhãn → ("", "").</summary>
    public (string Tag, string Kg) LabelParts(string ma, string ten)
    {
        var p = SizeParts(ma, ten); if (p.Tag.Length == 0) return ("", "");
        return (p.Tag, GoiY(ten) is { Kg: > 0 } g ? Nf(g.Kg, 3) + " kg" + (g.Gk > 1 ? " x " + g.Gk : "") : "");   // 1.238: giữ cả "x 6" (gói / kiện) — "1.8 kg x 6"
    }
    /// <summary>Nhóm dùng chung pallet = cùng loại hàng + cùng size; không xác định → "" (mỗi mã 1 nhóm).</summary>
    public string GrpOf(string ma, string ten) { var p = SizeParts(ma, ten); return p.Size.Length > 0 ? (p.Pre.Length > 0 ? p.Pre : "?") + "|" + p.Size : ""; }
    public static string GrpName(string g) => g.Replace('|', ' ');

    public List<string> KhuList(string kho) => (Config.GetValueOrDefault(kho) ?? new()).Select(e => e.Khu).ToList();
    public List<string> KhoList() => B.Cfg.Keys.ToList();
    public bool HasZ(string kho) => B.Pos.Any(p => p.Kho == kho && p.Z);
    public List<Pos> Scope(string kho, string khu) => B.Pos.Where(p => p.Kho == kho && (khu == "ALL" ? !p.Z : p.Khu == khu)).ToList();
    public Lock? PosLock(Pos p) => Locks.FirstOrDefault(x => x.Kho == p.Kho && x.Khu == (p.Z ? "Z" : p.Khu) && (x.D == 0 || x.D == p.D));
    public bool IsLocked(string kho, string? khu = null) => Locks.Any(x => x.Kho == kho && (khu is null || x.Khu == khu));
    public static string LockName(Lock x) => KhoLabel(x.Kho) + " · " + (x.Khu == "Z" ? "Chưa có vị trí" : "Khu " + x.Khu) + (x.D > 0 ? " · Dãy " + x.D : "");

    // ------------------------------------------------------------------ ghi: cấu hình / quy cách / khóa

    public void SaveConfig(Cfg c)
    {
        RequireEdit(); _session.Viec(PermKey + ".cauhinh");
        var clean = CleanCfg(CfgJson(c));
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetCfg] = new JsonArray(new JsonObject { ["id"] = "cfg", ["json"] = "__JSON__" + CfgJson(clean).ToJsonString() }) });
        Config = clean; Rebuild();
        Log("lưu cấu hình kho", string.Join("; ", clean.Select(k => k.Key + ": " + string.Join(",", k.Value.Select(e => $"{e.Khu} {e.D}x{e.K}")))));
    }

    /// <summary>Lưu quy cách cho nhiều mã (đơn vị kiện / gói, gói/kiện). Mã gói cần gói/kiện ≥ 1.</summary>
    public int SaveQc(IEnumerable<(string Ma, string Dv, int Gk)> items)
    {
        RequireEdit(); _session.Viec(PermKey + ".cauhinh");
        var next = QcMap.ToDictionary(k => k.Key, k => k.Value); var n = 0; var ts = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        foreach (var (ma, dv, gk) in items)
        {
            var key = KeyMa(ma); if (key.Length == 0) continue;
            var d = dv == "gói" ? "gói" : "kiện";
            if (d == "gói" && gk < 1) throw new BusinessException($"Mã {key}: tính theo gói thì phải nhập số gói / kiện.");
            next[key] = new Qc { Dv = d, Gk = Math.Max(0, gk), Saved = true, Ts = ts }; n++;
        }
        if (n == 0) return 0;
        var arr = new JsonArray(next.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => (JsonNode)new JsonObject
        {
            ["id"] = k.Key, ["ma"] = k.Key, ["dv"] = k.Value.Dv, ["gk"] = k.Value.Gk > 0 ? k.Value.Gk : "", ["ts"] = k.Value.Ts,
        }).ToArray());
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetQc] = arr });
        QcMap = next; Rebuild();
        Log("lưu quy cách", $"{n} mã");
        return n;
    }

    private void SaveLocks(List<Lock> locks, Dictionary<string, List<StockRow>> snaps)
    {
        var head = new JsonArray(locks.Select(x => (JsonNode)new JsonObject
        {
            ["id"] = x.Id, ["kho"] = x.Kho, ["khu"] = x.Khu, ["d"] = x.D, ["ts"] = x.Ts, ["by"] = x.By, ["note"] = x.Note, ["n"] = snaps.GetValueOrDefault(x.Id)?.Count ?? 0,
        }).ToArray());
        var det = new JsonArray();
        foreach (var x in locks)
        {
            var i = 0;
            foreach (var r in snaps.GetValueOrDefault(x.Id) ?? new())
                det.Add(new JsonObject { ["id"] = x.Id + "#" + i++, ["lk"] = x.Id, ["ma"] = r.Ma, ["ten"] = r.Ten, ["lo"] = r.Lo, ["vt"] = r.Vt, ["sl"] = r.Sl, ["tl"] = r.Tl });
        }
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetLock] = head, [SheetLockD] = det });
    }
    /// <summary>Khóa kiểm kê các phần (kho, khu, dãy — dãy 0 = cả khu): chụp số liệu hiện tại, từ đó phần này giữ nguyên tới khi mở khóa.</summary>
    public List<Lock> AddLocks(IEnumerable<(string Kho, string Khu, int D)> parts, string note)
    {
        RequireEdit(); _session.Viec(PermKey + ".cauhinh");
        var list = parts.Distinct().ToList();
        list = list.Where(p => p.D == 0 || !list.Contains((p.Kho, p.Khu, 0))).ToList();   // đã khóa cả khu thì bỏ dãy lẻ
        list = list.Where(p => !Locks.Any(x => x.Kho == p.Kho && x.Khu == p.Khu && (x.D == 0 || x.D == p.D))).ToList();
        if (list.Count == 0) throw new BusinessException("Chưa chọn phần nào để khóa (hoặc đã khóa rồi).");
        var ts = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture); var bas = DateTime.UtcNow.Ticks.ToString("x", CultureInfo.InvariantCulture);
        var added = new List<Lock>(); var snaps = new Dictionary<string, List<StockRow>>(Snaps);
        var i = 0;
        foreach (var p in list.OrderBy(p => p.Kho).ThenBy(p => p.Khu).ThenBy(p => p.D))
        {
            var l = new Lock { Id = "k" + bas + i++, Kho = p.Kho, Khu = p.Khu, D = p.D, Ts = ts, By = UserName, Note = note.Trim() };
            added.Add(l); snaps[l.Id] = RowsOf(Live, p.Kho, p.Khu, p.D).Select(r => r.Clone()).ToList();
        }
        var locks = Locks.Concat(added).ToList();
        SaveLocks(locks, snaps);
        Locks = locks; Snaps = snaps; Rebuild();
        Log("khóa kiểm kê", string.Join(", ", added.Select(LockName)));
        return added;
    }
    public void Unlock(string id)
    {
        RequireEdit(); _session.Viec(PermKey + ".cauhinh");
        var l = Locks.FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không thấy khóa này (vừa mở ở máy khác?).");
        var locks = Locks.Where(x => x.Id != id).ToList(); var snaps = new Dictionary<string, List<StockRow>>(Snaps); snaps.Remove(id);
        SaveLocks(locks, snaps);
        Locks = locks; Snaps = snaps; Rebuild();
        Log("mở khóa kiểm kê", LockName(l));
    }

    // ------------------------------------------------------------------ xuất Excel danh sách vị trí

    public void ExportList(string path, List<Pos> list)
    {
        RequireExport();
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Vi tri kho");
        var head = new[] { "Vị trí", "Kho", "Khu", "Dãy", "Tầng", "Khoang", "Trạng thái", "Mã hàng", "Mã rút gọn", "Tên hàng", "Lô", "Số lượng", "Đơn vị", "Net (kg)", "Tổng SL vị trí", "Pallet vị trí", "Pallet tầng", "Số khoang", "Vượt mức", "Ngày nhập" };
        for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
        var r = 2;
        foreach (var p in list)
        {
            B.Tang.TryGetValue(p.TangKey, out var m);
            void Base()
            {
                ws.Cell(r, 1).Value = p.Code; ws.Cell(r, 2).Value = KhoLabel(p.Kho); ws.Cell(r, 3).Value = p.Khu; ws.Cell(r, 4).Value = p.D; ws.Cell(r, 5).Value = p.T; ws.Cell(r, 6).Value = p.K;
                ws.Cell(r, 7).Value = StatusLabel(Status(p));
                ws.Cell(r, 15).Value = string.Join(" + ", p.Tot.Select(t => t.Sl.ToString(CultureInfo.InvariantCulture) + " " + t.Dv));
                if (!p.Z) ws.Cell(r, 16).Value = p.Pal;
                if (m is not null) { ws.Cell(r, 17).Value = m.Used; ws.Cell(r, 18).Value = m.Nk; }
                ws.Cell(r, 19).Value = IsOver(p, B) ? "Có" : "";
            }
            if (p.It.Count == 0) { Base(); r++; }
            else foreach (var x in p.It)
            {
                Base();
                ws.Cell(r, 8).Value = x.Ma; ws.Cell(r, 9).Value = Label(x.Ma, x.Ten); ws.Cell(r, 10).Value = x.Ten; ws.Cell(r, 11).Value = x.Lo; ws.Cell(r, 20).Value = NgayNhap(x.Lo);
                ws.Cell(r, 12).Value = x.Sl; ws.Cell(r, 13).Value = x.Dv; ws.Cell(r, 14).Value = x.Net; r++;
            }
        }
        var rng = ws.Range(1, 1, Math.Max(1, r - 1), head.Length);
        rng.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; rng.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.Row(1).Style.Font.Bold = true; ws.Row(1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8E8E8");
        ws.SheetView.FreezeRows(1); ws.Columns().AdjustToContents(1, Math.Min(r, 400));
        wb.SaveInPlace(path);
        Log("xuất Excel danh sách vị trí", Path.GetFileName(path));
    }

    // ------------------------------------------------------------------ Phiếu In vị trí (kiểm kê)

    public sealed class KkLine
    {
        public string Code = "", Pos = "", G = "", Lb = "", Mv = "", M0 = "", T0 = "", Ma = "", Tl = "", Sl = "", Ghi = "", Lo = "";
        public bool First, Known;
        public int Gk;   // 1.507: gói/kiện lúc lưu trữ (0 = theo Quy cách hiện tại) — in lại phiếu cũ ra đúng tổng cũ
        public KkLine Clone() => (KkLine)MemberwiseClone();
    }
    public sealed class KkPage { public int N; public bool Tang; public List<KkLine> Rows = new(); }   // 1.258: Tang = trang theo tầng (N = số tầng), không thì N = số dãy
    public sealed class KkSheet
    {
        public string Kho = "", Khu = "", Mode = "so";
        public List<int> Ds = new(), Ts = new();   // 1.507: các dãy / tầng đã chọn (tăng dần, rỗng = tất cả) — chọn được nhiều, cả 2 kiểu in
        public int D => Ds.Count == 1 ? Ds[0] : 0;
        public int T => Ts.Count == 1 ? Ts[0] : 0;
        public bool Tang;   // 1.258: in theo tầng — mỗi tầng 1 trang gồm các dãy đã chọn
        /// <summary>«Dãy 01-03» · «Tầng 3 · Dãy 01-03» · «Mọi tầng»…</summary>
        public string PhamVi => SoDoService.PhamVi(Tang, Ds, Ts);
        /// <summary>Tên trang trên phiếu, kèm phần đang lọc: in theo tầng ghi các dãy đã chọn, in theo dãy ghi các tầng đã chọn.</summary>
        public string TenTrang(KkPage p) => PageName(p) + (Tang ? Ds.Count > 0 ? " · " + TenDay(Ds) : "" : Ts.Count > 0 ? " · " + TenTang(Ts) : "");
        public List<KkPage> Pages = new(); public bool Dirty, Out;
        private readonly Stack<(List<KkPage> p, bool d)> _hist = new();
        public int History => _hist.Count;
        public void Snap() { Out = false; _hist.Push((Copy(Pages), Dirty)); }
        public bool Undo() { if (_hist.Count == 0) return false; var (p, d) = _hist.Pop(); Pages = p; Dirty = d; return true; }
        public void DropSnap() { if (_hist.Count > 0) _hist.Pop(); }
        private static List<KkPage> Copy(List<KkPage> pg) => pg.Select(p => new KkPage { N = p.N, Tang = p.Tang, Rows = p.Rows.Select(r => r.Clone()).ToList() }).ToList();
        public IEnumerable<(int Pi, int Ri, KkLine L)> All() { for (var i = 0; i < Pages.Count; i++) for (var j = 0; j < Pages[i].Rows.Count; j++) yield return (i, j, Pages[i].Rows[j]); }
        public int MoveCount => Pages.Sum(p => p.Rows.Count(r => r.Mv.Length > 0));
        /// <summary>Phiếu "Vị trí có hàng" (so): bảng trên màn hình không hiện dòng vị trí trống (vẫn giữ trong phiếu làm đích cho "Chuyển"). In / xuất thì có đủ — xem <see cref="PrintRows"/>.</summary>
        public bool Shown(KkLine l) => !(Mode == "so" && l.Ma == "trống");
        public IEnumerable<(int Pi, int Ri, KkLine L)> Visible() => All().Where(x => Shown(x.L));
        /// <summary>1.507 (người dùng 28/12/2026: «khi xuất file hoặc phiếu in thì xuất luôn cả vị trí không có hàng»): các dòng của 1 trang khi in / xuất / lưu trữ,
        /// gồm cả vị trí trống; vị trí trống đã được thêm dòng hàng bằng tay thì không lặp lại dòng trống.</summary>
        public List<KkLine> PrintRows(KkPage pg)
        {
            var co = Pages.SelectMany(p => p.Rows).Where(r => r.Ma != "trống").Select(r => r.Code).ToHashSet();
            return pg.Rows.Where(r => r.Ma != "trống" || !co.Contains(r.Code)).ToList();
        }
        /// <summary>Số vị trí trống sẽ in kèm (phiếu theo sổ sách).</summary>
        public int EmptyCount => Pages.Sum(p => PrintRows(p).Count(r => r.Ma == "trống"));
        /// <summary>Phiếu để ghi tay: "trong" = mọi vị trí, "rong" = chỉ vị trí trống (không có hàng) theo sơ đồ.</summary>
        public bool Blank => Mode is "trong" or "rong";
    }
    /// <summary>1.258: các tầng có trong khu (1 … số tầng lớn nhất của các dãy).</summary>
    public List<int> TangList(string kho, string khu) { var e = (Config.GetValueOrDefault(kho) ?? new()).FirstOrDefault(x => x.Khu == khu); if (e is null) return new(); var mx = Enumerable.Range(1, e.D).Select(d => TangOf(e, d)).DefaultIfEmpty(0).Max(); return Enumerable.Range(1, mx).ToList(); }
    /// <summary>Gom số liền nhau: 1,2,3,7 → «01-03, 07».</summary>
    private static string GomSo(IEnumerable<int> so, bool haiSo)
    {
        string F(int n) => haiSo ? Two(n) : n.ToString(CultureInfo.InvariantCulture);
        var l = so.Distinct().OrderBy(x => x).ToList(); var o = new List<string>();
        for (var i = 0; i < l.Count;)
        {
            var j = i; while (j + 1 < l.Count && l[j + 1] == l[j] + 1) j++;
            if (j - i >= 2) o.Add(F(l[i]) + "-" + F(l[j])); else for (var x = i; x <= j; x++) o.Add(F(l[x]));
            i = j + 1;
        }
        return string.Join(", ", o);
    }
    public static string TenDay(IEnumerable<int> ds) => "Dãy " + GomSo(ds, true);
    public static string TenTang(IEnumerable<int> ts) => "Tầng " + GomSo(ts, false);
    public static string PhamVi(bool tang, IReadOnlyCollection<int> ds, IReadOnlyCollection<int> ts) => tang
        ? (ts.Count > 0 ? TenTang(ts) : "Mọi tầng") + (ds.Count > 0 ? " · " + TenDay(ds) : "")
        : (ds.Count > 0 ? TenDay(ds) : "Mọi dãy") + (ts.Count > 0 ? " · " + TenTang(ts) : "");
    /// <summary>Tên trang phiếu: «Dãy 01» / «Tầng 7».</summary>
    public static string PageName(KkPage p) => p.Tang ? "Tầng " + p.N : "Dãy " + Two(p.N);
    public List<int> DayList(string kho, string khu) { var e = (Config.GetValueOrDefault(kho) ?? new()).FirstOrDefault(x => x.Khu == khu); return e is null ? new() : Enumerable.Range(1, e.D).ToList(); }
    private static string Nf(double v, int d = 2) => v.ToString(d == 3 ? "#,0.###" : "#,0.##", CultureInfo.InvariantCulture);
    private string KkMa(string ma, string ten, bool rut) => rut && !KeepFullMa(ma) && LabelParts(ma, ten).Tag is { Length: > 0 } t ? t : ma;
    private string KkKg(string ma, string ten, double tl) => LabelParts(ma, ten).Kg is { Length: > 0 } k ? k : tl != 0 ? Nf(tl, 3) + " kg" : "";
    public string ShowMa(string ma, string ten, bool rut) => rut && !KeepFullMa(ma) && Label(ma, ten) is { Length: > 0 } l ? l : ma;

    /// <summary>Dựng phiếu: theo sổ sách (mỗi mã 1 dòng, ô trống 1 dòng "trống", kèm đề xuất chuyển hàng lẫn size) hoặc phiếu trống (mỗi ô 1 dòng).</summary>
    public KkSheet BuildKk(string kho, string khu, int d, string mode, bool rut = true, bool tang = false, int tangNo = 0) =>
        BuildKk(kho, khu, d > 0 ? new[] { d } : Array.Empty<int>(), mode, rut, tang, tangNo > 0 ? new[] { tangNo } : Array.Empty<int>());
    /// <summary>1.507: chọn nhiều dãy (<paramref name="ds"/>) và nhiều tầng (<paramref name="ts"/>) cùng lúc; rỗng = tất cả.</summary>
    public KkSheet BuildKk(string kho, string khu, IReadOnlyCollection<int> ds, string mode, bool rut, bool tang, IReadOnlyCollection<int> ts)
    {
        var k = DungKk(kho, khu, ds.Count > 0 ? ds.Distinct().OrderBy(x => x).ToList() : DayList(kho, khu), mode, rut);
        k.Ds = ds.Distinct().OrderBy(x => x).ToList(); k.Ts = ts.Distinct().OrderBy(x => x).ToList();
        if (tang)
        {
            // 1.258: theo tầng — dựng các dãy như thường rồi gom dòng theo tầng của mã vị trí (giữ thứ tự dãy → tầng → khoang)
            var all = k.Pages.SelectMany(p => p.Rows).ToList();
            k.Tang = true;
            k.Pages = (k.Ts.Count > 0 ? k.Ts : TangList(kho, khu)).Select(tg => new KkPage { N = tg, Tang = true, Rows = all.Where(r => SoDoCore.Parse(r.Code)?.T == tg).ToList() }).ToList();
        }
        else if (k.Ts.Count > 0)
            foreach (var p in k.Pages) p.Rows.RemoveAll(r => !k.Ts.Contains(SoDoCore.Parse(r.Code)?.T ?? 0));
        return k;
    }
    private KkSheet DungKk(string kho, string khu, List<int> days, string mode, bool rut)
    {
        var k = new KkSheet { Kho = kho, Khu = khu, Mode = mode };
        var taken = new HashSet<string>(); var sugs = new Dictionary<string, Dictionary<string, string>>();
        var e = (Config.GetValueOrDefault(kho) ?? new()).FirstOrDefault(x => x.Khu == khu);
        foreach (var n in days)
        {
            var pg = new KkPage { N = n };
            if (mode == "rong")
            {
                foreach (var r in KkRows(B.Pos, kho, khu, n)) if (!r.Known) pg.Rows.Add(new KkLine { Code = r.Code, Pos = r.Code, First = true });
            }
            else if (mode == "trong")
            {
                if (e is not null) for (int t = 1, nt = TangOf(e, n); t <= nt; t++) for (var kk = 1; kk <= e.K; kk++) { var c = CodeOf(kho, khu, n, t, kk); pg.Rows.Add(new KkLine { Code = c, Pos = c, First = true }); }   // 1.71: ghi sẵn mã vị trí như phiếu "vị trí trống"
            }
            else
                foreach (var r in KkRows(B.Pos, kho, khu, n))
                {
                    var q = r.Known ? QcOf(r.Ma) : null; var g = r.Known ? (GrpOf(r.Ma, r.Ten) is { Length: > 0 } gg ? gg : KeyMa(r.Ma)) : "";
                    if (r.Known && !sugs.ContainsKey(r.Code)) sugs[r.Code] = MoveSug(B.ByCode.GetValueOrDefault(r.Code), B.Pos, taken, GrpOf);
                    pg.Rows.Add(new KkLine
                    {
                        Code = r.Code, Pos = r.Code, G = g, Lb = r.Known ? Label(r.Ma, r.Ten) : "", Mv = r.Known ? sugs[r.Code].GetValueOrDefault(g) ?? "" : "", First = r.First, Known = r.Known,
                        M0 = r.Known ? r.Ma : "", T0 = r.Known ? r.Ten : "", Lo = r.Lo, Ma = r.Known ? KkMa(r.Ma, r.Ten, rut) : "trống",
                        Tl = r.Known ? KkKg(r.Ma, r.Ten, r.Tl) : "", Sl = r.Known ? Nf(r.Sl0) + " " + (q?.Dv ?? "kiện") : "",
                    });
                }
            k.Pages.Add(pg);
        }
        return k;
    }
    private static (double N, string U)? SlParse(string? v)
    {
        var m = Regex.Match(v ?? "", @"^\s*(-?[\d.,]+)\s*(.*?)\s*$"); if (!m.Success) return null;
        return double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? (n, m.Groups[2].Value) : null;
    }
    /// <summary>Trong 1 vị trí: các dòng cùng nhãn size + cùng trọng lượng + cùng đơn vị → số dòng có thể gộp.</summary>
    public static int MergeCount(KkSheet k, Func<KkLine, bool>? only = null) => MergeGroups(k, only).Sum(g => g.Count - 1);
    /// <summary>1.259: 3 kiểu «Gộp size» — "tam" = chỉ Thành phẩm tạm · "all" = mọi phân loại · "hlso" = các loại KHÔNG phải Thành phẩm chính / tạm
    /// (HLSO, nhập khẩu, gia công, bán thành phẩm…; theo phân loại Tồn kho An An). Dòng nhập tay chưa có mã gốc tính vào "hlso".</summary>
    public Func<KkLine, bool>? MergeKind(string kind) => kind switch
    {
        "tam" => l => TamSet.Contains(KeyMa(l.M0)),
        "hlso" => l => !FullMaSet.Contains(KeyMa(l.M0)),
        _ => null,
    };
    private static List<List<KkLine>> MergeGroups(KkSheet k, Func<KkLine, bool>? only = null)
    {
        var o = new List<List<KkLine>>();
        foreach (var pg in k.Pages)
        {
            var map = new Dictionary<string, List<KkLine>>(); var order = new List<string>();
            foreach (var r in pg.Rows)
            {
                if (r.Ma.Length == 0 || r.Ma == "trống" || r.Code.Length == 0 || SlParse(r.Sl) is not { } q) continue;
                if (only is not null && !only(r)) continue;
                var key = r.Code + "|" + (r.Lb.Length > 0 ? r.Lb : r.Ma) + "|" + r.Tl + "|" + q.U;
                if (!map.TryGetValue(key, out var l)) { map[key] = l = new(); order.Add(key); }
                l.Add(r);
            }
            foreach (var key in order) if (map[key].Count > 1) o.Add(map[key]);
        }
        return o;
    }
    public static int Merge(KkSheet k, Func<KkLine, bool>? only = null)
    {
        var n = 0;
        foreach (var g in MergeGroups(k, only))
        {
            var pg = k.Pages.First(p => p.Rows.Contains(g[0])); var first = g[0]; double tot = 0; var u = ""; var notes = new List<string>();
            foreach (var r in g) { var q = SlParse(r.Sl)!.Value; tot += q.N; u = q.U; if (r.Ghi.Length > 0 && !notes.Contains(r.Ghi)) notes.Add(r.Ghi); }
            first.Sl = Nf(tot) + (u.Length > 0 ? " " + u : ""); first.Ghi = string.Join(" · ", notes);
            for (var j = 1; j < g.Count; j++) if (pg.Rows.Remove(g[j])) n++;
        }
        if (n > 0) k.Dirty = true;
        return n;
    }
    /// <summary>Chuyển nhóm hàng (cùng vị trí gốc + cùng nhóm) của dòng sang dòng "trống" đề xuất — chỉ trên phiếu.</summary>
    public static bool Move(KkSheet k, KkLine src)
    {
        var to = src.Mv; if (to.Length == 0) return false;
        var pg = k.Pages.FirstOrDefault(p => p.Rows.Contains(src)); if (pg is null) return false;
        var rows = pg.Rows.Where(r => r.Pos == src.Pos && r.G == src.G && r.Mv == to).ToList();
        var tp = k.Pages.FirstOrDefault(p => p.Rows.Any(r => r.Code == to && r.Ma == "trống")); if (tp is null) return false;
        var cho = pg.Rows.FindIndex(r => rows.Contains(r)); var goc = src.Pos;
        foreach (var r in rows) pg.Rows.Remove(r);
        if (!k.All().Any(x => x.L.Code == goc)) pg.Rows.Insert(cho, new KkLine { Code = goc, Pos = goc, First = true, Ma = "trống" });   // 1.507: ô vừa chuyển hết hàng → vẫn in là vị trí trống
        foreach (var r in rows) { r.Ghi = (r.Ghi.Length > 0 ? r.Ghi + " · " : "") + "chuyển từ " + r.Pos; r.Code = to; r.Pos = to; r.Mv = ""; }
        var at = tp.Rows.FindIndex(r => r.Code == to && r.Ma == "trống");
        tp.Rows.RemoveAt(at); tp.Rows.InsertRange(at, rows);
        k.Dirty = true; return true;
    }
    public static int MoveAll(KkSheet k)
    {
        var n = 0;
        for (var guard = 0; guard < 500; guard++)
        {
            var f = k.All().FirstOrDefault(x => x.L.Mv.Length > 0).L; if (f is null || !Move(k, f)) break; n++;
        }
        return n;
    }

    /// <summary>1.231: cột Số lượng ở phiếu in bỏ chữ «kiện» ("50 kiện" → "50"); 1.263: bỏ cả chữ «gói» ("5 gói" → "5") — người dùng: "không để chữ gói trên cột số lượng".</summary>
    /// <summary>1.240: ô chỉ gồm số ("1,380", "50") ghi dạng SỐ (định dạng #,##0.##) để bôi đen tính tổng nhanh / SUM được; còn chữ ("5 gói", "70 + 5 gói") giữ chữ.</summary>
    private static void SetNumOrText(ClosedXML.Excel.IXLCell c, string t)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(t ?? "", @"^\d{1,3}(,\d{3})*(\.\d+)?$|^\d+(\.\d+)?$") && double.TryParse(t!.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
        { c.SetValue(d); c.Style.NumberFormat.Format = "#,##0.##"; }
        else c.SetValue(t ?? "");
    }
    public static string SlKhongDonVi(string sl) => System.Text.RegularExpressions.Regex.Replace(sl ?? "", @"\s+(kiện|gói)\s*$", "");

    /// <summary>1.232: tổng 1 vị trí cho phiếu in — 1.235: chỉ «Tổng: n» kiện, không ghi kg; (gói đổi ra kiện theo Quy cách, thiếu quy cách thì ghi riêng «+ n gói»); over = có nhóm cùng mặt hàng + size vượt <see cref="SoDoCore.KienMax"/> kiện.</summary>
    public (string Text, bool Over) PosTotal(IReadOnlyList<KkLine> run)
    {
        double kien = 0, goiRieng = 0; var byGrp = new Dictionary<string, double>(); var any = false;
        foreach (var x in run)
        {
            if (!x.Known || x.Ma == "trống" || SlParse(x.Sl) is not { } q) continue;
            any = true;
            var isGoi = q.U.StartsWith("gói", StringComparison.OrdinalIgnoreCase);
            var gk = !isGoi ? 0 : x.Gk > 0 ? x.Gk : QcOf(x.M0)?.Gk is > 0 and var g0 ? g0 : 0;
            var k1 = isGoi ? (gk > 0 ? q.N / gk : 0) : q.N;
            if (isGoi && gk == 0) goiRieng += q.N; else kien += k1;
            if (k1 > 0) { var key = x.G.Length > 0 ? x.G : x.Lb + "|" + x.Ma; byGrp[key] = byGrp.GetValueOrDefault(key) + k1; }
        }
        if (!any) return ("", false);
        var qty = Nf(Math.Round(kien, 1)) + (goiRieng > 0 ? " + " + Nf(goiRieng) + " gói" : "");
        return (qty, byGrp.Values.Any(v => v > SoDoCore.KienMax));   // 1.235: chỉ số kiện, không chữ «Tổng», không kg (1.237) (không kg)
    }

    /// <summary>1.265 / 1.266: khóa nhóm cho «Tổng VT» theo Mã hóa sản phẩm (10 đoạn của mã 21 ký tự): khác Tên sản phẩm (đoạn 1, ký tự 1–4) / Khách hàng (đoạn 6, ký tự 9–10) / Size (đoạn 8, ký tự 14–17) thì KHÔNG cộng chung; các đoạn khác (mạ băng, trọng lượng, quy cách thùng…) khác nhau vẫn cộng. Mã không đủ 21 ký tự → theo cả mã.</summary>
    public static string TotKey(KkLine x)
    {
        var m = x.M0.Length > 0 ? KeyMa(x.M0) : x.Ma;
        return m.Length == 21 ? m[..4] + "|" + m[8..10] + "|" + m[13..17] : m;
    }
    /// <summary>Giữ thứ tự vị trí, trong mỗi vị trí gom các dòng cùng <see cref="TotKey"/> đứng liền nhau (ổn định).</summary>
    public static List<KkLine> GroupForTotal(List<KkLine> lines)
    {
        var posOrder = new Dictionary<string, int>(); var grpOrder = new Dictionary<(string, string), int>();
        foreach (var x in lines) { posOrder.TryAdd(x.Code, posOrder.Count); grpOrder.TryAdd((x.Code, TotKey(x)), grpOrder.Count); }
        return lines.Select((x, i) => (x, i)).OrderBy(t => posOrder[t.x.Code]).ThenBy(t => grpOrder[(t.x.Code, TotKey(t.x))]).ThenBy(t => t.i).Select(t => t.x).ToList();
    }

    /// <summary>Excel phiếu in vị trí: mỗi dãy / tầng 1 sheet, Times New Roman 15, viền sẵn, A4 đứng vừa 1 trang ngang.
    /// 1.515: <paramref name="gop"/> = mọi dãy / tầng nối tiếp nhau trong 1 sheet, đầu mỗi phần có 1 dòng ghi tên dãy / tầng.</summary>
    public void ExportKk(string path, KkSheet k, DateTime? ngayPhieu = null, bool gop = false)
    {
        RequireExport();
        using var wb = new XLWorkbook();
        var used = new HashSet<string>();
        var hasTot = k.Mode == "so";                    // 1.232: phiếu có số liệu thêm cột «Tổng vị trí» (gộp ô theo vị trí); phiếu trắng giữ nguyên
        var nc = hasTot ? 7 : 6; var cTot = hasTot ? 5 : 0; var cKk = nc - 1; var cGh = nc;
        var ngay = (ngayPhieu ?? DateTime.Today).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        // 1.507: in cả vị trí không có hàng · 1.265: cùng vị trí, các dòng cùng mã đứng liền nhau để Tổng VT tính riêng từng mã
        var phan = k.Pages.Select(pg => (Pg: pg, Lines: hasTot ? GroupForTotal(k.PrintRows(pg)) : k.PrintRows(pg))).Where(x => x.Lines.Count > 0 || k.Pages.Count == 1).ToList();
        gop = gop && phan.Count > 1;
        foreach (var sheet in gop ? new[] { phan } : phan.Select(x => new List<(KkPage Pg, List<KkLine> Lines)> { x }))
        {
            var pg = sheet[0].Pg;
            var name = gop ? "Phieu in vi tri" : pg.Tang ? "Tang " + pg.N : "Day " + Two(pg.N); var nm = name; var i = 2; while (!used.Add(nm.ToLowerInvariant())) nm = name + " " + i++;
            var ws = wb.AddWorksheet(nm);
            ws.Style.Font.FontName = "Times New Roman"; ws.Style.Font.FontSize = 15;
            var title = $"PHIẾU IN VỊ TRÍ — {KhoLabel(k.Kho)} · Khu {k.Khu} · {(gop ? k.PhamVi : k.TenTrang(pg))}";
            var sub = "Ngày: " + ngay + (k.Mode == "rong" ? " · Vị trí trống — ghi tay" : k.Mode == "trong" ? " · Phiếu trống" : "");   // 1.269: bỏ «Theo sổ sách (dữ liệu ngày …)»
            ws.Cell(1, 1).Value = title; ws.Range(1, 1, 1, nc).Merge(); ws.Cell(1, 1).Style.Font.Bold = true; ws.Row(1).Height = 24;
            ws.Cell(2, 1).Value = sub; ws.Range(2, 1, 2, nc).Merge(); ws.Row(2).Height = 21;
            var head = hasTot ? new[] { "Vị trí", "Mã hàng", "Tr.lượng", "Số lượng", "", "Kiểm kê", "Ghi chú" } : new[] { "Vị trí", "Mã hàng", "Tr.lượng", "Số lượng", "Kiểm kê", "Ghi chú" };   // 1.231: Tr.lượng cho gọn + cột Kiểm kê (ghi tay)
            for (var c = 0; c < nc; c++) { var h = ws.Cell(3, c + 1); h.Value = head[c]; h.Style.Font.Bold = true; h.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8E8E8"); h.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; }
            ws.Row(3).Height = 24;
            var r = 4; var dau = new List<int>();   // dau = các dòng ghi tên dãy / tầng khi gộp 1 sheet
            foreach (var (p, lines) in sheet)
            {
                if (gop) { ws.Cell(r, 1).SetValue(PageName(p)); ws.Row(r).Height = 26; dau.Add(r++); }
                var r0 = r;
                foreach (var x in lines)
                {
                    ws.Cell(r, 1).SetValue(x.Code); ws.Cell(r, 2).SetValue(x.Ma == "trống" ? "" : x.Ma); ws.Cell(r, 3).SetValue(x.Tl); SetNumOrText(ws.Cell(r, 4), SlKhongDonVi(x.Sl)); ws.Cell(r, cGh).SetValue(x.Ghi);
                    ws.Row(r).Height = k.Blank ? 30 : 26; r++;   // dòng cao hơn một chút để có chỗ ghi tay
                }
                if (hasTot)   // mẫu B: gộp ô «Tổng vị trí» theo từng vị trí (các dòng liền nhau cùng vị trí)
                    for (var s0 = 0; s0 < lines.Count;)
                    {
                        var e0 = s0; while (e0 + 1 < lines.Count && lines[e0 + 1].Code == lines[s0].Code && TotKey(lines[e0 + 1]) == TotKey(lines[s0])) e0++;
                        if (e0 > s0)   // 1.278: chỉ vị trí có nhóm gộp (≥ 2 dòng cùng mã) mới ghi tổng; dòng đơn để trống
                        {
                            var (txt, over) = PosTotal(lines.GetRange(s0, e0 - s0 + 1));
                            var cell = ws.Cell(r0 + s0, cTot); SetNumOrText(cell, txt); cell.Style.Font.Bold = true;
                            if (over) cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF2D6");
                            var m = ws.Range(r0 + s0, cTot, r0 + e0, cTot); m.Merge();
                        }
                        s0 = e0 + 1;
                    }
                if (!p.Tang) for (var q = 0; q < lines.Count; q++) if (SoDoCore.TangShade(lines[q].Code)) ws.Range(r0 + q, 1, r0 + q, nc).Style.Fill.BackgroundColor = XLColor.FromHtml(SoDoCore.TangShadeHex);   // 1.348
            }
            var last = Math.Max(3, r - 1);
            var tbl = ws.Range(3, 1, last, nc);
            tbl.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; tbl.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            ws.Range(4, 3, last, hasTot ? 5 : 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            ws.Range(4, 1, last, nc).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            var fixedC = hasTot ? 5 : 4;
            if (k.Blank) { ws.Column(1).Width = 20; for (var c = 2; c <= fixedC; c++) ws.Column(c).Width = 17; ws.Column(cKk).Width = 17; ws.Column(cGh).Width = 24; }
            else
            {
                ws.Columns(1, 4).AdjustToContents(3, last); foreach (var col in ws.Columns(1, 4)) col.Width = Math.Max(col.Width * 1.1, 10);
                if (hasTot) ws.Column(cTot).Width = 7;   // 1.278: cột hẹp, không tiêu đề
                ws.Column(cKk).Width = 16; ws.Column(cGh).Width = 24;   // 2 cột ghi tay (Kiểm kê, Ghi chú) để trống rộng
            }
            foreach (var d in dau)
            {
                var c = ws.Range(d, 1, d, nc); c.Merge(); c.Style.Font.Bold = true; c.Style.Fill.BackgroundColor = XLColor.FromHtml("#D9E7F7"); c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            }
            ws.SheetView.FreezeRows(3);
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.PageOrientation = XLPageOrientation.Portrait; ws.PageSetup.FitToPages(1, 0);
            ws.PageSetup.Margins.Left = 0.4; ws.PageSetup.Margins.Right = 0.4; ws.PageSetup.Margins.Top = 0.5; ws.PageSetup.Margins.Bottom = 0.6;
            // 1.239: bỏ chân trang «Trang n / m» (người dùng: "bỏ hiển thị in kiểu trang 2/2")
            ws.PageSetup.SetRowsToRepeatAtTop(3, 3);
        }
        if (wb.Worksheets.Count == 0) wb.AddWorksheet("Trong");
        wb.SaveInPlace(path);
        k.Out = true;
        Log("xuất phiếu in vị trí", Path.GetFileName(path));
    }

    // ------------------------------------------------------------------ 1.72: kết quả 1 trang kiểm kê trên sơ đồ

    /// <summary>Các trang Nhập liệu dạng kiểm kê có cột Vị trí (mới sửa trước).</summary>
    public List<EntryService.PageInfo> KkPages()
    {
        RequireView();
        return _entry.PagesForRead().Where(p => p.Template is not ("nhap-kho" or "xuat-kho" or "trong"))
            .Where(p => { var h = p.Columns.Select(c => c.Header).ToList(); return KiemKe.KiemKeCore.IsKiemKe(h) && KiemKe.KiemKeCore.PageCols(h).ContainsKey("vt"); })
            .OrderByDescending(p => p.UpdatedAt, StringComparer.Ordinal).ToList();
    }

    /// <summary>So 1 trang kiểm kê với sổ theo vị trí (sơ đồ đang nạp, đã áp khóa kiểm kê). Số lượng trên trang tính bằng KIỆN, sổ sách mã đơn vị gói đổi ra kiện theo Quy cách — như Đối chiếu kiểm kê › Theo vị trí.</summary>
    public KiemKe.KiemKeCore.KkMap KkMapOf(string pageId)
    {
        RequireView();
        var p = _entry.PagesForRead().FirstOrDefault(x => x.Id == pageId) ?? throw new BusinessException("Không tìm thấy trang Nhập liệu này (đã xóa?).");
        var page = new KiemKe.KiemKeCore.Page { Id = p.Id, Name = p.Name, Template = p.Template, UpdatedAt = p.UpdatedAt, Columns = p.Columns.Select(c => c.Header).ToList(), Rows = EntryService.ChoApply(p.Columns, _entry.LoadForRead(p), _entry.ChoForRead().Where(c => c.PageId == p.Id)) };   // 1.339: hàng đã hạ chờ xử lý = kệ cũ trống
        return KiemKe.KiemKeCore.MapPage(B, page, QcOf);
    }
}
