using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.KiemKe;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// 1.406: QUY TẮC PHÂN BỔ do người dùng tự lập cho Tồn kho An An / Tồn kho gửi (tab «Điều kiện lọc»).
/// Điều kiện phân loại mặc định của phần mềm GIỮ NGUYÊN (khóa); quy tắc chỉ thêm vào:
///   • «Đưa vào nhóm» (Kind = in): dòng khớp → về nhóm đích, rời nhóm mặc định (xét trước mặc định, từ quy tắc số 1 xuống, quy tắc đầu tiên khớp quyết định).
///   • «Loại khỏi nhóm» (Kind = out): dòng khớp bị bỏ khỏi nhóm (xét sau mặc định); không còn thuộc nhóm nào thì về nhóm «còn lại»
///     (An An: Thành Phẩm Tạm · Kho gửi: Tôm HLSO).
/// Dòng chuyển tay (An An › Phân Loại › Chuyển dòng chọn sang…) luôn đứng trên mọi quy tắc.
/// Lưu: sheet <see cref="Sheet"/> của database module (1 ô JSON { rules: [...] }) → đồng bộ mọi máy như dữ liệu tồn.
/// </summary>
public sealed class QuyTac
{
    public string Id = "", Ten = "", Kind = "in", Target = "", By = "", At = "";
    /// <summary>true = dòng khớp khi MỘT trong các điều kiện đúng; false = phải đúng TẤT CẢ.</summary>
    public bool Any;
    public bool On = true;
    /// <summary>ĐIỀU KIỆN CHÍNH (bắt buộc, quyết định dòng thuộc nhóm — vd đoạn mã XAI). Quy tắc cũ (trước 1.418): mọi điều kiện ở đây.</summary>
    public List<PhanLoaiM1.CustomFilter> Conds = new();
    /// <summary>1.418: ĐIỀU KIỆN PHỤ (tinh chỉnh — vd không có XTC, khách hàng). Rỗng = không xét. Dòng phải thỏa điều kiện chính VÀ phần phụ.</summary>
    public List<PhanLoaiM1.CustomFilter> Phu = new();
    /// <summary>1.418: false (mặc định) = phải thỏa TẤT CẢ điều kiện phụ; true = chỉ cần MỘT trong các điều kiện phụ.</summary>
    public bool PhuAny;
    public bool IsIn => Kind != "out";
    public IEnumerable<PhanLoaiM1.CustomFilter> AllConds => Conds.Concat(Phu);
    private static List<PhanLoaiM1.CustomFilter> Copy(List<PhanLoaiM1.CustomFilter> l) => l.Select(c => new PhanLoaiM1.CustomFilter { ColLabel = c.ColLabel, Op = c.Op, Value = c.Value, From = c.From, To = c.To }).ToList();
    public QuyTac Clone() => new() { Id = Id, Ten = Ten, Kind = Kind, Target = Target, By = By, At = At, Any = Any, On = On, Conds = Copy(Conds), Phu = Copy(Phu), PhuAny = PhuAny };
}

/// <summary>1.408: một mục của bảng tổ hợp (Tổng hợp › Mã hóa sản phẩm, sheet tong-hop/MaHoa): ký hiệu trong Mã hàng ↔ tên.</summary>
public sealed record KyHieu(string Ma, string Ten);

public static class QuyTacPhanBo
{
    // ------------------------------------------------------------------ 1.408: cột «đoạn mã» theo 10 tổ hợp của Tổng hợp

    /// <summary>Cột ảo «Mã hàng · Mạ băng (ký tự 11–13)»… — so đúng đoạn ký tự đó của Mã hàng; giá trị gõ ký hiệu (TGC) hoặc tên (Tôm gia công).</summary>
    public static readonly (int Seg, string Label, int Offset, int Length)[] SegCols =
        TongHop.TongHopService.Segs.Select(s => (s.Seg, $"Mã hàng · {s.Name} ({s.Range.Replace("Ký tự", "ký tự")})", TongHop.TongHopService.Offset(s.Seg), s.Length)).ToArray();
    public static (int Seg, string Label, int Offset, int Length)? SegOf(string col) { foreach (var c in SegCols) if (c.Label == col) return c; return null; }

    /// <summary>Đọc bảng tổ hợp (sheet MaHoa của database tong-hop: {Tổ hợp, Mã, Tên}).</summary>
    public static Dictionary<int, List<KyHieu>> MaHoaOf(JsonArray? rows)
    {
        var d = new Dictionary<int, List<KyHieu>>();
        foreach (var r in (rows ?? new JsonArray()).OfType<JsonObject>())
        {
            if (!int.TryParse(r["Tổ hợp"]?.ToString(), out var k)) continue;
            var ma = (r["Mã"]?.ToString() ?? "").Trim(); if (ma.Length == 0) continue;
            if (!d.TryGetValue(k, out var l)) d[k] = l = new();
            l.Add(new KyHieu(ma, (r["Tên"]?.ToString() ?? "").Trim()));
        }
        return d;
    }

    private static string Key(string? s) => System.Text.RegularExpressions.Regex.Replace(PhanLoaiM1.Fuzzy(s), @"\s+", "");

    /// <summary>Giá trị gõ (ký hiệu hoặc tên, nhiều giá trị cách «;») → các ký hiệu của tổ hợp. Không có trong bảng thì coi chính nó là ký hiệu.</summary>
    public static List<string> SegCodes(int seg, string value, IReadOnlyDictionary<int, List<KyHieu>>? maHoa)
    {
        var list = maHoa?.GetValueOrDefault(seg) ?? new List<KyHieu>();
        var res = new List<string>();
        foreach (var v in System.Text.RegularExpressions.Regex.Split(value ?? "", @"[;|\n]").Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var byCode = list.Where(e => string.Equals(e.Ma, v, StringComparison.OrdinalIgnoreCase)).Select(e => e.Ma).ToList();
            var k = Key(v);
            var byName = k.Length == 0 ? new List<string>() : list.Where(e => Key(e.Ten) == k).Select(e => e.Ma).ToList();
            if (byCode.Count == 0 && byName.Count == 0) res.Add(v); else { res.AddRange(byCode); res.AddRange(byName); }
        }
        return res.Select(x => x.ToUpperInvariant()).Distinct().ToList();
    }

    /// <summary>Hàm thử điều kiện trên cột đoạn mã: đoạn ký tự của Mã hàng thuộc các ký hiệu (bằng / thuộc / chứa) hoặc không (khác / không thuộc / không chứa).</summary>
    public static Func<int, bool>? SegPred(PhanLoaiM1.CustomFilter cf, IReadOnlyDictionary<int, List<KyHieu>>? maHoa, Func<int, string>? ma)
    {
        if (ma is null || SegOf(cf.ColLabel) is not { } sc) return null;
        var codes = SegCodes(sc.Seg, cf.Value, maHoa).ToHashSet();
        var neg = cf.Op is "neq" or "notin" or "notcontains";
        return i =>
        {
            var t = (ma(i) ?? "").Trim();
            var part = sc.Offset >= t.Length ? "" : t.Substring(sc.Offset, Math.Min(sc.Length, t.Length - sc.Offset)).ToUpperInvariant();
            var hit = codes.Contains(part);
            return neg ? !hit : hit;
        };
    }

    /// <summary>Nhãn ký hiệu kèm tên (TGC — Tôm gia công) cho gợi ý / mô tả.</summary>
    public static List<string> SegSuggest(int seg, IReadOnlyDictionary<int, List<KyHieu>>? maHoa) =>
        (maHoa?.GetValueOrDefault(seg) ?? new()).Select(e => e.Ten.Length > 0 ? $"{e.Ma} — {e.Ten}" : e.Ma).Distinct().ToList();

    /// <summary>Ô giá trị chọn từ gợi ý «TGC — Tôm gia công» → chỉ giữ ký hiệu.</summary>
    public static string CleanSegValue(string v) => string.Join("; ", System.Text.RegularExpressions.Regex.Split(v ?? "", @"[;|\n]").Select(x => { var t = x.Trim(); var k = t.IndexOf(" — ", StringComparison.Ordinal); return k > 0 ? t[..k].Trim() : t; }).Where(x => x.Length > 0));
    /// <summary>1.409: cột quy tắc nhắc tới — điều kiện mặc định của nhóm đích ở cột này được thay bằng điều kiện của quy tắc, cột khác vẫn giữ.</summary>
    public static HashSet<string> RuleCols(QuyTac r) => r.AllConds.Select(c => c.ColLabel.Trim()).Where(c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    public const string Sheet = "QuyTacPhanBo";
    /// <summary>Mục quyền «Điều kiện phân loại» (Xem / Sửa) — dùng chung cho 2 module.</summary>
    public const string PermKey = "dkpl";

    /// <summary>1.418: hàm thử 1 dòng của quy tắc = điều kiện chính (Tất cả / Một trong theo Any) VÀ điều kiện phụ (Tất cả / Một trong theo PhuAny).
    /// null = có cột không thấy trong dữ liệu. Dùng chung cho áp quy tắc + «Thử ngay».</summary>
    public static Func<int, bool>? Match(QuyTac r, Func<PhanLoaiM1.CustomFilter, Func<int, bool>?> compile)
    {
        var ps = new List<Func<int, bool>>();
        foreach (var c in r.Conds) { var p = compile(c); if (p is null) return null; ps.Add(p); }
        var qs = new List<Func<int, bool>>();
        foreach (var c in r.Phu) { var p = compile(c); if (p is null) return null; qs.Add(p); }
        if (ps.Count == 0) return null;
        Func<int, bool> main = r.Any ? i => ps.Any(p => p(i)) : i => ps.All(p => p(i));
        if (qs.Count == 0) return main;
        Func<int, bool> phu = r.PhuAny ? i => qs.Any(p => p(i)) : i => qs.All(p => p(i));
        return i => main(i) && phu(i);
    }

    public static string NewId() => "qt_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "_" + Guid.NewGuid().ToString("N")[..5];

    // ------------------------------------------------------------------ đọc / ghi JSON

    public static List<QuyTac> Parse(JsonNode? payload)
    {
        var list = new List<QuyTac>();
        if ((payload as JsonObject)?["rules"] is not JsonArray arr) return list;
        static string S(JsonNode? n) => n is null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToJsonString();
        static int I(JsonNode? n) => double.TryParse(S(n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (int)v : 0;
        static bool B(JsonNode? n, bool dflt) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : dflt;
        foreach (var o in arr.OfType<JsonObject>())
        {
            var r = new QuyTac
            {
                Id = S(o["id"]), Ten = S(o["ten"]), Kind = S(o["kind"]) == "out" ? "out" : "in", Target = S(o["target"]), By = S(o["by"]), At = S(o["at"]),
                Any = B(o["any"], false), On = B(o["on"], true),
            };
            if (o["conds"] is JsonArray ca)
                foreach (var c in ca.OfType<JsonObject>())
                    r.Conds.Add(new PhanLoaiM1.CustomFilter { ColLabel = S(c["colLabel"]), Op = S(c["op"]), Value = S(c["value"]), From = I(c["from"]), To = I(c["to"]) });
            if (o["phu"] is JsonArray pa)   // 1.418: điều kiện phụ (quy tắc cũ không có → không phụ, hành vi như trước)
                foreach (var c in pa.OfType<JsonObject>())
                    r.Phu.Add(new PhanLoaiM1.CustomFilter { ColLabel = S(c["colLabel"]), Op = S(c["op"]), Value = S(c["value"]), From = I(c["from"]), To = I(c["to"]) });
            r.PhuAny = B(o["phuAny"], false);
            if (r.Id.Length == 0) r.Id = NewId();
            if (r.Target.Length > 0 && r.Conds.Count > 0) list.Add(r);
        }
        return list;
    }

    private static JsonArray CondsJson(IEnumerable<PhanLoaiM1.CustomFilter> l) => new(l.Select(c =>
    {
        var o = new JsonObject { ["colLabel"] = c.ColLabel, ["op"] = c.Op, ["value"] = c.Value };
        if (c.Op is "pos_in" or "pos_notin") { o["from"] = c.From; o["to"] = c.To; }
        return (JsonNode)o;
    }).ToArray());

    /// <summary>Ô JSON của sheet QuyTacPhanBo; groups = nhóm tự thêm (1.419) — LUÔN truyền danh sách hiện có để không mất khi lưu quy tắc.</summary>
    public static JsonObject ToJson(IEnumerable<QuyTac> rules, IEnumerable<NhomMoi>? groups = null)
    {
        var o = ToJsonRules(rules);
        var g = groups?.ToList();
        if (g is { Count: > 0 }) o["groups"] = NhomTuThem.ToJson(g);
        return o;
    }

    private static JsonObject ToJsonRules(IEnumerable<QuyTac> rules) => new()
    {
        ["rules"] = new JsonArray(rules.Select(r =>
        {
            var o = new JsonObject
            {
                ["id"] = r.Id, ["ten"] = r.Ten, ["kind"] = r.Kind, ["target"] = r.Target, ["any"] = r.Any, ["on"] = r.On, ["by"] = r.By, ["at"] = r.At,
                ["conds"] = CondsJson(r.Conds),
            };
            if (r.Phu.Count > 0) { o["phu"] = CondsJson(r.Phu); o["phuAny"] = r.PhuAny; }
            return (JsonNode)o;
        }).ToArray()),
    };

    /// <summary>Đọc sheet QuyTacPhanBo của 1 database (dùng cho Sơ đồ / Kiểm kê / Phiếu kho đọc thẳng database An An).</summary>
    public static List<QuyTac> FromSheet(JsonArray? rows)
    {
        if (rows is null || rows.Count == 0 || rows[0] is not JsonObject ro) return new();
        try { return Parse(JsonNode.Parse((ro["data"]?.ToString() ?? "").Replace("__JSON__", ""))); } catch { return new(); }
    }

    // ------------------------------------------------------------------ mô tả

    public static string CondDesc(PhanLoaiM1.CustomFilter c) => AnAnData.CustomDesc(c);

    public static string Desc(QuyTac r, Func<string, string> label)
    {
        var conds = string.Join(r.Any ? " hoặc " : " và ", r.Conds.Select(CondDesc));
        if (r.Phu.Count > 0)
        {   // 1.418: «Nếu <chính> và (phụ: a và b)» / «… và (phụ: một trong a, b)»
            if (r.Any && r.Conds.Count > 1) conds = "(" + conds + ")";
            conds += r.Phu.Count == 1 ? " và " + CondDesc(r.Phu[0]) : r.PhuAny ? " và (một trong: " + string.Join(" / ", r.Phu.Select(CondDesc)) + ")" : " và (" + string.Join(" và ", r.Phu.Select(CondDesc)) + ")";
        }
        return r.IsIn ? $"Nếu {conds} → vào {label(r.Target)}" : $"Nếu {conds} → loại khỏi {label(r.Target)}";
    }

    /// <summary>Kiểm tra quy tắc trước khi lưu: null = hợp lệ, ngược lại = câu báo lỗi.</summary>
    public static string? Validate(QuyTac r)
    {
        if (r.Target.Length == 0) return "Chọn nhóm đích.";
        if (r.Conds.Count == 0) return "Thêm ít nhất 1 điều kiện chính.";
        foreach (var c in r.AllConds)
        {
            if (c.ColLabel.Trim().Length == 0) return "Chọn cột cho mọi điều kiện.";
            if (SegOf(c.ColLabel) is not null && c.Op is not ("eq" or "neq" or "in" or "notin" or "contains" or "notcontains")) return $"Cột «{c.ColLabel}» chỉ dùng «bằng / thuộc danh sách» hoặc «khác / không thuộc danh sách».";
            var needVal = c.Op is not ("empty" or "notempty");
            if (needVal && c.Value.Trim().Length == 0) return $"Nhập giá trị cho điều kiện cột «{c.ColLabel}».";
            if (c.Op is "gt" or "lt" or "gte" or "lte" && double.IsNaN(JsText.LooseNum(c.Value))) return $"Điều kiện cột «{c.ColLabel}»: giá trị so sánh phải là số.";
            if (c.Op is "pos_in" or "pos_notin" && (c.From < 1 || c.To < c.From)) return $"Điều kiện cột «{c.ColLabel}»: vị trí ký tự không hợp lệ (từ ≥ 1, đến ≥ từ).";
        }
        return null;
    }

    /// <summary>
    /// 1.407: vị trí đặt quy tắc «Đưa vào» MỚI. Nếu mọi dòng nó khớp cũng khớp một quy tắc «Đưa vào» đã có (khác nhóm đích) —
    /// tức quy tắc mới CỤ THỂ HƠN (vd «XAI và XTC» so với «XAI») — thì đặt ngay TRÊN quy tắc đó để không bị che; ngược lại đặt cuối.
    /// rowsOf(quy tắc) = các dòng khớp (null = thiếu cột). Trả chỉ số chèn trong danh sách hiện có.
    /// </summary>
    public static int InsertIndex(IReadOnlyList<QuyTac> list, QuyTac r, Func<QuyTac, IReadOnlyCollection<int>?> rowsOf)
    {
        if (!r.IsIn) return list.Count;
        var mine = rowsOf(r); if (mine is null || mine.Count == 0) return list.Count;
        for (var k = 0; k < list.Count; k++)
        {
            var e = list[k];
            if (!e.IsIn || !e.On || e.Target == r.Target) continue;
            var other = rowsOf(e); if (other is null) continue;
            var set = other as HashSet<int> ?? other.ToHashSet();
            if (mine.All(set.Contains)) return k;
        }
        return list.Count;
    }

    // ------------------------------------------------------------------ áp quy tắc

    /// <summary>Số dòng 1 quy tắc làm đổi ở từng nhóm (In = dòng mới vào, Out = dòng rời đi). Missing = quy tắc có cột không thấy trong dữ liệu → bỏ qua.</summary>
    public sealed class RuleStat
    {
        public int Hits; public bool Missing;
        /// <summary>1.407: số dòng khớp quy tắc này nhưng đã bị quy tắc «Đưa vào» đứng TRÊN lấy trước (ShadowBy = Id quy tắc lấy nhiều nhất).</summary>
        public int Shadowed; public string ShadowBy = "";
        public Dictionary<string, int> ShadowCount = new();
        public Dictionary<string, (int In, int Out)> ByGroup = new();
        public void Add(string g, int i, int o) { var x = ByGroup.GetValueOrDefault(g); ByGroup[g] = (x.In + i, x.Out + o); }
    }

    public sealed class Result
    {
        public Dictionary<string, List<int>> Sets = new();
        /// <summary>Thống kê theo Id quy tắc (chỉ quy tắc đang bật).</summary>
        public Dictionary<string, RuleStat> Stats = new();
    }

    /// <summary>
    /// Áp quy tắc lên kết quả phân loại mặc định. def = dòng của từng nhóm theo mặc định (đã gồm chuyển tay); locked = dòng chuyển tay (không quy tắc nào đụng);
    /// compile(điều kiện) = hàm thử 1 dòng theo chỉ số, null khi không thấy cột. rest = nhóm nhận dòng bị «Loại khỏi nhóm» mà không còn thuộc nhóm nào.
    /// </summary>
    public static Result Apply(IReadOnlyList<string> order, string rest, IReadOnlyDictionary<string, List<int>> def, int rowCount,
        IReadOnlySet<int> locked, IEnumerable<QuyTac> rules, Func<PhanLoaiM1.CustomFilter, Func<int, bool>?> compile,
        Func<QuyTac, Func<int, bool>?>? gate = null)
    {
        var res = new Result();
        var active = rules.Where(r => r.On && r.Conds.Count > 0 && order.Contains(r.Target)).ToList();
        Func<int, bool>? Pred(QuyTac r)
        {
            if (Match(r, compile) is not { } m) return null;
            // 1.409: «Đưa vào» vẫn phải thỏa điều kiện mặc định của nhóm đích ở các cột quy tắc không nhắc tới
            if (r.IsIn && gate?.Invoke(r) is { } g) return i => g(i) && m(i);
            return m;
        }
        var ins = new List<(QuyTac R, Func<int, bool> P)>(); var outs = new List<(QuyTac R, Func<int, bool> P)>();
        foreach (var r in active)
        {
            var st = res.Stats[r.Id] = new RuleStat();
            var p = Pred(r);
            if (p is null) { st.Missing = true; continue; }
            (r.IsIn ? ins : outs).Add((r, p));
        }
        var defSet = order.ToDictionary(g => g, g => (def.GetValueOrDefault(g) ?? new()).ToHashSet());
        // 1) «Đưa vào nhóm»
        var forced = new string?[rowCount];
        if (ins.Count > 0)
            for (var i = 0; i < rowCount; i++)
            {
                if (locked.Contains(i)) continue;
                for (var k = 0; k < ins.Count; k++)
                {
                    var (r, p) = ins[k];
                    if (!p(i)) continue;
                    forced[i] = r.Target;
                    var st = res.Stats[r.Id]; st.Hits++;
                    if (!defSet[r.Target].Contains(i)) st.Add(r.Target, 1, 0);
                    foreach (var g in order) if (g != r.Target && defSet[g].Contains(i)) st.Add(g, 0, 1);
                    // quy tắc đứng dưới cũng khớp dòng này nhưng tới lượt thì dòng đã bị lấy → ghi lại để báo «bị che»
                    for (var j = k + 1; j < ins.Count; j++)
                        if (ins[j].R.Target != r.Target && ins[j].P(i))
                        {
                            var sj = res.Stats[ins[j].R.Id]; sj.Shadowed++;
                            sj.ShadowCount[r.Id] = sj.ShadowCount.GetValueOrDefault(r.Id) + 1;
                        }
                    break;
                }
            }
        var sets = new Dictionary<string, List<int>>();
        foreach (var g in order)
        {
            var b = (def.GetValueOrDefault(g) ?? new()).Where(i => i < 0 || i >= rowCount || forced[i] is null || forced[i] == g).ToList();
            var have = b.ToHashSet();
            for (var i = 0; i < rowCount; i++) if (forced[i] == g && have.Add(i)) b.Add(i);
            sets[g] = b;
        }
        // 2) «Loại khỏi nhóm» — chỉ dòng do mặc định xếp (không đụng dòng chuyển tay / dòng do quy tắc «Đưa vào» xếp)
        if (outs.Count > 0)
        {
            var removed = new Dictionary<int, QuyTac>();
            foreach (var g in order.Where(x => x != rest).Append(rest))
            {
                var mine = outs.Where(o => o.R.Target == g).ToList(); if (mine.Count == 0) continue;
                sets[g] = sets[g].Where(i =>
                {
                    if (i < 0 || i >= rowCount || locked.Contains(i) || forced[i] is not null) return true;
                    foreach (var (r, p) in mine)
                        if (p(i)) { var st = res.Stats[r.Id]; st.Hits++; st.Add(g, 0, 1); if (g != rest) removed.TryAdd(i, r); return false; }
                    return true;
                }).ToList();
            }
            // dòng bị loại mà không còn thuộc nhóm nào → về nhóm còn lại (trước khi xét «Loại khỏi» của chính nhóm còn lại thì đã xếp xong ở trên)
            var inAny = new HashSet<int>(); foreach (var g in order) foreach (var i in sets[g]) inAny.Add(i);
            foreach (var (i, r) in removed.OrderBy(k => k.Key))
                if (!inAny.Contains(i)) { sets[rest].Add(i); res.Stats[r.Id].Add(rest, 1, 0); }
        }
        foreach (var st in res.Stats.Values) if (st.ShadowCount.Count > 0) st.ShadowBy = st.ShadowCount.OrderByDescending(kv => kv.Value).First().Key;
        res.Sets = sets;
        return res;
    }
}
