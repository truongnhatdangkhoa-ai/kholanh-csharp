using System.Globalization;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;
using KhoLanh.Core.ViTri;
using static KhoLanh.Core.KiemKe.KiemKeCore;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// Module Đối chiếu kiểm kê (C#, theo "Số liệu kiểm kê" của app cũ). Database "so-lieu-kiem-ke".
/// CHỈ ĐỌC: Nhập liệu (trang kiểm kê), Tồn theo vị trí + Sơ đồ kho (qua SoDoService), Tổng hợp (tên hàng).
/// 1.256 — NGUỒN RIÊNG: số tồn An An / kế toán / tồn kho gửi đều nạp từ file NGAY TRONG module này (không đọc module Tồn kho An An / Tồn kho gửi):
/// An An = TonChot / TonChotMeta (cùng dạng app cũ), kế toán = CS_KeToan, kho gửi = CS_Gui; mỗi nguồn có bảng ghép mã riêng CS_GhepMa (dùng lại các kỳ sau)
/// và bản trước lần nạp (sheet + "_Truoc") để hoàn tác.
/// GHI (sheet riêng của app mới, tiền tố CS_): trang đã chọn, nguồn, ghép mã, lịch sử + bản chốt.
/// Sửa mã gõ sai ghi thẳng vào trang Nhập liệu nguồn (cần quyền Sửa Nhập liệu).
/// </summary>
public sealed class KiemKeService
{
    public const string Db = "so-lieu-kiem-ke", PermKey = "m9";
    public const string SheetState = "CS_TrangThai", SheetKt = "CS_KeToan", SheetKtMeta = "CS_KeToanMeta", SheetChot = "CS_ChotLichSu", SheetChotBan = "CS_ChotBan", SheetChotXuat = "CS_ChotXuat",
        SheetSnap = "TonChot", SheetSnapMeta = "TonChotMeta", SheetGui = "CS_Gui", SheetGuiMeta = "CS_GuiMeta", SheetGhep = "CS_GhepMa", Truoc = "_Truoc";
    /// <summary>Mã 3 nguồn dữ liệu của tab Nguồn dữ liệu.</summary>
    public const string NguonAn = "an", NguonKt = "kt", NguonGui = "gui";
    private const string DbAn = "ton-kho-an-an";
    private readonly Func<ISheetSource> _src;
    private readonly Session _session;
    private readonly AuditService _audit;
    private readonly EntryService _entry;
    private readonly SoDoService _sodo;

    public KiemKeService(Func<ISheetSource> source, Session session, AuditService audit, EntryService entry, SoDoService sodo)
    { _src = source; _session = session; _audit = audit; _entry = entry; _sodo = sodo; }

    public bool CanView => _session.Can(PermKey, Perm.View);
    public bool CanEdit => _session.Can(PermKey, Perm.Edit);
    public bool CanExport => _session.Can(PermKey, Perm.Export);
    private void RequireView() { if (!CanView) throw new BusinessException("Tài khoản không có quyền xem Kiểm kê."); }
    private void RequireEdit() { if (!CanEdit) throw new BusinessException("Tài khoản không có quyền sửa Kiểm kê (chọn trang, số kế toán, chốt)."); }
    private void RequireExport() { if (!CanExport) throw new BusinessException("Tài khoản không có quyền xuất file Kiểm kê."); }
    private string UserName => _session.CurrentUser is { } u ? (u.FullName.Length > 0 ? u.FullName : u.Username) : "";
    private void Log(string action, string detail) => _audit.Log(_session.Username, "Kiểm kê: " + action, detail);

    // ------------------------------------------------------------------ trạng thái

    public List<Page> Pages { get; private set; } = new();            // mọi trang Nhập liệu có dạng kiểm kê
    public HashSet<string> Chosen { get; private set; } = new();
    public bool LatestOnly { get; private set; }
    public string StockSrc => "snap";                                  // 1.256: chỉ còn nguồn = file nạp ở module này
    public List<string> People { get; private set; } = new();
    public Extracted Ex { get; private set; } = new();
    public string ChotDate { get; private set; } = "";
    /// <summary>Tính tồn kho gửi (module Tồn kho gửi, đổi mã 19 → 21) vào đối chiếu Kế toán.</summary>
    public bool GuiOn { get; private set; }
    public List<KhoGui.Line> GuiRows { get; private set; } = new();
    /// <summary>Bảng ghép mã kho gửi 18–19 ký tự → mã 21 (từ CS_GhepMa nguồn "gui"; dùng cả ở Tồn kho gửi › Chuyển sang An An).</summary>
    public List<(string Gui, string Ma)> GuiMap => GhepOf(NguonGui).Select(kv => (kv.Key, kv.Value)).ToList();
    /// <summary>Bảng ghép mã từng nguồn: mã trong file (đã chuẩn hóa) → mã 21 ký tự.</summary>
    public Dictionary<string, Dictionary<string, string>> Ghep { get; private set; } = new();
    public Dictionary<string, string> GhepOf(string src) => Ghep.TryGetValue(src, out var d) ? d : new();
    public string GuiFile { get; private set; } = "";
    public string GuiDate { get; private set; } = "";
    public KhoGui.Result Gui { get; private set; } = new();
    public string GuiInfo { get; private set; } = "";
    public const string DbCuoiKy = "so-lieu-cuoi-ky", SheetGuiMap = "DC_ChuyenDoi";
    public PhatSinh.Adj Adj { get; private set; } = new();
    public List<Line> Lines { get; private set; } = new();              // dòng kiểm kê dùng để đối chiếu (đã bỏ lần đếm cũ nếu chọn)
    public List<Line> Dropped { get; private set; } = new();
    public List<Recount> Recounts { get; private set; } = new();
    public List<Stock> StockLive { get; private set; } = new();
    public List<Stock> StockSnap { get; private set; } = new();
    public string StockFile { get; private set; } = "";
    public string StockDate { get; private set; } = "";
    public string SnapInfo { get; private set; } = "";
    public List<KtRow> KtRows { get; private set; } = new();
    public KtSet Kt { get; private set; } = new();
    public string KtInfo { get; private set; } = "";
    public Totals T { get; private set; } = new();
    public Sum Summary { get; private set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    public VtCmp? Vt { get; private set; }
    public List<Chot> Chots { get; private set; } = new();
    public bool Loaded { get; private set; }
    /// <summary>Tồn An An đem đi đối chiếu = bản nạp ở module này, mã đã qua bảng ghép mã nguồn An An.</summary>
    public List<Stock> Stock { get; private set; } = new();
    private Dictionary<string, string> _tenMap = new();

    public sealed class Chot { public string Id = "", Kind = "", At = "", By = "", LyDo = "", TonNgay = ""; public int Ver, NMa, NChenh, KtLech; public double KgChenh; }
    public Chot? CurrentChot { get { Chot? cur = null; foreach (var c in Chots.OrderBy(c => c.At, StringComparer.Ordinal)) cur = c.Kind == "chot" ? c : null; return cur; } }
    public bool Locked => CurrentChot is not null;

    private JsonArray Read(string db, string sheet)
    {
        try { return JsonNode.Parse(_src().Read(db, sheet)) as JsonArray ?? new JsonArray(); } catch { return new JsonArray(); }
    }
    private static string S(JsonNode? n) => ViTriService.S(n);
    private static JsonNode? JsonOf(string? s)
    {
        var t = (s ?? "").Trim(); if (t.StartsWith("__JSON__", StringComparison.Ordinal)) t = t[8..];
        try { return JsonNode.Parse(t); } catch { return null; }
    }
    private static double Num0(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : (Num(S(n)) is { } x && !double.IsNaN(x) ? x : 0);
    private static string Iso() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Trang Nhập liệu dạng kiểm kê (dùng làm số liệu kiểm kê) — cũng là danh sách trang ở Kiểm kê › Nhập kiểm kê (1.302).</summary>
    public static bool IsKkPage(EntryService.PageInfo p) => p.Template is not ("nhap-kho" or "xuat-kho" or "trong") && IsKiemKe(p.Columns.Select(c => c.Header));

    /// <summary>1.349: Đối chiếu lấy số CÒN LẠI theo «Tồn kiểm kê» (<see cref="TonKk.AsOf"/>: Số lượng − sổ xuất đến hết <paramref name="day"/>) — chỉ trang có cột «Số lượng còn lại»; trang khác giữ nguyên.</summary>
    public static List<string[]> TonRows(EntryService.PageInfo p, List<string[]> rows, IReadOnlyList<EntryService.SoItem> so, DateTime day)
    {
        if (!p.Columns.Any(c => KiemKeCore.Hk(c.Header) is "soluongconlai" or "slconlai" or "sokienconlai")) return rows;
        try { return TonKk.AsOf(p.Columns, rows, rows.Select((_, i) => (p.Id, i)).ToList(), so, day).Rows; } catch { return rows; }
    }

    // 1.350: Đối chiếu luôn lấy TẤT CẢ trang kiểm kê, số CÒN LẠI tính đến hết «Tồn đến ngày» (mặc định hôm nay).
    private DateTime? _tonNgay; private List<EntryService.SoItem> _soXuat = new();
    private Dictionary<string, (EntryService.PageInfo Info, List<string[]> Rows)> _raw = new();
    public DateTime TonNgay => _tonNgay ?? DateTime.Today;
    /// <summary>Đặt ngày tồn để đối chiếu (null = hôm nay); tính lại số còn lại của mọi trang từ dữ liệu gốc + sổ xuất, không ghi gì vào dữ liệu.</summary>
    public void SetTonNgay(DateTime? day)
    {
        RequireOpen();
        _tonNgay = day?.Date == DateTime.Today ? null : day?.Date;
        foreach (var pg in Pages) if (_raw.TryGetValue(pg.Id, out var r)) pg.Rows = TonRows(r.Info, r.Rows, _soXuat, TonNgay);
        Recompute();
    }

    public void Load()
    {
        RequireView();
        LoadData();
    }
    /// <summary>1.438: đọc dữ liệu không xét quyền Kiểm kê — cho module Kiểm tra vị trí (chỉ đọc, có quyền riêng).</summary>
    internal void LoadData()
    {
        // trang Nhập liệu dạng kiểm kê
        _soXuat = new List<EntryService.SoItem>(); try { _soXuat = _entry.SoList(); } catch { /* không đọc được sổ xuất → dùng số trên trang */ }
        _raw = new();
        Pages = _entry.PagesForRead().Where(IsKkPage)
            .Select(p => { var raw = _entry.LoadForRead(p); _raw[p.Id] = (p, raw); return new Page { Id = p.Id, Name = p.Name, Template = p.Template, UpdatedAt = p.UpdatedAt, Ngay = NgayOf(p.Name, p.CreatedAt), Columns = p.Columns.Select(c => c.Header).ToList(), Rows = TonRows(p, raw, _soXuat, TonNgay), Gop = p.Columns.FindIndex(c => c.Key == EntryService.GopKey) }; })
            .OrderByDescending(p => p.Ngay, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.CurrentCulture).ToList();
        var st = Read(Db, SheetState); var sj = st.Count > 0 && st[0] is JsonObject so ? JsonOf(S(so["data"])) as JsonObject : null;
        Chosen = (sj?["pages"] as JsonArray ?? new JsonArray()).Select(S).Where(x => x.Length > 0).ToHashSet();
        LatestOnly = S(sj?["latest"]) is "true" or "1";
        ChotDate = PhatSinh.IsoOk(S(sj?["chotDate"])) ? S(sj?["chotDate"]) : "";
        GuiOn = S(sj?["gui"]) is "true" or "1";
        LoadGui();
        People = (sj?["people"] as JsonArray ?? new JsonArray()).Select(S).Where(x => x.Length > 0).ToList();
        LoadGhep();
        StockLive = new();   // 1.256: không đọc module Tồn kho An An nữa
        // bản chụp tồn
        StockSnap = Read(Db, SheetSnap).OfType<JsonObject>().Select(o => new Stock
        {
            Ma = S(o["ma"]), Key = NormKey(S(o["ma"])), Ten = S(o["ten"]), Hd = S(o["hd"]), Dt = S(o["dt"]), Nhom = S(o["nhom"]), Ton = Num0(o["ton"]),
            Tl = o["tl"] is null || S(o["tl"]).Length == 0 ? null : Num0(o["tl"]),
        }).Where(s => s.Ma.Length > 0).ToList();
        var sm = Read(Db, SheetSnapMeta); var smj = sm.Count > 0 && sm[0] is JsonObject smo ? JsonOf(S(smo["data"])) as JsonObject : null;
        SnapInfo = smj is null ? "" : $"{S(smj["file"])} (dữ liệu ngày {S(smj["date"])}) · nạp {AtText(S(smj["at"]))}{(S(smj["by"]).Length > 0 ? " · " + S(smj["by"]) : "")}";
        StockFile = S(smj?["file"]); StockDate = S(smj?["date"]);
        // kế toán
        KtRows = Read(Db, SheetKt).OfType<JsonObject>().Select(o => new KtRow(S(o["ma"]), S(o["ten"]), S(o["tl"]), S(o["sl"]), S(o["net"]))).ToList();
        var km = Read(Db, SheetKtMeta); var kmj = km.Count > 0 && km[0] is JsonObject kmo ? JsonOf(S(kmo["data"])) as JsonObject : null;
        KtInfo = kmj is null ? "" : $"{S(kmj["src"])} · {AtText(S(kmj["at"]))}{(S(kmj["by"]).Length > 0 ? " · " + S(kmj["by"]) : "")}";
        // chốt
        Chots = DocChot();
        // tên hàng từ Tổng hợp › Danh sách mã hàng (Ghi chú = tên)
        _tenMap = new();
        foreach (var o in Read("tong-hop", "MaDaTao").OfType<JsonObject>())
        {
            var code = NormKey(S(o["Mã"])); var ten = TongHop.TenHang.Phay(S(o["Ghi chú"])).Trim();
            if (code.Length > 0 && ten.Length > 0) _tenMap.TryAdd(code, ten);
        }
        try { _sodo.LoadForRead(); } catch { /* chưa có dữ liệu vị trí → bỏ phần theo vị trí */ }
        Recompute();
        Loaded = true;
    }
    private Dictionary<string, List<PhanLoaiM1.CustomFilter>> CustomFilters()
    {
        var d = new Dictionary<string, List<PhanLoaiM1.CustomFilter>>();
        var rs = Read(DbAn, "DieuKienTuThem"); if (rs.Count == 0 || rs[0] is not JsonObject ro) return d;
        if (JsonOf(S(ro["data"])) is not JsonObject cj) return d;
        foreach (var kv in cj)
        {
            if (kv.Value is not JsonArray arr) continue;
            d[kv.Key] = arr.OfType<JsonObject>().Select(o => new PhanLoaiM1.CustomFilter { ColLabel = S(o["colLabel"]), Op = S(o["op"]), Value = S(o["value"]), From = (int)Num0(o["from"]), To = (int)Num0(o["to"]) }).ToList();
        }
        return d;
    }
    private List<Chot> DocChot() => Read(Db, SheetChot).OfType<JsonObject>().Select(o => new Chot
        {
            Id = S(o["id"]), Kind = S(o["kind"]), At = S(o["at"]), By = S(o["by"]), LyDo = S(o["lyDo"]), Ver = (int)Num0(o["ver"]), NMa = (int)Num0(o["nMa"]),
            NChenh = (int)Num0(o["nChenh"]), KgChenh = Num0(o["kgChenh"]), KtLech = (int)Num0(o["ktLech"]), TonNgay = S(o["tonNgay"]),
        }).Where(c => c.Kind.Length > 0).ToList();

    /// <summary>1.531: mở / tắt trang vào Tồn kiểm kê (cột «Tồn» ở Danh sách trang) — kỳ đã chốt thì không đổi được.</summary>
    public int SetTon(IEnumerable<string> ids, bool mo)
    {
        Chots = DocChot();   // máy khác có thể vừa chốt / hủy chốt
        if (Locked) throw new BusinessException($"Kỳ kiểm kê đã chốt (bản v{CurrentChot!.Ver}) — hủy chốt trước khi tắt / mở trang vào Tồn kiểm kê.");
        return _entry.SetTon(ids, mo);
    }
    public static string AtText(string iso) => DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
        ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : iso;

    /// <summary>Tính lại toàn bộ từ dữ liệu đã đọc (đổi trang chọn, lần đếm mới nhất, nguồn tồn…).</summary>
    public void Recompute()
    {
        var chosen = Pages.ToList();   // 1.350: luôn mọi trang
        Ex = ExtractRows(chosen, ChotDate);
        Recounts = FindRecount(Ex.Rows);
        if (LatestOnly) { Lines = KiemKeCore.LatestOnly(Ex.Rows, out var d); Dropped = d; } else { Lines = Ex.Rows; Dropped = new(); }
        Stock = StockSnap.Select(MapStock).ToList();
        Kt = MakeKeToan(KtRows.Select(MapKt));
        Adj = PhatSinh.Build(Ex.Mv, Lines, ChotDate);
        Gui = KhoGui.Build(GuiRows, GuiMap);
        T = BuildTotals(Lines, Stock, Kt.Map.Count > 0 ? Kt : null, Adj, GuiOn && Gui.Map.Count > 0 ? Gui.Map : null);
        AddLsx(T.Rows, Lines, Stock);
        foreach (var r in T.Rows) if (r.Ten.Length == 0 && _tenMap.TryGetValue(r.Key, out var t)) r.Ten = t;
        Analyze(T.Rows, Recounts.SelectMany(a => a.Items.Select(x => x.Key)).ToHashSet());
        Summary = Summarize(T.Rows);
        Vt = _sodo.Loaded ? CompareVt(_sodo.B, Lines, _sodo.QcOf) : null;
    }

    // ------------------------------------------------------------------ ghi: lựa chọn / kế toán / bản chụp

    private void SaveState()
    {
        var o = new JsonObject
        {
            ["pages"] = new JsonArray(Chosen.OrderBy(x => x, StringComparer.Ordinal).Select(x => (JsonNode)x).ToArray()), ["latest"] = LatestOnly, ["stock"] = StockSrc, ["chotDate"] = ChotDate, ["gui"] = GuiOn,
            ["people"] = new JsonArray(People.Select(x => (JsonNode)x).ToArray()), ["at"] = Iso(), ["by"] = UserName,
        };
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetState] = new JsonArray(new JsonObject { ["id"] = "cfg", ["data"] = "__JSON__" + o.ToJsonString() }) });
    }
    private void RequireOpen() { if (Locked) throw new BusinessException($"Kỳ kiểm kê đã chốt (bản v{CurrentChot!.Ver}) — hủy chốt trước khi đổi số liệu dùng để đối chiếu."); }

    /// <summary>1.350: chỉ còn tùy chọn «chỉ lấy lần đếm mới nhất» (trang luôn lấy tất cả).</summary>
    public void SetLatestOnly(bool latestOnly)
    {
        RequireEdit(); RequireOpen();
        if (LatestOnly == latestOnly) return;
        LatestOnly = latestOnly; SaveState(); Recompute();
        Log("đổi cách lấy lần đếm", latestOnly ? "chỉ lấy lần đếm mới nhất" : "lấy mọi lần đếm");
    }
    public void SetChosen(IEnumerable<string> ids, bool latestOnly)
    {
        RequireEdit(); RequireOpen();
        Chosen = ids.Where(id => Pages.Any(p => p.Id == id)).ToHashSet(); LatestOnly = latestOnly;
        SaveState(); Recompute();
        Log("chọn trang kiểm kê", $"{Chosen.Count} trang" + (latestOnly ? ", chỉ lấy lần đếm mới nhất" : ""));
    }
    /// <summary>1.256: tồn kho gửi = file nạp ở module này (sheet CS_Gui), KHÔNG đọc module Tồn kho gửi.</summary>
    private void LoadGui()
    {
        GuiRows = Read(Db, SheetGui).OfType<JsonObject>().Select(o => new KhoGui.Line
        {
            Ma = S(o["ma"]), Ten = S(o["ten"]), Lo = S(o["lo"]), Size = S(o["size"]), Phieu = S(o["phieu"]), Ngay = S(o["ngay"]), Kg = Num0(o["kg"]),
            Kien = o["kien"] is null || S(o["kien"]).Length == 0 ? null : Num0(o["kien"]),
        }).Where(r => r.Ma.Trim().Length > 0).ToList();
        var meta = Read(Db, SheetGuiMeta); var mj = meta.Count > 0 && meta[0] is JsonObject mo ? JsonOf(S(mo["data"])) as JsonObject : null;
        GuiFile = S(mj?["file"]); GuiDate = S(mj?["date"]);
        GuiInfo = GuiRows.Count == 0 ? "Chưa nạp file Tồn kho gửi (tab Nguồn dữ liệu)." : $"{GuiFile} · {GuiRows.Count:#,0} dòng" + (GuiDate.Length > 0 ? $" · số liệu ngày {GuiDate}" : "") + (mj is null ? "" : $" · nạp {AtText(S(mj["at"]))}{(S(mj["by"]).Length > 0 ? " · " + S(mj["by"]) : "")}");
    }
    public void SetChotDate(string iso)
    {
        RequireEdit(); RequireOpen();
        var t = (iso ?? "").Trim(); if (t.Length > 0 && !PhatSinh.IsoOk(t)) throw new BusinessException("Ngày chốt tồn phải có dạng năm-tháng-ngày (VD 2026-12-31).");
        ChotDate = t; SaveState(); Recompute(); Log("đặt ngày chốt tồn", t.Length > 0 ? t : "(bỏ)");
    }
    public void SetPeople(IEnumerable<string> people)
    {
        RequireEdit();
        People = people.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList(); SaveState();
    }
    /// <summary>1.220: nguồn tồn = FILE người dùng nạp (đúng mẫu file Tồn kho An An: tiêu đề tự dò, phân loại như module) — chỉ lưu riêng ở Đối chiếu
    /// (cùng chỗ bản chụp tồn), KHÔNG ghi vào module Tồn kho An An.</summary>
    public int LoadStockFile(IReadOnlyList<string> headers, IReadOnlyList<string[]> data, string fileName, string dataDate)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".nap");
        string[] grp;
        try { grp = PhanLoaiM1.Classify(headers.ToList(), data.ToList(), PhanLoaiM1.MovedOf(headers, data, null, Read(DbAn, KhoLanh.Core.TonKho.ChuyenMa.Sheet)), CustomFilters(), PhanLoaiM1.RulesOf(Read(DbAn, KhoLanh.Core.TonKho.QuyTacPhanBo.Sheet)), KhoLanh.Core.TonKho.QuyTacPhanBo.MaHoaOf(Read("tong-hop", "MaHoa"))).Primary; } catch { grp = Array.Empty<string>(); }
        var stock = MakeStock(headers, data, grp);
        if (stock.Count == 0) throw new BusinessException("File không có dòng tồn nào đọc được — cần cột “Mã hàng” và “Tồn cuối” như file Tồn kho An An.");
        var rows = new JsonArray(stock.Select(x => (JsonNode)new JsonObject { ["ma"] = x.Ma, ["ten"] = x.Ten, ["hd"] = x.Hd, ["dt"] = x.Dt, ["nhom"] = x.Nhom, ["ton"] = x.Ton, ["tl"] = x.Tl is { } t ? t : "" }).ToArray());
        var meta = new JsonObject { ["at"] = Iso(), ["file"] = fileName, ["date"] = dataDate, ["n"] = stock.Count, ["origin"] = new JsonObject { ["type"] = "file", ["label"] = "file người dùng nạp" }, ["by"] = UserName };
        WriteWithBackup(new Dictionary<string, JsonArray?> { [SheetSnap] = rows, [SheetSnapMeta] = new JsonArray(new JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });
        StockSnap = stock; SnapInfo = $"{fileName} (dữ liệu ngày {dataDate}) · nạp {AtText(S(meta["at"]))} · {UserName}";
        StockFile = fileName; StockDate = dataDate;
        Recompute();
        Log("nạp file tồn làm nguồn đối chiếu", $"{stock.Count} dòng, file {fileName}");
        return stock.Count;
    }

    public void SaveKeToan(IEnumerable<KtRow> rows, string src)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".nap");
        var list = rows.Where(r => (r.Ma + r.Tl + r.Sl + r.Net).Trim().Length > 0).ToList();
        var arr = new JsonArray(list.Select((r, i) => (JsonNode)new JsonObject { ["id"] = "k" + i, ["ma"] = r.Ma.Trim(), ["ten"] = r.Ten.Trim(), ["tl"] = r.Tl.Trim(), ["sl"] = r.Sl.Trim(), ["net"] = r.Net.Trim() }).ToArray());
        var meta = new JsonObject { ["src"] = src, ["at"] = Iso(), ["by"] = UserName, ["n"] = list.Count };
        WriteWithBackup(new Dictionary<string, JsonArray?> { [SheetKt] = arr, [SheetKtMeta] = list.Count == 0 ? new JsonArray() : new JsonArray(new JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });
        KtRows = list; KtInfo = list.Count == 0 ? "" : $"{src} · {AtText(S(meta["at"]))} · {UserName}";
        Recompute();
        Log("lưu số kế toán", $"{list.Count} dòng ({src})");
    }

    /// <summary>Đọc file Excel kế toán: tìm dòng tiêu đề có “Mã hàng”, lấy Tên hàng, Trọng lượng, Số lượng, Net (hoặc cột kg).</summary>
    /// <summary>Cột file kế toán bắt buộc (1.364: người dùng nhận cột khi file đổi tên — <see cref="TonKho.CotNap"/>, db <see cref="Db"/>).</summary>
    public static readonly TonKho.MauFile.Cot[] BatBuocKeToan =
    {
        new("Mã hàng", "Mã HH", "Mã vật tư", "Mã"), new("Net", "Net kg", "Tổng kg", "Khối lượng"),
    };

    public List<KtRow> ReadKeToan(string path) => ReadKeToanFile(path, TonKho.CotNap.Doc(_src(), Db));

    private static readonly HashSet<string> KtHeaderWords = new() { "mahang", "mahh", "mavattu", "ma", "tenhang", "ten", "trongluong", "tl", "soluong", "sokien", "kiengoi", "sl", "net", "netkg", "kg", "tongkg", "khoiluong", "slkg", "stt", "ngay", "kho", "lsx", "soct", "dvt" };

    public static List<KtRow> ReadKeToanFile(string path, IReadOnlyDictionary<string, List<string>>? alias = null)
    {
        alias ??= new Dictionary<string, List<string>>();
        var hdr = new List<string>(); var hdrN = 0;
        using var wb = TonKho.WorkbookIo.OpenXlsx(path);
        foreach (var ws in wb.Worksheets)
        {
            var used = ws.RangeUsed(); if (used is null) continue;
            int last = used.LastRow().RowNumber(), lastC = used.LastColumn().ColumnNumber();
            for (var h = 1; h <= Math.Min(last, 40); h++)
            {
                var heads = Enumerable.Range(1, lastC).Select(c => Hk(ws.Cell(h, c).GetFormattedString())).ToList();
                // tên gọi khác người dùng đã nhận → tên chuẩn của cột
                foreach (var d in BatBuocKeToan)
                    if (alias.TryGetValue(TonKho.MauFile.Key(d.Label), out var nm) && nm.Count > 0 && !heads.Contains(Hk(d.Label)))
                    { var i = heads.FindIndex(x => x.Length > 0 && nm.Any(a => Hk(a) == x)); if (i >= 0) heads[i] = Hk(d.Label); }
                // dòng tiêu đề để mời người dùng nhận cột: dòng có nhiều tên cột kế toán quen thuộc nhất (≥ 2)
                var all = Enumerable.Range(1, lastC).Select(c => ws.Cell(h, c).GetFormattedString().Trim()).Where(x => x.Length is > 0 and <= 40).ToList();
                var hit = all.Count(x => KtHeaderWords.Contains(Hk(x)));
                if (hit >= 2 && hit > hdrN) { hdrN = hit; hdr = all; }
                var cMa = heads.FindIndex(x => x is "mahang" or "mahh" or "mavattu" or "ma");
                if (cMa < 0) continue;
                int F(params string[] ks) { foreach (var k in ks) { var i = heads.FindIndex(x => x == k); if (i >= 0) return i; } foreach (var k in ks) { var i = heads.FindIndex(x => x.StartsWith(k, StringComparison.Ordinal)); if (i >= 0) return i; } return -1; }
                int cTen = F("tenhang", "ten"), cTl = F("trongluong", "tl"), cSl = F("soluong", "sokien", "kiengoi", "sl"), cNet = F("net", "netkg", "kg", "tongkg", "khoiluong");
                // Mẫu «Form nhập liệu» của kế toán: KIỆN, GÓI = số lượng · NET = trọng lượng 1 kiện / gói · SLKG = tổng kg (= NET × số kiện).
                // Có cột SLKG / Tổng kg riêng thì «Net» của file là trọng lượng đơn vị, không phải tổng kg.
                var cTong = F("slkg", "tongkg");
                if (cTong >= 0 && cTong != cSl) { if (cTl < 0 && cNet >= 0 && cNet != cTong) cTl = cNet; cNet = cTong; }
                if (cSl >= 0 && cSl == cTong) cSl = F("kiengoi", "sokien", "soluong");
                if (cNet < 0 && cSl < 0) continue;
                var o = new List<KtRow>();
                string G(int r, int c) => c < 0 ? "" : ws.Cell(r, c + 1).GetFormattedString().Trim();
                string V(int r, int c) { if (c < 0) return ""; var cell = ws.Cell(r, c + 1); return cell.DataType == XLDataType.Number ? cell.GetDouble().ToString("R", CultureInfo.InvariantCulture) : cell.GetFormattedString().Trim(); }
                for (var r = h + 1; r <= last; r++)
                {
                    var ma = G(r, cMa); if (ma.Length == 0 && V(r, cNet).Length == 0) continue;
                    if (Hk(ma) is "tong" or "tongcong" or "cong") continue;
                    o.Add(new KtRow(ma, G(r, cTen), V(r, cTl), V(r, cSl), V(r, cNet)));
                }
                return o;
            }
        }
        throw new TonKho.CotThieuException($"File “{Path.GetFileName(path)}” không có dòng tiêu đề chứa cột “Mã hàng” và “Net” (hoặc Số lượng).", hdr);
    }

    // ------------------------------------------------------------------ sửa mã gõ sai (ghi vào trang Nhập liệu nguồn)

    /// <summary>Đổi mã của mọi dòng kiểm kê mang khóa <paramref name="key"/> thành <paramref name="to"/> ở trang Nhập liệu nguồn. Trả số dòng đã đổi.</summary>
    public int FixMa(IEnumerable<(string Key, string To)> fixes)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".ma");
        if (!_entry.CanEdit) throw new BusinessException("Sửa mã ghi vào trang Nhập liệu nên cần thêm quyền Full của Nhập kiểm kê.");
        var map = fixes.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().To);
        var n = 0; var pages = new List<string>();
        foreach (var pid in Lines.Where(l => map.ContainsKey(l.Key)).Select(l => l.PageId).Distinct().ToList())
        {
            var info = _entry.PagesForRead().FirstOrDefault(p => p.Id == pid); if (info is null) continue;
            var rows = _entry.LoadForRead(info);
            var cMa = PageCols(info.Columns.Select(c => c.Header)).GetValueOrDefault("ma", -1); if (cMa < 0) continue;
            var changed = 0;
            foreach (var row in rows) if (cMa < row.Length && map.TryGetValue(NormKey(row[cMa]), out var to) && row[cMa].Trim() != to) { row[cMa] = to; changed++; }
            if (changed == 0) continue;
            _entry.Save(info, info.Columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());
            n += changed; pages.Add(info.Name);
        }
        Log("sửa mã kiểm kê theo An An", $"{n} dòng: " + string.Join(", ", map.Select(m => m.Key + " → " + m.Value)));
        Load();
        return n;
    }

    // ------------------------------------------------------------------ chốt kỳ

    public sealed record Check(string Text, string Ok);   // Ok: "ok" · "warn" · "block"
    public List<Check> Readiness()
    {
        var o = new List<Check>
        {
            new(Lines.Count > 0 ? $"Có số liệu kiểm kê ({Pages.Count} trang, {Lines.Count:#,0} dòng)" : "Chưa có trang kiểm kê nào", Lines.Count > 0 ? "ok" : "block"),
            new(Stock.Count > 0 ? "Tồn kho An An: " + SnapInfo : "Chưa nạp file Tồn kho An An (tab Nguồn dữ liệu)", Stock.Count > 0 ? "ok" : "block"),
            new(Kt.Map.Count > 0 ? $"Có số Kế toán ({Kt.Map.Count:#,0} mã)" : "Chưa có số Kế toán (không bắt buộc)", Kt.Map.Count > 0 ? "ok" : "warn"),
            ChoGhep(),
            new(Summary.Open == 0 ? "Không còn mã lệch tồn kho" : $"Còn {Summary.Open} mã lệch ({Summary.KgLech:#,0.00} kg) — vẫn chốt được, bản chốt ghi “chốt còn chênh” kèm lý do", Summary.Open == 0 ? "ok" : "warn"),
            new(Ex.KhongMa + Ex.SoLoi == 0 ? "Dữ liệu kiểm kê không có dòng lỗi" : $"{Ex.KhongMa} dòng có số nhưng thiếu mã, {Ex.SoLoi} dòng số không đọc được", Ex.KhongMa + Ex.SoLoi == 0 ? "ok" : "warn"),
            new(Recounts.Count == 0 ? "Không có vị trí bị đếm ở 2 ngày" : $"{Recounts.Count} nhóm vị trí · mã bị đếm ở ≥ 2 ngày" + (LatestOnly ? " (đang chỉ lấy lần mới nhất)" : " — cân nhắc “Chỉ lấy lần đếm mới nhất”"), Recounts.Count == 0 || LatestOnly ? "ok" : "warn"),
            new(Locked ? $"Kỳ đã chốt (bản v{CurrentChot!.Ver})" : "Kỳ chưa chốt", Locked ? "block" : "ok"),
        };
        return o;
    }
    private Check ChoGhep()
    {
        var parts = new[] { NguonAn, NguonKt, NguonGui }.Select(x => (x, n: GhepList(x).Count(i => i.St is "bad" or "auto"))).Where(x => x.n > 0).Select(x => $"{TenNguon(x.x)} {x.n}").ToList();
        return new(parts.Count == 0 ? "Mã ở các nguồn đều đã ghép" : "Còn mã chưa ghép / chưa xác nhận: " + string.Join(" · ", parts) + " (tab Nguồn dữ liệu › Ghép mã)", parts.Count == 0 ? "ok" : "warn");
    }
    public Chot DoChot(string lyDo)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".chot");
        if (lyDo.Trim().Length == 0) throw new BusinessException("Nhập lý do chốt.");
        if (Lines.Count == 0) throw new BusinessException("Chưa có số liệu kiểm kê để chốt.");
        var ver = Chots.Select(c => c.Ver).DefaultIfEmpty(0).Max() + 1;
        var c = new Chot { Id = "c" + ver, Kind = "chot", Ver = ver, At = Iso(), By = UserName, LyDo = lyDo.Trim(), NMa = T.Rows.Count, NChenh = Summary.Open, KgChenh = Summary.KgLech, KtLech = Summary.KtLech, TonNgay = TonNgay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        var ban = Read(Db, SheetChotBan);
        var i = 0;
        foreach (var r in T.Rows)
            ban.Add(new JsonObject
            {
                ["id"] = $"v{ver}#{i++}", ["ver"] = ver, ["ma"] = r.Ma, ["ten"] = r.Ten, ["kkKien"] = r.KkKien ?? 0, ["kkKg"] = r.KkKg ?? 0,
                ["tonKien"] = r.TonKien is { } tk ? tk : "", ["tonKg"] = r.TonKg is { } tg ? tg : "", ["ktKg"] = r.KtKg is { } kt ? kt : "", ["status"] = r.Status, ["ktStatus"] = r.KtStatus,
            });
        var hist = Read(Db, SheetChot); hist.Add(ChotJson(c));
        // 1.327: lưu kèm danh sách dòng đã xuất tại lúc chốt (sau này dòng bị hoàn xuất / xóa vẫn còn bằng chứng)
        var cx = Read(Db, SheetChotXuat);
        try
        {
            var j = 0;
            foreach (var x in _entry.XuatList(IsKkPage))
                cx.Add(new JsonObject { ["id"] = $"v{ver}#{j++}", ["ver"] = ver, ["trang"] = x.PageName, ["dong"] = x.RowNo, ["vt"] = x.Vt, ["ma"] = x.Ma, ["sl"] = x.Sl, ["ngay"] = x.NgayXuat });
        }
        catch (BusinessException) { /* không có quyền xem Nhập liệu → chốt không kèm danh sách */ }
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetChot] = hist, [SheetChotBan] = ban, [SheetChotXuat] = cx });
        Chots.Add(c);
        Log("chốt kỳ kiểm kê", $"v{ver}, tồn đến {TonNgay:dd/MM/yyyy}, {c.NMa} mã, còn {c.NChenh} mã lệch — lý do: {c.LyDo}");
        return c;
    }
    public void MoChot(string lyDo)
    {
        RequireEdit(); _session.Require(Perm.XoaHet);   // 1.482
        var cur = CurrentChot ?? throw new BusinessException("Kỳ chưa chốt.");
        if (lyDo.Trim().Length == 0) throw new BusinessException("Nhập lý do hủy chốt.");
        var c = new Chot { Id = "m" + cur.Ver + "-" + DateTime.UtcNow.Ticks.ToString("x", CultureInfo.InvariantCulture), Kind = "mo", Ver = cur.Ver, At = Iso(), By = UserName, LyDo = lyDo.Trim() };
        var hist = Read(Db, SheetChot); hist.Add(ChotJson(c));
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetChot] = hist });
        Chots.Add(c);
        Log("hủy chốt kỳ kiểm kê", $"v{cur.Ver} — lý do: {c.LyDo}");
    }
    private static JsonObject ChotJson(Chot c) => new()
    {
        ["id"] = c.Id, ["kind"] = c.Kind, ["ver"] = c.Ver, ["at"] = c.At, ["by"] = c.By, ["lyDo"] = c.LyDo, ["nMa"] = c.NMa, ["nChenh"] = c.NChenh, ["kgChenh"] = c.KgChenh, ["ktLech"] = c.KtLech, ["tonNgay"] = c.TonNgay,
    };
    public sealed record BanRow(string Ma, string Ten, double KkKien, double KkKg, double? TonKien, double? TonKg, double? KtKg, string Status, string KtStatus);
    public sealed record ChotXuatRow(string Trang, int Dong, string Vt, string Ma, string Sl, string Ngay);
    /// <summary>1.327: các dòng đã xuất tại lúc chốt bản <paramref name="ver"/>.</summary>
    public List<ChotXuatRow> ChotXuat(int ver) => Read(Db, SheetChotXuat).OfType<JsonObject>().Where(o => (int)Num0(o["ver"]) == ver)
        .Select(o => new ChotXuatRow(S(o["trang"]), (int)Num0(o["dong"]), S(o["vt"]), S(o["ma"]), S(o["sl"]), S(o["ngay"]))).ToList();
    /// <summary>Các bản chốt còn hiệu lực (chưa bị hủy), cũ → mới.</summary>
    public List<Chot> EffectiveChots() => Chots.Where(c => c.Kind == "chot" && !Chots.Any(m => m.Kind == "mo" && m.Ver == c.Ver && string.CompareOrdinal(m.At, c.At) > 0))
        .OrderBy(c => c.At, StringComparer.Ordinal).ToList();
    public List<BanRow> ChotBan(int ver) => Read(Db, SheetChotBan).OfType<JsonObject>().Where(o => (int)Num0(o["ver"]) == ver)
        .Select(o => new BanRow(S(o["ma"]), S(o["ten"]), Num0(o["kkKien"]), Num0(o["kkKg"]), S(o["tonKien"]).Length > 0 ? Num0(o["tonKien"]) : null, S(o["tonKg"]).Length > 0 ? Num0(o["tonKg"]) : null,
            S(o["ktKg"]).Length > 0 ? Num0(o["ktKg"]) : null, S(o["status"]), S(o["ktStatus"]))).ToList();

    // ------------------------------------------------------------------ xuất Excel

    internal static void Table(IXLWorksheet ws, int top, string[] head, IEnumerable<object?[]> rows, string title)
    {
        ws.Style.Font.FontName = "Times New Roman"; ws.Style.Font.FontSize = 12;
        ws.Cell(1, 1).Value = title; ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 14;
        for (var c = 0; c < head.Length; c++) { var h = ws.Cell(top, c + 1); h.Value = head[c]; h.Style.Font.Bold = true; h.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8E8E8"); h.Style.Alignment.WrapText = true; h.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; }
        var r = top + 1;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = ws.Cell(r, c + 1);
                switch (row[c]) { case null: break; case double d: cell.Value = d; cell.Style.NumberFormat.Format = "#,##0.##"; break; case int n: cell.Value = n; break; default: cell.Value = row[c]!.ToString(); break; }
            }
            r++;
        }
        var rng = ws.Range(top, 1, Math.Max(top, r - 1), head.Length);
        rng.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; rng.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.SheetView.FreezeRows(top); ws.Columns(1, head.Length).AdjustToContents(top, Math.Max(top, r - 1));
        foreach (var col in ws.Columns(1, head.Length)) col.Width = Math.Min(Math.Max(col.Width, 9), 60);
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.FitToPages(1, 0); ws.PageSetup.SetRowsToRepeatAtTop(top, top);
    }
    /// <summary>Báo cáo Excel: đối chiếu An An, kế toán (nếu có), chi tiết kiểm kê, theo vị trí (nếu có).</summary>
    public void ExportReport(string path, IEnumerable<Row>? onlyRows = null)
    {
        RequireExport();
        using var wb = new XLWorkbook();
        var rows = (onlyRows ?? T.Rows.Where(r => r.Status is not (ChiKT or ChiGui))).ToList();
        var src = "Tồn kho An An " + SnapInfo;
        var hasMv = Adj.List.Count > 0;
        var anHead = new List<string> { "Mã hàng", "Tên hàng", "Kiểm kê (kiện)" };
        if (hasMv) anHead.AddRange(new[] { "Nhập sau ngày đếm (kiện)", "Xuất sau ngày đếm (kiện)", "Nhập (kg)", "Xuất (kg)" });
        anHead.AddRange(new[] { "Tồn kho (kiện)", "Chênh (kiện)", "Kiểm kê (kg)", "Tồn kho (kg)", "Chênh (kg)", "Kết quả", "Nguyên nhân (gợi ý)", "Ghi chú" });
        Table(wb.AddWorksheet("Doi chieu An An"), 3, anHead.ToArray(),
            rows.Select(r =>
            {
                var a = new List<object?> { r.Ma, r.Ten, r.KkKien };
                if (hasMv) a.AddRange(new object?[] { r.NhapKien, r.XuatKien, r.NhapKg, r.XuatKg });
                a.AddRange(new object?[] { r.TonKien, r.DKien, r.KkKg, r.TonKg, r.DKg, r.Status, r.Nn?.Label, string.Join("; ", r.Notes) });
                return a.ToArray();
            }),
            $"ĐỐI CHIẾU KIỂM KÊ — TỒN KHO AN AN · {src} · tồn kiểm kê đến hết {TonNgay:dd/MM/yyyy}" + (hasMv ? $" · số kiểm kê đã quy về ngày chốt {ChotDate}" : "") + $" · xuất {DateTime.Now:dd/MM/yyyy HH:mm}");
        if (T.HasKT)
            Table(wb.AddWorksheet("Doi chieu ke toan"), 3, new[] { "Mã hàng", "Tên hàng", "Kiểm kê (kg)", "Kho gửi (kg)", "Tổng (kg)", "Kế toán (Net kg)", "Tổng − Kế toán (kg)", "Kết quả", "Ghi chú" },
                T.Rows.Where(r => r.KtStatus.Length > 0 || r.KtKg is not null).Select(r => new object?[] { r.Ma, r.Ten, r.ChotKg, r.GuiKg, r.TongKg, r.KtKg, r.TongKt, r.KtStatus, string.Join("; ", r.Notes) }),
                $"ĐỐI CHIẾU KIỂM KÊ — KẾ TOÁN · {KtInfo} · tồn kiểm kê đến hết {TonNgay:dd/MM/yyyy}" + (GuiOn ? " · Tổng = kiểm kê + tồn kho gửi" : ""));
        if (GuiOn && Gui.Detail.Count > 0)
            Table(wb.AddWorksheet("Kho gui"), 3, new[] { "Mã kho gửi", "Mã 21 ký tự", "Cách đổi", "Tên hàng", "Số lô", "Size", "Số kiện", "Trọng lượng (kg)", "Ghi chú" },
                Gui.Detail.Select(x => new object?[] { x.MaGui, x.Ma.Length == 21 ? x.Ma : "", x.Via == "tay" ? "Bảng chuyển đổi" : x.Via == "auto" ? "Tự động · " + x.Rule : "Không đổi được", x.Ten, x.Lo, x.Size, x.Kien, x.Kg, x.Why }),
                $"TỒN KHO GỬI (đổi mã 19 → 21 ký tự) · {GuiInfo} · không đổi được: {Gui.Bad.Count} dòng / {Gui.KgBad:#,0.00} kg (không tính vào tổng)");
        if (hasMv)
            Table(wb.AddWorksheet("Phat sinh"), 3, new[] { "Ngày", "Loại", "Mã hàng", "Vị trí", "Số kiện", "Trang", "Dòng", "Xử lý", "Ghi chú" },
                Adj.List.Select(x => new object?[] { x.M.Ngay.Length > 0 ? x.M.Ngay : x.M.NgayRaw, x.M.Type == "x" ? "Xuất" : "Nhập", x.M.Ma, x.M.Vt, x.M.Kien, x.M.Page, x.M.Dong, x.Label, x.Note.Trim() }),
                $"PHÁT SINH NHẬP / XUẤT SAU NGÀY ĐẾM · ngày chốt {(PhatSinh.IsoOk(ChotDate) ? ChotDate : "(chưa đặt)")}");
        Table(wb.AddWorksheet("Chi tiet kiem ke"), 3, new[] { "Ngày", "Trang", "Dòng", "Vị trí", "Mã hàng", "Tên hàng", "Hợp đồng", "Lô", "Số kiện", "Kg" },
            Lines.Select(x => new object?[] { x.Ngay, x.Page, x.Row, x.Vt, x.Ma, x.Ten, x.Hd, x.Lo, x.Kien, x.Kg }), $"CHI TIẾT SỐ LIỆU KIỂM KÊ · {Pages.Count} trang · tồn đến hết {TonNgay:dd/MM/yyyy}");
        if (Vt is not null)
            Table(wb.AddWorksheet("Theo vi tri"), 3, new[] { "Vị trí", "Kết quả", "Mã hàng", "Lô", "Sổ sách (kiện)", "Kiểm kê (kiện)", "Chênh", "Ghi chú" },
                Vt.Cells.Values.Where(c => c.St is VtLech or VtThua or VtChua).OrderBy(c => c.P.Code, StringComparer.Ordinal)
                    .SelectMany(c => c.Items.Count == 0 ? new[] { new object?[] { c.P.Code, VtText(c.St), "", "", c.Exp, c.Cnt, R2(c.Cnt - c.Exp), "" } }
                        : c.Items.Where(i => c.St != VtLech || Math.Abs(i.Diff) > VtTol).Select(i => new object?[] { c.P.Code, VtText(c.St), i.Ma, i.Lo, i.Exp, i.Cnt, i.Diff, i.Note })),
                "ĐỐI CHIẾU THEO VỊ TRÍ — vị trí chưa đếm / lệch / thừa");
        wb.SaveInPlace(path);
        Log("xuất báo cáo Excel", Path.GetFileName(path));
    }
    /// <summary>Phiếu đếm Excel: mỗi lệnh (dãy) 1 sheet — vị trí · mã · lô · sổ sách · cột trống để ghi số đếm.</summary>
    public void ExportOrders(string path, List<Order> orders, bool withBook)
    {
        RequireExport();
        if (!_sodo.Loaded) throw new BusinessException("Chưa đọc được Sơ đồ kho / Tồn theo vị trí.");
        using var wb = new XLWorkbook(); var used = new HashSet<string>();
        foreach (var o in orders)
        {
            var nm = $"{SoDoCore.KhoLabel(o.Kho).Replace("Kho ", "K")} {o.Khu}{SoDoCore.Two(o.D)}"; var name = nm; var i = 2; while (!used.Add(name.ToLowerInvariant())) name = nm + " " + i++;
            var ws = wb.AddWorksheet(name);
            var rows = SoDoCore.KkRows(_sodo.B.Pos, o.Kho, o.Khu, o.D);
            Table(ws, 3, withBook ? new[] { "Vị trí", "Mã hàng", "Lô", "Sổ sách", "Số đếm", "Ghi chú" } : new[] { "Vị trí", "Mã hàng", "Lô", "Số đếm", "Ghi chú" },
                rows.Select(r => withBook
                    ? new object?[] { r.Code, r.Known ? _sodo.ShowMa(r.Ma, r.Ten, true) : "", r.Lo, r.Known ? r.Sl0 : null, null, null }
                    : new object?[] { r.Code, r.Known ? _sodo.ShowMa(r.Ma, r.Ten, true) : "", r.Lo, null, null }),
                $"PHIẾU ĐẾM — {SoDoCore.KhoLabel(o.Kho)} · Khu {o.Khu} · Dãy {SoDoCore.Two(o.D)}" + (o.Nguoi.Length > 0 ? " · Người đếm: " + o.Nguoi : ""));
            ws.Cell(2, 1).Value = $"Ngày đếm: ……/……/………  ·  {o.NExp}/{o.NPos} vị trí có hàng theo sổ sách"; ws.Cell(2, 1).Style.Font.Italic = true;
            ws.Style.Font.FontSize = 13;
            for (var r = 4; r < 4 + rows.Count; r++) ws.Row(r).Height = 22;
            ws.Column(withBook ? 5 : 4).Width = 14; ws.Column(withBook ? 6 : 5).Width = 22;
            ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        }
        if (orders.Count == 0) wb.AddWorksheet("Trong");
        wb.SaveInPlace(path);
        Log("xuất phiếu đếm", $"{orders.Count} lệnh — {Path.GetFileName(path)}");
    }

    // ================================================================== 1.256: nguồn dữ liệu riêng + ghép mã từng nguồn

    /// <summary>Sheet dữ liệu + sheet thông tin của từng nguồn.</summary>
    public static (string Data, string Meta) SheetsOf(string src) => src switch
    {
        NguonAn => (SheetSnap, SheetSnapMeta), NguonKt => (SheetKt, SheetKtMeta), NguonGui => (SheetGui, SheetGuiMeta),
        _ => throw new BusinessException("Nguồn dữ liệu không hợp lệ: " + src),
    };
    public static string TenNguon(string src) => src switch { NguonAn => "Tồn kho An An", NguonKt => "Kế toán", NguonGui => "Tồn kho gửi", _ => src };

    /// <summary>Ghi nguồn mới, chép bản đang có sang sheet "_Truoc" (để Hoàn tác lần nạp).</summary>
    private void WriteWithBackup(Dictionary<string, JsonArray?> sheets)
    {
        var all = new Dictionary<string, JsonArray?>(sheets);
        foreach (var k in sheets.Keys) all[k + Truoc] = Read(Db, k);
        _src().Write(Db, all);
    }
    /// <summary>Có bản trước lần nạp gần nhất (để hoàn tác).</summary>
    public bool CanUndo(string src) { var (d, m) = SheetsOf(src); return Read(Db, d + Truoc).Count > 0 || Read(Db, m + Truoc).Count > 0; }
    /// <summary>Hoàn tác lần nạp gần nhất của nguồn: đổi chỗ bản hiện tại và bản trước (bấm lại = làm lại).</summary>
    public void UndoNguon(string src)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".nap");
        var (d, m) = SheetsOf(src);
        var bd = Read(Db, d + Truoc); var bm = Read(Db, m + Truoc);
        if (bd.Count == 0 && bm.Count == 0) throw new BusinessException("Chưa có lần nạp trước để hoàn tác.");
        _src().Write(Db, new Dictionary<string, JsonArray?> { [d] = bd, [m] = bm, [d + Truoc] = Read(Db, d), [m + Truoc] = Read(Db, m) });
        Load(); Log("hoàn tác lần nạp nguồn", TenNguon(src));
    }
    /// <summary>Xóa dữ liệu 1 nguồn (giữ bản trước để hoàn tác). Bảng ghép mã giữ nguyên.</summary>
    public void XoaNguon(string src)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".nap");
        var (d, m) = SheetsOf(src);
        WriteWithBackup(new Dictionary<string, JsonArray?> { [d] = new JsonArray(), [m] = new JsonArray() });
        Load(); Log("xóa nguồn", TenNguon(src));
    }

    /// <summary>Đọc file báo cáo tồn kho gửi (cùng mẫu module Tồn kho gửi) → dòng (chưa lưu).</summary>
    public static (List<KhoGui.Line> Rows, string Date) ReadGuiFile(string path)
    {
        var book = TonKho.SheetText.Read(path);
        if (book.SheetNames.Count == 0) throw new BusinessException("File không có sheet nào.");
        using var h = TonKhoGui.GuiRaw.Open(path);   // 1.359: mở một lần cho mọi sheet
        foreach (var sh in book.SheetNames)
        {
            var raw = TonKhoGui.GuiRaw.ReadRaw(path, sh, book, h);
            if (ReadGuiRaw(raw) is { Count: > 0 } rows) return (rows, TonKho.DataDate.Guess(Path.GetFileName(path)));
        }
        throw new BusinessException("Không thấy bảng tồn kho gửi theo mẫu (cần cột Mã hàng / Tên hàng / Số lô / Size / Số kiện / Trọng lượng).");
    }
    /// <summary>Bảng (đọc từ file hoặc dán từ Excel) → dòng tồn kho gửi; null / rỗng = không khớp mẫu.</summary>
    public static List<KhoGui.Line>? ReadGuiRaw(IReadOnlyList<object?[]> raw)
    {
        var ex = TonKhoGui.GuiData.Extract(raw);
        return ex?.Rows.Where(r => r.MaHang.Trim().Length > 0)
            .Select(r => new KhoGui.Line { Ma = r.MaHang, Ten = r.TenHang, Lo = r.SoLo, Size = r.Size, Phieu = r.PhieuNhap, Ngay = r.NgayNhapKho, Kg = r.TrongLuong, Kien = r.SoKien }).ToList();
    }
    /// <summary>Lưu tồn kho gửi vào nguồn riêng (THAY bản cũ, giữ bản trước để hoàn tác); bật cộng kho gửi vào đối chiếu kế toán.</summary>
    public int SaveGui(IReadOnlyList<KhoGui.Line> rows, string fileName, string dataDate)
    {
        RequireEdit(); RequireOpen(); _session.Viec(PermKey + ".nap");
        if (rows.Count == 0) throw new BusinessException("Không có dòng tồn kho gửi nào đọc được.");
        var arr = new JsonArray(rows.Select((r, i) => (JsonNode)new JsonObject
        {
            ["id"] = "g" + i, ["ma"] = r.Ma.Trim(), ["ten"] = r.Ten, ["lo"] = r.Lo, ["size"] = r.Size, ["phieu"] = r.Phieu, ["ngay"] = r.Ngay, ["kg"] = r.Kg, ["kien"] = r.Kien is { } k ? k : "",
        }).ToArray());
        var meta = new JsonObject { ["file"] = fileName, ["date"] = dataDate, ["at"] = Iso(), ["by"] = UserName, ["n"] = rows.Count };
        WriteWithBackup(new Dictionary<string, JsonArray?> { [SheetGui] = arr, [SheetGuiMeta] = new JsonArray(new JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });
        LoadGui();
        if (!GuiOn) { GuiOn = true; SaveState(); }
        Recompute();
        Log("nạp tồn kho gửi làm nguồn đối chiếu", $"{rows.Count} dòng, file {fileName}");
        return rows.Count;
    }

    // ---------- 1.379: lấy nhanh từ module Tồn kho An An / Tồn kho gửi (chép MỘT LẦN số gốc của file đã nạp ở module — vẫn là nguồn riêng như 1.256)

    /// <summary>Thông tin file đang có ở module (chỉ đọc phần meta, nhanh): tên file, ngày dữ liệu, giờ nạp. Null = module chưa nạp.</summary>
    public sealed record ModuleNguon(string File, string Date, DateTime? At);
    public const string ModuleAnLabel = "module Tồn kho An An", ModuleGuiLabel = "module Tồn kho gửi";
    public ModuleNguon? ModuleInfo(string src)
    {
        try
        {
            if (src == NguonAn)
            {
                if (TonKho.AnAnStore.ReadJsonCell(_src(), TonKho.AnAnStore.SMeta) is not JsonObject m || (m["headers"] as JsonArray)?.Count is not > 0) return null;
                return new(S(m["fileName"]), S(m["dataDate"]), FromMs(m["importedAt"]));
            }
            if (src == NguonGui)
            {
                if (TonKhoGui.GuiStore.ReadJsonCell(_src(), TonKhoGui.GuiStore.SMeta) is not JsonObject m) return null;
                return new("", S(m["dataDate"]), FromMs(m["importedAt"]));
            }
        }
        catch { }
        return null;
    }
    private static DateTime? FromMs(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var ms) && ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms).LocalDateTime : null;
    /// <summary>Tên "file" ghi vào nguồn khi lấy từ module — để nhận ra nguồn đang dùng có phải bản của module không.</summary>
    public static string ModuleFileLabel(string src, ModuleNguon m) =>
        (src == NguonAn ? ModuleAnLabel : ModuleGuiLabel) + (m.File.Length > 0 ? $" ({m.File})" : "");
    /// <summary>Nguồn đang dùng đúng là bản hiện có ở module (cùng nhãn + cùng ngày dữ liệu)?</summary>
    public bool SameAsModule(string src, ModuleNguon m) => src == NguonAn
        ? StockFile == ModuleFileLabel(src, m) && StockDate == m.Date
        : GuiFile == ModuleFileLabel(src, m) && GuiDate == m.Date;

    /// <summary>Chép dữ liệu Tồn kho An An đang có ở module (dòng LoadData = số gốc của file, chưa trừ phiếu xuất) → nguồn An An của Kiểm kê, đi đúng đường nạp file.</summary>
    public int LayTuModuleAn()
    {
        var m = ModuleInfo(NguonAn) ?? throw new BusinessException("Module Tồn kho An An chưa nạp file nào.");
        var d = TonKho.AnAnStore.Load(_src());
        if (d.Rows.Count == 0) throw new BusinessException("Module Tồn kho An An chưa có dòng dữ liệu nào.");
        return LoadStockFile(d.Headers, d.Rows, ModuleFileLabel(NguonAn, m), m.Date);
    }
    /// <summary>Chép dữ liệu Tồn kho gửi đang có ở module (mọi dòng của file đã nạp, kể cả dòng đã trừ theo phiếu xuất) → nguồn kho gửi của Kiểm kê.</summary>
    public int LayTuModuleGui()
    {
        var m = ModuleInfo(NguonGui) ?? throw new BusinessException("Module Tồn kho gửi chưa nạp file nào.");
        var d = TonKhoGui.GuiStore.Load(_src());
        var rows = d.Rows.Where(r => r.MaHang.Trim().Length > 0)
            .Select(r => new KhoGui.Line { Ma = r.MaHang, Ten = r.TenHang, Lo = r.SoLo, Size = r.Size, Phieu = r.PhieuNhap, Ngay = r.NgayNhapKho, Kg = r.TrongLuong, Kien = r.SoKien }).ToList();
        if (rows.Count == 0) throw new BusinessException("Module Tồn kho gửi chưa có dòng dữ liệu nào.");
        return SaveGui(rows, ModuleFileLabel(NguonGui, m), m.Date);
    }

    // ---------- ghép mã

    /// <summary>Mã trong file → khóa ghép (bỏ khoảng trắng, tiền tố TPC-, viết hoa).</summary>
    public static string GhepKey(string? ma) => KhoGui.NormMa(ma);
    private void LoadGhep()
    {
        var g = new Dictionary<string, Dictionary<string, string>>();
        foreach (var o in Read(Db, SheetGhep).OfType<JsonObject>())
        {
            var src = S(o["src"]); var from = GhepKey(S(o["from"])); var to = GhepKey(S(o["to"]));
            if (src.Length == 0 || from.Length == 0 || to.Length == 0) continue;
            if (!g.TryGetValue(src, out var d)) g[src] = d = new();
            d[from] = to;
        }
        // lần đầu: chép bảng chuyển đổi mã kho gửi đang có (Số liệu cuối kỳ › DC_ChuyenDoi) để khỏi ghép lại
        if (!g.ContainsKey(NguonGui))
        {
            var old = Read(DbCuoiKy, SheetGuiMap).OfType<JsonObject>().Select(o => (GhepKey(S(o["gui"])), GhepKey(S(o["ma"])))).Where(x => x.Item1.Length > 0 && x.Item2.Length == 21).ToList();
            if (old.Count > 0)
            {
                g[NguonGui] = old.GroupBy(x => x.Item1).ToDictionary(x => x.Key, x => x.Last().Item2);
                Ghep = g;
                if (CanEdit) try { SaveGhep(); } catch { /* chỉ đọc / mất kết nối: dùng trong bộ nhớ, lần sau chép lại */ }
                return;
            }
        }
        Ghep = g;
    }
    private void SaveGhep()
    {
        var at = Iso();
        var arr = new JsonArray(Ghep.SelectMany(p => p.Value.OrderBy(x => x.Key, StringComparer.Ordinal).Select(kv => (JsonNode)new JsonObject { ["src"] = p.Key, ["from"] = kv.Key, ["to"] = kv.Value })).ToArray());
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetGhep] = arr });
    }
    private Stock MapStock(Stock s)
    {
        if (!GhepOf(NguonAn).TryGetValue(GhepKey(s.Ma), out var to)) return s;
        return new Stock { Ma = to, Key = NormKey(to), Ten = s.Ten, Dt = s.Dt, Hd = s.Hd, Nhom = s.Nhom, Ton = s.Ton, Tl = s.Tl };
    }
    private KtRow MapKt(KtRow r) => GhepOf(NguonKt).TryGetValue(GhepKey(r.Ma), out var to) ? r with { Ma = to } : r;

    /// <summary>
    /// 1 mã trong nguồn: St = "ok" (đủ 21 ký tự, dùng thẳng) · "tay" (đã ghép / xác nhận) · "auto" (app tự đoán — kho gửi theo Mã hóa sản phẩm, chưa xác nhận)
    /// · "bad" (chưa ghép được → KHÔNG vào đối chiếu). To = mã đem đi đối chiếu.
    /// </summary>
    public sealed record GhepItem(string From, string Ten, string To, string St, string Why, int Rows, double Kg, double Kien);

    public List<GhepItem> GhepList(string src)
    {
        var map = GhepOf(src);
        IEnumerable<(string Ma, string Ten, string Lo, string Size, double Kg, double Kien)> rows = src switch
        {
            NguonAn => StockSnap.Select(s => (s.Ma, s.Ten, "", "", s.Ton * (s.Tl ?? 0), s.Ton)),
            NguonKt => KtRows.Where(r => r.Ma.Trim().Length > 0).Select(r => { double? tl = Num(r.Tl), sl = Num(r.Sl), net = Num(r.Net); if (tl is double a && double.IsNaN(a)) tl = null; if (sl is double b && double.IsNaN(b)) sl = null; if (net is double c && double.IsNaN(c)) net = null; return (r.Ma, r.Ten, "", "", net ?? (sl ?? 0) * (tl ?? 0), sl ?? 0); }),
            NguonGui => GuiRows.Select(r => (r.Ma, r.Ten, r.Lo, r.Size, r.Kg, r.Kien ?? 0)),
            _ => throw new BusinessException("Nguồn dữ liệu không hợp lệ: " + src),
        };
        var o = new List<GhepItem>();
        foreach (var g in rows.GroupBy(r => GhepKey(r.Ma)).Where(g => g.Key.Length > 0))
        {
            var f = g.First(); var rowsN = g.Count(); var kg = Math.Round(g.Sum(x => x.Kg), 4); var kien = Math.Round(g.Sum(x => x.Kien), 4);
            var ten = g.Select(x => x.Ten).FirstOrDefault(t => t.Trim().Length > 0) ?? "";
            if (map.TryGetValue(g.Key, out var to)) { o.Add(new(g.Key, ten, to, "tay", "Đã ghép", rowsN, kg, kien)); continue; }
            if (g.Key.Length == 21) { o.Add(new(g.Key, ten, g.Key, "ok", "", rowsN, kg, kien)); continue; }
            if (src == NguonGui && KhoGui.AutoMa21(g.Key, f.Lo, f.Size) is { } a && a.Ma.Length == 21) { o.Add(new(g.Key, ten, a.Ma, "auto", "Tự đoán theo Mã hóa sản phẩm (" + a.Rule + ")", rowsN, kg, kien)); continue; }
            var why = src == NguonGui && KhoGui.AutoMa21(g.Key, f.Lo, f.Size) is { Why.Length: > 0 } b ? b.Why : $"Mã {g.Key.Length} ký tự (cần 21) — chưa có trong bảng ghép mã";
            o.Add(new(g.Key, ten, "", "bad", why, rowsN, kg, kien));
        }
        return o.OrderBy(x => x.St switch { "bad" => 0, "auto" => 1, "tay" => 2, _ => 3 }).ThenBy(x => x.From, StringComparer.Ordinal).ToList();
    }

    /// <summary>Ghép tay / sửa / bỏ ghép (To rỗng = bỏ). Mã đích phải đủ 21 ký tự.</summary>
    public int SetGhep(string src, IEnumerable<(string From, string To)> items)
    {
        RequireEdit(); RequireOpen(); SheetsOf(src); _session.Viec(PermKey + ".ma");
        if (!Ghep.TryGetValue(src, out var d)) Ghep[src] = d = new();
        var n = 0;
        foreach (var (f0, t0) in items)
        {
            var f = GhepKey(f0); var t = GhepKey(t0);
            if (f.Length == 0) continue;
            if (t.Length == 0) { if (d.Remove(f)) n++; continue; }
            if (t.Length != 21) throw new BusinessException($"Mã đích “{t}” của “{f}” phải đủ 21 ký tự.");
            if (!d.TryGetValue(f, out var cur) || cur != t) { d[f] = t; n++; }
        }
        if (n == 0) return 0;
        SaveGhep(); Recompute();
        Log("ghép mã " + TenNguon(src), $"{n} mã");
        return n;
    }
    /// <summary>Xác nhận các mã app tự đoán (kho gửi) → thành mã đã ghép (dùng lại các kỳ sau).</summary>
    public int ConfirmAuto(string src, IEnumerable<string> froms)
    {
        var want = froms.Select(GhepKey).ToHashSet();
        var list = GhepList(src).Where(x => x.St == "auto" && (want.Count == 0 || want.Contains(x.From))).Select(x => (x.From, x.To)).ToList();
        return list.Count == 0 ? 0 : SetGhep(src, list);
    }

    public SoDoService SoDo => _sodo;
}
