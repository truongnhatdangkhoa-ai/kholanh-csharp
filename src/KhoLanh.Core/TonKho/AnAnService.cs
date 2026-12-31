using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// Module Tồn kho An An (C#, thay bản WebView2 ton-kho-an-an.html) — dùng CHUNG database "ton-kho-an-an" với app cũ.
///   • Nạp file Excel an toàn: đọc + kiểm tra → xem trước → nạp (chụp bản hoàn tác trên máy này, ghi nhật ký NapLog, giữ ảnh chụp lần trước để so sánh).
///   • Ngày số liệu, chuyển dòng thủ công, điều kiện lọc tự thêm, Đặc Tính (gộp nhóm), Báo cáo ngoài sổ sách (Kho Gửi tự lấy từ Tồn kho gửi).
///   • Xuất Hàng: tạo phiếu từ dòng của 1 bảng phân loại, trừ / hủy trừ vào cột "Tồn cuối".
///   • Theo Dõi Tồn: ảnh chụp tồn theo tháng + ghi chú.
/// Quyền: m1 (Xem / Xuất / Sửa) — Sửa = nạp file, Đặc tính, chuyển mã, phiếu (như "Quản lý" của app cũ).
/// </summary>
public sealed partial class AnAnService
{
    public const string PermKey = "m1";
    public const string KeyTpcThreshold = "m1_tpc_threshold", SetKhoGuiSig = "m1_khogui_sig", SetNapDays = "nap_keep_days";

    private readonly Func<ISheetSource> _src;
    private readonly Session _session;
    private readonly AuditService _audit;
    private readonly SettingsService? _settings;
    public NapUndoStore Undo { get; }

    public AnAnData D { get; private set; } = new();
    public List<JsonObject> Slips { get; private set; } = new();
    public double SlipSeq { get; private set; } = 1;
    public TheoDoiTon Tdt { get; private set; } = new();
    public bool Loaded { get; private set; }
    /// <summary>File Excel vừa nạp trong phiên này (để bấm đổi sang sheet khác như app cũ).</summary>
    public SheetText.Book? Workbook { get; private set; }
    private string? _openNapId;

    public AnAnService(Func<ISheetSource> source, Session session, AuditService audit, SettingsService? settings = null, NapUndoStore? undo = null)
    { _src = source; _session = session; _audit = audit; _settings = settings; Undo = undo ?? NapUndoStore.Default(); }

    public bool CanView => _session.Can(PermKey, Perm.View);
    public bool CanExport => _session.Can(PermKey, Perm.Export);
    public bool CanEdit => _session.Can(PermKey, Perm.Edit);
    private void RequireEdit() => _session.Require(PermKey, Perm.Edit);
    private string UserName => _session.CurrentUser is { } u ? (u.FullName.Length > 0 ? u.FullName : u.Username) : "";
    private void Log(string action, string detail) { try { _audit.Log(_session.Username, "Tồn kho An An: " + action, detail); } catch { /* nhật ký lỗi không chặn việc chính */ } }
    private static double NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ------------------------------------------------------------------ đọc

    public void Load()
    {
        var src = _src();
        D = AnAnStore.Load(src);
        if (_settings is not null && double.TryParse(_settings.Get(KeyTpcThreshold), NumberStyles.Float, CultureInfo.InvariantCulture, out var th) && th >= 0) D.TpcThreshold = th;
        var px = AnAnStore.ReadJsonCell(src, AnAnStore.SPhieu) as JsonObject;
        Slips = (px?["slips"] as JsonArray ?? new()).OfType<JsonObject>().Select(x => (JsonObject)x.DeepClone()).ToList();
        var seq = Num(px?["seq"]); SlipSeq = double.IsFinite(seq) ? seq : 1;
        Tdt = TheoDoiTon.FromRows(AnAnStore.ReadArr(src, AnAnStore.STheoDoi));
        Loaded = true;
        // Đặc tính mới xuất hiện trong dữ liệu → ghi vào sổ Đặc Tính (như renderDacTinh của app cũ, chỉ người được sửa)
        D.DacTinhBreakdown(out var known);
        if (known && CanEdit) TryWrite(new() { [AnAnStore.SDacTinh] = AnAnStore.DacTinhSheet(D) });
        EnsureTdtSnapshot();
    }

    /// <summary>Theo Dõi Tồn: chụp ảnh tồn tháng hiện tại khi dữ liệu đổi (app cũ chạy sau mỗi lần vẽ trang).</summary>
    public void EnsureTdtSnapshot()
    {
        if (D.TonCu) return;   // 1.529: file cũ dùng lại không đè ảnh chụp tháng
        if (Tdt.EnsureSnapshot(D)) TryWrite(new() { [AnAnStore.STheoDoi] = Tdt.ToRows() });
    }

    private void TryWrite(Dictionary<string, JsonArray?> sheets) { try { _src().Write(AnAnStore.Db, sheets); } catch { /* máy chỉ xem / mất mạng: để lần sau */ } }
    private void Write(Dictionary<string, JsonArray?> sheets) => _src().Write(AnAnStore.Db, sheets);

    public void SaveLoadData() => Write(AnAnStore.LoadDataSheets(D));

    // ------------------------------------------------------------------ nạp file Excel

    public sealed class NapPreview
    {
        public string Path = "", FileName = "", Sha = "", DataDate = "";
        public long Size;
        public SheetText.Book Book = null!;
        public string Sheet = "";
        public AnAnData.Prepared Prepared = null!;
        public NapExcel.Check Check = null!;
        public List<NapExcel.CmpLine> CmpLines = new();
        public List<string> Warns = new();
        public NapExcel.NapLai? Lai;
        public bool TonCu;   // 1.529: file cũ lấy từ Lịch sử nạp, đã có số liệu ngày mới hơn
        public bool Blocking => Check.Errors.Count > 0;
        public bool HasErrRows => Check.Err > 0;
    }

    public NapExcel.Snapshot? CurrentSnapshot()
    {
        if (D.Rows.Count == 0) return null;
        var iMa = D.Headers.FindIndex(h => JsText.Fuzzy(h) == JsText.Fuzzy("Mã hàng")); var iNet = D.Headers.FindIndex(h => JsText.Fuzzy(h) == JsText.Fuzzy("Tồn cuối (NET)"));
        var items = new HashSet<string>(); double kg = 0;
        for (var r = 0; r < D.Rows.Count; r++)
        {
            if (iMa >= 0) { var m = JsText.JsTrim(D.Cell(r, iMa)); if (m.Length > 0) items.Add(m); }
            if (iNet >= 0 && NapExcel.Num(D.Cell(r, iNet)) is double n && !double.IsNaN(n)) kg += n;
        }
        return new NapExcel.Snapshot(D.Rows.Count, items.Count, kg, D.DataDate);
    }

    /// <summary>Bước 1–2: đọc + kiểm tra file (CHƯA đổi gì).</summary>
    /// <param name="lai">1.529: file gốc của đợt nạp cũ (Lịch sử nạp › Dùng lại file này) — lấy lại đúng sheet + ngày số liệu của đợt đó.</param>
    public NapPreview Preview(string path, NapExcel.NapLai? lai = null)
    {
        RequireEdit(); _session.Viec(PermKey + ".nap");
        var bytes = File.ReadAllBytes(path);
        var book = SheetText.Read(path);
        if (book.SheetNames.Count == 0) throw new BusinessException("File không có sheet nào.");
        CotNap.Ap(book, CotNap.Doc(_src(), AnAnStore.Db), MauFile.BatBuocAnAn);   // 1.364: tên cột người dùng đã nhận là cột chuẩn
        var name = System.IO.Path.GetFileName(path);
        var sheet = lai is not null && book.SheetNames.Contains(lai.Sheet) ? lai.Sheet : book.SheetNames[0];
        var P = AnAnData.Prepare(book.Sheets[sheet]);
        var chk = NapExcel.CheckM1(P.Headers, P.Rows, P.HeaderRowIdx + 1, P.Dropped, P.RowNums);
        if (book.SheetNames.Count > 1) chk.Infos.Add($"File có {book.SheetNames.Count} sheet — đang nạp sheet {(sheet == book.SheetNames[0] ? "đầu tiên " : "")}“{sheet}”; bấm tên sheet khác ở Load Data sẽ THAY dữ liệu ngay.");
        chk.Infos.Add("Số thứ tự dòng bên dưới tính từ dòng dữ liệu đầu tiên sau dòng tiêu đề.");
        var dd = lai is { DataDate.Length: > 0 } ? lai.DataDate : DataDate.Guess(name);
        if (dd.Length == 0) chk.Warns.Add("Chưa đoán được ngày số liệu từ tên file — nhớ nhập ở ô “Ngày số liệu” sau khi nạp.");
        var pv = new NapPreview { Path = path, FileName = name, Size = bytes.LongLength, Sha = NapExcel.Sha256(bytes), DataDate = dd, Book = book, Sheet = sheet, Prepared = P, Check = chk };
        var log = NapExcel.ReadLog(_src(), AnAnStore.Db);
        var (same, day) = NapExcel.FindDuplicate(log, pv.Sha, dd);
        var cur = CurrentSnapshot();
        var (lines, cw) = NapExcel.Compare(cur is null ? null : cur with { Date = DataDate.Iso(cur.Date) }, new NapExcel.Snapshot(chk.Total, chk.Items, chk.Kg, DataDate.Iso(dd)));
        pv.CmpLines = lines;
        pv.Warns.AddRange(chk.Warns); pv.Warns.AddRange(cw);
        if (lai is not null) { pv.Lai = lai; pv.TonCu = NapExcel.LaTonCu(log, lai, dd); pv.Warns.Insert(0, NapExcel.NhacDungLai(lai)); }
        else if (same is not null) pv.Warns.Insert(0, $"File này ĐÃ ĐƯỢC NẠP lúc {NapExcel.When(NapExcel.S(same["time"]))} ({Or(NapExcel.S(same["user"]), "?")}{(NapExcel.S(same["host"]).Length > 0 ? " · máy " + NapExcel.S(same["host"]) : "")}). Nạp lại sẽ thay thế đúng số liệu đó — chắc chắn chưa?");
        else if (day is not null) pv.Warns.Insert(0, $"Ngày số liệu {dd} đã được nạp lúc {NapExcel.When(NapExcel.S(day["time"]))} bằng file khác (\"{Or(NapExcel.S(day["fileName"]), "?")}\").");
        return pv;
    }

    private static string Or(string s, string d) => s.Length > 0 ? s : d;

    public int KeepDays
    {
        get { var n = int.TryParse(_settings?.Get(SetNapDays), out var x) ? x : 30; return n is 7 or 15 or 30 ? n : 30; }
        set => _settings?.Set(SetNapDays, value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Bước 3–4: người dùng bấm Nạp → chụp bản hoàn tác + ảnh chụp lần trước, thay dữ liệu, ghi nhật ký.</summary>
    public void Commit(NapPreview pv, bool keepUndo = true)
    {
        RequireEdit(); _session.Viec(PermKey + ".nap");
        if (pv.Blocking) throw new BusinessException("File có lỗi nặng — không nạp được.");
        var src = _src();
        var id = NapExcel.NewId();
        var hasUndo = false;
        if (keepUndo)
        {
            var before = new Dictionary<string, string> { [AnAnStore.SLoadData] = src.Read(AnAnStore.Db, AnAnStore.SLoadData), [AnAnStore.SMeta] = src.Read(AnAnStore.Db, AnAnStore.SMeta) };
            try { Undo.Save(AnAnStore.Db, id, before, null /* 1.436: file gốc lưu chung ở NapGoc */, pv.FileName); hasUndo = true; Undo.Purge(KeepDays); }
            catch (Exception e) { throw new BusinessException("Không lưu được bản hoàn tác: " + e.Message); }
        }
        var t0 = NapExcel.IsoNow();
        // giữ ảnh chụp lần nạp TRƯỚC để so sánh
        try { if (SoSanhNap.SnapSheet(D, NowMs()) is { } snap) Write(new() { [AnAnStore.SSnap] = snap }); } catch { /* không chặn nạp */ }
        Workbook = pv.Book;
        D.Sheets = pv.Book.SheetNames.ToList();
        D.FileName = pv.FileName;
        D.ImportedAt = NowMs();
        D.DataDate = pv.DataDate;
        D.NapId = id; D.TonCu = pv.TonCu;
        ApplySheet(pv.Sheet, pv.Prepared);
        SaveLoadData();
        MauFile.Luu(src, AnAnStore.Db, MauFile.Of(pv, UserName));   // 1.73: nhớ mẫu file
        _openNapId = id;
        var info = CurrentSnapshot() ?? new NapExcel.Snapshot(0, 0, 0, "");
        var log = NapExcel.ReadLog(src, AnAnStore.Db);
        NapExcel.AddEntry(log, new JsonObject
        {
            ["id"] = id, ["time"] = t0, ["user"] = UserName, ["host"] = Environment.MachineName, ["fileName"] = pv.FileName, ["size"] = pv.Size, ["sha"] = pv.Sha,
            ["rows"] = info.Rows, ["items"] = info.Items, ["kg"] = Math.Round(info.Kg * 100) / 100, ["dataDate"] = pv.DataDate, ["sheet"] = pv.Sheet,
            ["status"] = "applied", ["hasUndo"] = hasUndo ? 1 : 0, ["warn"] = pv.Check.Warn, ["err"] = pv.Check.Err,
        });
        TryWrite(new() { [NapExcel.LogSheet] = NapExcel.LogSheetRows(log) });
        Log(pv.TonCu ? "Dùng lại file cũ" : "Nạp file", $"{pv.FileName} · {info.Rows} dòng · ngày số liệu {Or(pv.DataDate, "(chưa có)")}");
        NapGoc.NapGocService.Luu(pv.Path, AnAnStore.Db, "Tồn kho An An", "m1");   // 1.436: giữ file gốc trên máy chủ
        AfterDataChanged();
    }

    private void ApplySheet(string name, AnAnData.Prepared P)
    {
        D.CurrentSheet = name;
        D.Headers = P.Headers; D.Rows = P.Rows; D.NumCells.Clear(); D.ManualAssign.Clear();
        D.HeaderRowInfo = new JsonObject
        {
            ["rowNumber"] = P.HeaderRowIdx + 1, ["skippedRows"] = P.HeaderRowIdx, ["matchScore"] = P.Score,
            ["rawPreview"] = new JsonArray(P.Filtered.Take(6).Select(r => (JsonNode)new JsonArray(r.Select(c => (JsonNode)(c ?? "")).ToArray())).ToArray()),
        };
        D.Invalidate();
    }

    /// <summary>Đổi sang sheet khác của file vừa nạp (THAY dữ liệu ngay như app cũ).</summary>
    public void SwitchSheet(string name)
    {
        RequireEdit(); _session.Viec(PermKey + ".nap");
        if (Workbook is null || !Workbook.Sheets.TryGetValue(name, out var raw)) throw new BusinessException("Chỉ đổi sheet được với file vừa nạp trong lần mở này.");
        ApplySheet(name, AnAnData.Prepare(raw));
        SaveLoadData();
        if (_openNapId is { } id)
        {
            var log = NapExcel.ReadLog(_src(), AnAnStore.Db); var x = log.FirstOrDefault(r => NapExcel.S(r["id"]) == id);
            if (x is not null) { var info = CurrentSnapshot(); x["sheet"] = name; x["rows"] = info?.Rows ?? 0; x["items"] = info?.Items ?? 0; x["kg"] = Math.Round((info?.Kg ?? 0) * 100) / 100; TryWrite(new() { [NapExcel.LogSheet] = NapExcel.LogSheetRows(log) }); }
        }
        AfterDataChanged();
    }

    private void AfterDataChanged()
    {
        D.DacTinhBreakdown(out var known);
        if (known) TryWrite(new() { [AnAnStore.SDacTinh] = AnAnStore.DacTinhSheet(D) });
        EnsureTdtSnapshot();
        DaDoiTon?.Invoke();
    }

    /// <summary>1.525: vừa nạp / đổi sheet / hoàn tác nạp trên máy này — List sản xuất tự lấy lại theo tồn mới.</summary>
    public event Action? DaDoiTon;

    // ------------------------------------------------------------------ lịch sử nạp + hoàn tác

    public List<JsonObject> History() => AnAnData.StableSort(NapExcel.ReadLog(_src(), AnAnStore.Db), (a, b) => string.CompareOrdinal(NapExcel.S(b["time"]), NapExcel.S(a["time"])));

    /// <summary>Chỉ hoàn tác được đợt nạp MỚI NHẤT đang dùng, trên đúng máy đã nạp (còn bản hoàn tác).</summary>
    public bool CanUndo(JsonObject entry, List<JsonObject> log) =>
        CanEdit && NapExcel.LastApplied(log) is { } la && NapExcel.S(la["id"]) == NapExcel.S(entry["id"]) && Undo.Has(AnAnStore.Db, NapExcel.S(entry["id"]));

    public void UndoNap(string id)
    {
        RequireEdit(); _session.Viec(PermKey + ".nap");
        var log = NapExcel.ReadLog(_src(), AnAnStore.Db);
        var x = log.FirstOrDefault(r => NapExcel.S(r["id"]) == id) ?? throw new BusinessException("Không thấy đợt nạp này.");
        if (NapExcel.LastApplied(log) is not { } la || NapExcel.S(la["id"]) != id) throw new BusinessException("Chỉ hoàn tác được đợt nạp mới nhất đang dùng.");
        var data = Undo.Before(AnAnStore.Db, id);
        if (data.Count == 0) throw new BusinessException("Bản hoàn tác trống.");
        Write(data);
        NapExcel.MarkUndone(log, id, UserName);
        TryWrite(new() { [NapExcel.LogSheet] = NapExcel.LogSheetRows(log) });
        Log("Hoàn tác nạp", NapExcel.S(x["fileName"]));
        Workbook = null; _openNapId = null;
        Load();
        DaDoiTon?.Invoke();
    }

    // ------------------------------------------------------------------ so sánh 2 lần nạp

    public (SoSanhNap.Saved Prev, SoSanhNap.Result R)? CompareWithPrevious()
    {
        var prev = SoSanhNap.ReadSaved(AnAnStore.ReadJsonCell(_src(), AnAnStore.SSnap));
        if (prev is null) return null;
        return (prev, SoSanhNap.Compare(prev.Snap, SoSanhNap.SnapNow(D)));
    }

    // ------------------------------------------------------------------ sửa nhỏ

    public void SetDataDate(string raw)
    {
        RequireEdit(); _session.Viec(PermKey + ".nap");
        var v = DataDate.Parse(raw);
        if (JsText.JsTrim(raw).Length > 0 && v.Length == 0) throw new BusinessException("Ngày không hợp lệ — gõ dạng dd/mm/yyyy.");
        if (v == D.DataDate) return;
        D.DataDate = v;
        Write(new() { [AnAnStore.SMeta] = AnAnStore.JsonCell(AnAnStore.MetaJson(D)) });
        if (NapExcel.LogWithDate(_src(), AnAnStore.Db, D.NapId, v) is { } lg) TryWrite(new() { [NapExcel.LogSheet] = lg });
        EnsureTdtSnapshot();
    }

    public void SetTpcThreshold(double n)
    {
        D.TpcThreshold = double.IsFinite(n) && n >= 0 ? n : AnAnData.TpcThresholdDefault;
        D.Invalidate();
        _settings?.Set(KeyTpcThreshold, D.TpcThreshold.ToString(CultureInfo.InvariantCulture));
    }





    public void RemoveCustomFilter(string modId, int index)
    {
        RequireEdit();
        var raw = D.CustomRaw.ToDictionary(k => k.Key, k => k.Value.ToList());
        if (raw.TryGetValue(modId, out var list) && index >= 0 && index < list.Count) list.RemoveAt(index);
        D.SetCustom(raw);
        Write(new() { [AnAnStore.SCustom] = AnAnStore.CustomSheet(D) });
    }

    // ------------------------------------------------------------------ 1.406: quy tắc phân bổ người dùng tự lập (tab Điều kiện lọc)

    public bool CanEditRules => _session.Can(QuyTacPhanBo.PermKey, Perm.Edit) && CanView;

    private void WriteRules(List<QuyTac> rules, string action, string detail)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        Write(new() { [QuyTacPhanBo.Sheet] = AnAnStore.JsonCell(QuyTacPhanBo.ToJson(rules, D.Nhom)) });
        D.SetRules(rules);
        Log(action, detail);
    }

    /// <summary>Thêm mới (Id chưa có) hoặc thay quy tắc cùng Id.</summary>
    public void SaveRule(QuyTac r)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        if (QuyTacPhanBo.Validate(r) is { } err) throw new BusinessException(err);
        if (!AnAnData.FilterOrder.Contains(r.Target)) throw new BusinessException("Nhóm đích không hợp lệ.");
        r = r.Clone(); if (r.Id.Length == 0) r.Id = QuyTacPhanBo.NewId();
        r.By = UserName.Length > 0 ? UserName : _session.Username; r.At = DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var list = D.Rules.Select(x => x.Clone()).ToList(); var k = list.FindIndex(x => x.Id == r.Id);
        if (k >= 0) list[k] = r;
        else
        {   // 1.407: quy tắc mới cụ thể hơn một quy tắc đã có → tự đặt lên trên quy tắc đó (không bị che)
            var at = QuyTacPhanBo.InsertIndex(list, r, q => D.Preview(q)?.Rows);
            list.Insert(at, r);
        }
        WriteRules(list, k >= 0 ? "sửa quy tắc phân bổ" : "thêm quy tắc phân bổ", AnAnData.RuleLabel(r));
    }

    public void RemoveRule(string id)
    {
        var list = D.Rules.Select(x => x.Clone()).ToList(); var r = list.FirstOrDefault(x => x.Id == id); if (r is null) return;
        list.Remove(r); WriteRules(list, "xóa quy tắc phân bổ", AnAnData.RuleLabel(r));
    }

    public void ToggleRule(string id, bool on)
    {
        var list = D.Rules.Select(x => x.Clone()).ToList(); var r = list.FirstOrDefault(x => x.Id == id); if (r is null || r.On == on) return;
        r.On = on; WriteRules(list, on ? "bật quy tắc phân bổ" : "tắt quy tắc phân bổ", AnAnData.RuleLabel(r));
    }

    /// <summary>1.407: đưa quy tắc lên ngay trên quy tắc khác (khi bị quy tắc đó «che»).</summary>
    public void MoveRuleBefore(string id, string beforeId)
    {
        var list = D.Rules.Select(x => x.Clone()).ToList(); var r = list.FirstOrDefault(x => x.Id == id); var b = list.FindIndex(x => x.Id == beforeId);
        if (r is null || b < 0 || list.IndexOf(r) < b) return;
        list.Remove(r); list.Insert(b, r);
        WriteRules(list, "đổi thứ tự quy tắc phân bổ", AnAnData.RuleLabel(r) + $" → số {b + 1}");
    }
    /// <summary>Đổi thứ tự ưu tiên (delta = -1 lên, +1 xuống).</summary>
    public void MoveRule(string id, int delta)
    {
        var list = D.Rules.Select(x => x.Clone()).ToList(); var k = list.FindIndex(x => x.Id == id); var j = k + delta;
        if (k < 0 || j < 0 || j >= list.Count) return;
        (list[k], list[j]) = (list[j], list[k]);
        WriteRules(list, "đổi thứ tự quy tắc phân bổ", AnAnData.RuleLabel(list[j]) + $" → số {j + 1}");
    }

    // ------------------------------------------------------------------ 1.419: nhóm phân loại tự thêm (không có điều kiện mặc định)

    private void WriteNhom(List<NhomMoi> nhom, List<QuyTac> rules, List<MaChuyen>? chuyen, string action, string detail)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        var w = new Dictionary<string, JsonArray?> { [QuyTacPhanBo.Sheet] = AnAnStore.JsonCell(QuyTacPhanBo.ToJson(rules, nhom)) };
        if (chuyen is not null) w[ChuyenMa.Sheet] = AnAnStore.JsonCell(ChuyenMa.ToJson(chuyen));
        Write(w);
        D.Nhom = nhom; NhomTuThem.SetAnAn(nhom);
        if (chuyen is not null) D.ChuyenMa = chuyen;
        D.SetRules(rules);
        Log(action, detail);
    }

    /// <summary>Thêm nhóm mới (tên không trùng nhóm nào). Trả mã nhóm.</summary>
    public string AddNhom(string ten)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        ten = (ten ?? "").Trim();
        if (NhomTuThem.ValidateTen(ten, AnAnData.FilterModules.Select(m => m.Label)) is { } err) throw new BusinessException(err);
        var g = new NhomMoi(NhomTuThem.NewId(), ten);
        WriteNhom(D.Nhom.Append(g).ToList(), D.Rules.Select(x => x.Clone()).ToList(), null, "thêm nhóm phân loại", ten);
        return g.Id;
    }

    public void RenameNhom(string id, string ten)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        ten = (ten ?? "").Trim();
        var old = D.Nhom.FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không tìm thấy nhóm (chỉ đổi tên được nhóm tự thêm).");
        if (old.Ten == ten) return;
        if (NhomTuThem.ValidateTen(ten, AnAnData.FilterModules.Select(m => m.Label).Where(l => l != old.Ten)) is { } err) throw new BusinessException(err);
        WriteNhom(D.Nhom.Select(x => x.Id == id ? x with { Ten = ten } : x).ToList(), D.Rules.Select(x => x.Clone()).ToList(), null, "đổi tên nhóm phân loại", $"{old.Ten} → {ten}");
    }

    /// <summary>Xóa nhóm tự thêm + các quy tắc đưa vào / loại khỏi nhóm đó + mã chuyển sang nhóm đó (dòng về phân loại mặc định).</summary>
    public void RemoveNhom(string id)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        var old = D.Nhom.FirstOrDefault(x => x.Id == id); if (old is null) return;
        var rules = D.Rules.Where(r => r.Target != id).Select(x => x.Clone()).ToList();
        var chuyen = D.ChuyenMa.Any(m => m.Target == id) ? D.ChuyenMa.Where(m => m.Target != id).Select(m => m.Clone()).ToList() : null;
        WriteNhom(D.Nhom.Where(x => x.Id != id).ToList(), rules, chuyen, "xóa nhóm phân loại",
            $"{old.Ten} (bỏ {D.Rules.Count - rules.Count} quy tắc, {D.ChuyenMa.Count - (chuyen?.Count ?? D.ChuyenMa.Count)} mã chuyển)");
    }

    // ------------------------------------------------------------------ 1.410: mã chuyển nhóm (nhớ bền cho các lần nạp sau)

    private void WriteChuyen(List<MaChuyen> list, string action, string detail)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        Write(new() { [ChuyenMa.Sheet] = AnAnStore.JsonCell(ChuyenMa.ToJson(list)) });
        D.ChuyenMa = list; D.Invalidate();
        Log(action, detail);
    }

    /// <summary>Chuyển các dòng (chỉ số dòng Load Data) sang nhóm: lưu theo Mã hàng + Đặc tính + Hợp đồng — file sau có dòng cùng khóa tự vào nhóm đó.</summary>
    public int AddChuyen(IEnumerable<int> rows, string target)
    {
        _session.Require(QuyTacPhanBo.PermKey, Perm.Edit);
        if (!AnAnData.FilterOrder.Contains(target)) throw new BusinessException("Nhóm đích không hợp lệ.");
        var by = UserName.Length > 0 ? UserName : _session.Username; var at = ChuyenMa.Now();
        var tc = D.Col("Tên hàng");
        var add = rows.Where(i => i >= 0 && i < D.Rows.Count).Select(i =>
        {
            var (ma, dt, hd) = D.KeyParts(i);
            return new MaChuyen { Ma = ma, DacTinh = dt, Khoa3 = hd, Ten = tc < 0 ? "" : D.Cell(i, tc), Target = target, By = by, At = at };
        }).Where(m => m.Ma.Length > 0).GroupBy(m => m.Key).Select(g => g.First()).ToList();
        if (add.Count == 0) throw new BusinessException("Dòng đã chọn không có Mã hàng.");
        WriteChuyen(ChuyenMa.Upsert(D.ChuyenMa, add), "chuyển mã sang nhóm", $"{add.Count} mã → {AnAnData.LabelOf(target)}");
        return add.Count;
    }

    /// <summary>Bỏ mã chuyển (về phân loại theo điều kiện / quy tắc).</summary>
    public void RemoveChuyen(IEnumerable<string> keys)
    {
        var ks = keys.ToHashSet();
        var list = D.ChuyenMa.Where(m => !ks.Contains(m.Key)).Select(m => m.Clone()).ToList();
        if (list.Count == D.ChuyenMa.Count) return;
        WriteChuyen(list, "bỏ mã chuyển nhóm", $"{D.ChuyenMa.Count - list.Count} mã");
    }

    /// <summary>Chuyển tay cũ theo số dòng (trước 1.410) → mã chuyển nhớ bền; xóa chuyển tay theo dòng.</summary>
    public int MigrateManual()
    {
        if (D.ManualAssign.Count == 0 || !CanEditRules) return 0;
        var n = 0;
        foreach (var g in D.ManualAssign.Where(kv => kv.Key >= 0 && kv.Key < D.Rows.Count).GroupBy(kv => kv.Value).ToList())
            try { n += AddChuyen(g.Select(kv => kv.Key), g.Key); } catch (BusinessException) { }
        D.ManualAssign.Clear(); D.Invalidate(); SaveLoadData();
        return n;
    }

    public void SaveDacTinh() { _session.Viec(PermKey + ".dactinh"); RequireEdit(); Write(new() { [AnAnStore.SDacTinh] = AnAnStore.DacTinhSheet(D) }); }

    public void AssignGroup(IEnumerable<string> labels, string group) { _session.Viec(PermKey + ".dactinh"); RequireEdit(); D.AssignGroup(labels, group); SaveDacTinh(); }
    public void Ungroup(string key) { _session.Viec(PermKey + ".dactinh"); RequireEdit(); D.Ungroup(key); SaveDacTinh(); }
    public void ClearDacTinh() { _session.Viec(PermKey + ".dactinh"); RequireEdit(); D.ClearDacTinh(); D.DacTinhBreakdown(out _); SaveDacTinh(); }

    public void SetManualValue(string label, double? kg)
    {
        RequireEdit(); _session.Viec(PermKey + ".dactinh");
        D.ManualValues[AnAnData.LabelKey(label)] = kg;
        D.Invalidate();
        Write(new() { [AnAnStore.SNgss] = AnAnStore.NgssSheet(D) });
    }

    // ------------------------------------------------------------------ Kho Gửi (Tồn kho gửi)

    public sealed record KhoGuiInfo(double Kg, int Rows, string DataDate, string ImportedAt) { public string Sig => $"{JsText.JsStr(Kg)}|{Rows}|{DataDate}|{ImportedAt}"; }

    public KhoGuiInfo ReadKhoGui()
    {
        var src = _src();
        JsonArray rows;
        try { rows = JsonNode.Parse(src.Read("ton-kho-gui", "DuLieuChinh")) as JsonArray ?? new(); } catch { rows = new(); }
        double kg = 0;
        foreach (var r in rows.OfType<JsonObject>()) { var w = JsText.LooseNum(AnAnStore.S(r["Trọng Lượng (KG)"])); if (!double.IsNaN(w)) kg += w; }
        string dd = "", ia = "";
        try
        {
            var a = JsonNode.Parse(src.Read("ton-kho-gui", "DuLieuMeta")) as JsonArray;
            if (a is { Count: > 0 } && a[0]?["data"] is JsonValue v && v.TryGetValue<string>(out var cell) && cell.StartsWith(AnAnStore.JsonTag) && JsonNode.Parse(cell[AnAnStore.JsonTag.Length..]) is JsonObject m)
            { dd = AnAnStore.S(m["dataDate"]); ia = AnAnStore.S(m["importedAt"]); }
        }
        catch { /* thiếu meta */ }
        return new KhoGuiInfo(JsText.JsRound(kg * 100) / 100, rows.Count, dd, ia);
    }

    /// <summary>autoSyncKhoGui: Tồn kho gửi đổi (chữ ký khác lần trước) → cập nhật số "Báo Cáo Kho Gửi". Trả về số cũ nếu đã đổi, null nếu không.</summary>
    public (bool Changed, double? Old, KhoGuiInfo Info)? SyncKhoGui(bool force)
    {
        var info = ReadKhoGui();
        if (info.Rows == 0) return null;
        var last = _settings?.Get(SetKhoGuiSig) ?? "";
        if (!force && info.Sig == last) return (false, D.KhoGui, info);
        if (!CanEdit) return (false, D.KhoGui, info);
        var old = D.KhoGui;
        D.ManualValues[AnAnData.LabelKey(AnAnData.KhoGuiLabel)] = info.Kg;
        D.Invalidate();
        Write(new() { [AnAnStore.SNgss] = AnAnStore.NgssSheet(D) });
        _settings?.Set(SetKhoGuiSig, info.Sig);
        return (old is not double o || Math.Abs(o - info.Kg) >= 0.005, old, info);
    }

    // ------------------------------------------------------------------ Xuất Hàng

    public static string SlipId(JsonObject s) => AnAnStore.S(s["id"]);
    public static bool SlipDeducted(JsonObject s) => s["deducted"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    public static List<JsonObject> SlipLines(JsonObject s) => (s["lines"] as JsonArray ?? new()).OfType<JsonObject>().ToList();
    /// <summary>Number(x) của 1 ô JSON (số, chữ số, bool) — đọc được cả nút tạo trong bộ nhớ (int / long / double).</summary>
    public static double Num(JsonNode? n)
    {
        if (n is not JsonValue v) return double.NaN;
        if (v.TryGetValue<string>(out var s)) return JsText.JsNumber(s);
        if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
        return double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN;
    }
    private static double Qty(JsonObject l) { var q = Num(l["qty"]); return double.IsNaN(q) ? 0 : q; }
    public static double SlipTotal(JsonObject s) => SlipLines(s).Sum(l => { var q = Qty(l); return double.IsFinite(q) ? q : 0; });

    private void SaveSlips() => Write(new() { [AnAnStore.SPhieu] = AnAnStore.JsonCell(new JsonObject { ["slips"] = new JsonArray(Slips.Select(x => (JsonNode)x.DeepClone()).ToArray()), ["seq"] = SlipSeq }) });

    /// <summary>Tạo phiếu từ các dòng chọn (chỉ ghi nhận, CHƯA trừ tồn).</summary>
    public JsonObject? CreateSlip(string modId, IReadOnlyDictionary<int, double> qtyByRow, string? label = null, Action<JsonObject>? decorate = null)
    {
        RequireEdit(); _session.Viec(PermKey + ".phieu");
        var cols = D.FilterCols();
        int? Ci(string l) => cols.FirstOrDefault(c => c.Label == l)?.Ci;
        int? cMa = Ci("Mã hàng"), cTen = Ci("Tên hàng"), cSize = Ci("Size"), cHd = Ci("Hợp đồng");
        var lines = new JsonArray();
        foreach (var (i, q) in qtyByRow.OrderBy(k => k.Key))
        {
            if (!(q > 0)) continue;
            string V(int? c) => c is int x ? D.Cell(i, x) : "";
            lines.Add(new JsonObject { ["i"] = i, ["maHang"] = V(cMa), ["tenHang"] = V(cTen), ["size"] = V(cSize), ["hopDong"] = V(cHd), ["qty"] = q });
        }
        if (lines.Count == 0) return null;
        label ??= AnAnData.FilterModules.FirstOrDefault(m => m.Id == modId)?.Label ?? modId;
        var slip = new JsonObject
        {
            ["id"] = "PX-" + ((long)SlipSeq).ToString(CultureInfo.InvariantCulture).PadLeft(4, '0'), ["moduleId"] = modId, ["moduleLabel"] = label,
            ["createdAt"] = NapExcel.IsoNow(), ["lines"] = lines, ["deducted"] = false, ["deductedAt"] = null,
        };
        decorate?.Invoke(slip);
        SlipSeq++;
        Slips.Insert(0, slip);
        SaveSlips();
        Log("Tạo phiếu xuất", $"{SlipId(slip)} · {label} · {lines.Count} dòng");
        return slip;
    }

    private void ApplySlip(JsonObject slip, int sign)
    {
        var ci = D.Headers.FindIndex(h => JsText.Fuzzy(h) == JsText.Fuzzy("Tồn cuối"));
        if (ci == -1) throw new BusinessException("Không tìm thấy cột \"Tồn cuối\" trong dữ liệu Load Data — không thể " + (sign < 0 ? "trừ" : "hủy trừ") + " tồn kho.");
        if (IsNhapSlip(slip)) sign = -sign;   // 1.198: phiếu nhập kho gửi — "trừ" = cộng vào tồn
        foreach (var l in SlipLines(slip))
        {
            var di = Num(l["i"]); var i = double.IsFinite(di) ? (int)di : -1;
            if (i < 0 || i >= D.Rows.Count) continue;
            var cur = JsText.LooseNum(D.Cell(i, ci));
            var row = D.Rows[i];
            if (ci >= row.Length) { Array.Resize(ref row, D.Headers.Count); D.Rows[i] = row; }
            row[ci] = JsText.JsStr((double.IsNaN(cur) ? 0 : cur) + sign * Qty(l));
            D.NumCells.Add(AnAnData.CellKey(i, ci));
        }
        D.Invalidate();
    }

    public void DeductSlip(string id)
    {
        RequireEdit(); _session.Viec(PermKey + ".phieu");
        var s = Slips.FirstOrDefault(x => SlipId(x) == id) ?? throw new BusinessException("Không thấy phiếu " + id);
        if (SlipDeducted(s)) return;
        ApplySlip(s, -1);
        s["deducted"] = true; s["deductedAt"] = NapExcel.IsoNow();
        SaveLoadData(); SaveSlips();
        Log("Trừ tồn kho", id);
        EnsureTdtSnapshot();
    }

    public void UndoSlip(string id)
    {
        RequireEdit(); _session.Viec(PermKey + ".phieu");
        var s = Slips.FirstOrDefault(x => SlipId(x) == id) ?? throw new BusinessException("Không thấy phiếu " + id);
        if (!SlipDeducted(s)) return;
        ApplySlip(s, +1);
        s["deducted"] = false; s["deductedAt"] = null;
        SaveLoadData(); SaveSlips();
        Log("Hủy trừ tồn kho", id);
        EnsureTdtSnapshot();
    }

    // ------------------------------------------------------------------ Theo Dõi Tồn

    public void SaveTdt() => Write(new() { [AnAnStore.STheoDoi] = Tdt.ToRows() });

    /// <summary>Xóa sạch dữ liệu Load Data (giữ Đặc Tính, Báo cáo ngoài sổ sách) — như nút "Xóa dữ liệu" của app cũ.</summary>
    public void ClearLoadData()
    {
        RequireEdit(); _session.Require(Perm.XoaHet);   // 1.482
        D.Headers = new(); D.Rows = new(); D.Sheets = new(); D.CurrentSheet = null; D.FileName = ""; D.ImportedAt = null; D.DataDate = ""; D.TonCu = false; D.NumCells.Clear(); D.ManualAssign.Clear(); D.HeaderRowInfo = null;
        D.Invalidate(); Workbook = null;
        SaveLoadData();
        Log("Xóa dữ liệu Load Data", "");
    }
}
