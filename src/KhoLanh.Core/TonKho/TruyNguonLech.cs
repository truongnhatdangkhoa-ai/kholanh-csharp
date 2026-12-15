using KhoLanh.Core.TonKhoGui;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// 1.430 — TRUY NGUỒN CHÊNH LỆCH cho bảng Đối soát (Tồn kho An An + Tồn kho gửi). Người dùng: "bảng đối soát … chỉ báo net chênh lệch,
/// không truy được nguồn". Mỗi dòng Load Data gây lệch được ghi rõ nguyên nhân + số kg góp vào chênh lệch (có dấu: + làm tổng các bảng LỚN hơn,
/// − làm NHỎ hơn). Cộng các dòng của một chênh lệch = đúng số chênh lệch; phần còn lại (nếu có) = «Chưa rõ nguồn».
/// Nguyên nhân dư và thiếu được tách riêng nên không còn chuyện + và − bù nhau rồi báo «khớp».
/// </summary>
public static class TruyNguonLech
{
    /// <summary>Một dòng Load Data gây lệch. <see cref="So"/> = số thứ tự dòng trong Load Data (từ 1); <see cref="Gop"/> = kg góp vào chênh lệch.</summary>
    public sealed record Dong(string NguyenNhan, int So, string Ma, string Ten, string Lo, string Size, string DacTinh, string Thuoc, double? TrongLuong, double Gop);

    /// <summary>Một nguyên nhân (dòng con của bảng Đối soát). <see cref="Parent"/> = khóa dòng chênh lệch mà nó giải thích.</summary>
    public sealed class Nhom
    {
        public string Key = "", Parent = "", Label = "";
        public List<Dong> Rows = new();
        /// <summary>kg góp vào chênh lệch (= tổng Gop các dòng; «Chưa rõ nguồn» không có dòng, chỉ có số).</summary>
        public double Kg;
        public bool ChuaRo;
        public int Count => Rows.Count;
        public bool CoLech => BaoCaoTongTon.Lech(Kg) || Rows.Any(r => BaoCaoTongTon.Lech(r.Gop));
    }

    public sealed class KetQua
    {
        /// <summary>Tên cột «lô» khi hiện / xuất chi tiết: An An = Hợp đồng, Kho gửi = Số lô.</summary>
        public string LoHeader = "Hợp đồng";
        public string Nguon = "";
        public List<Nhom> Nhom = new();
        public IEnumerable<Nhom> Of(string parent) => Nhom.Where(n => n.Parent == parent);
        /// <summary>Nguyên nhân có dòng / có số (để hiện dòng con trong bảng Đối soát).</summary>
        public IEnumerable<Nhom> Shown(string parent) => Of(parent).Where(n => n.CoLech);
        public bool CoLech(string parent) => Of(parent).Any(n => n.CoLech);
        public Nhom? Get(string key) => Nhom.FirstOrDefault(n => n.Key == key);
        /// <summary>Dòng của 1 nguyên nhân, hoặc mọi dòng của 1 chênh lệch (khóa cha), xếp theo |kg góp| giảm dần.</summary>
        public List<Dong> RowsOf(string key)
        {
            var src = Get(key) is { } n ? n.Rows : Nhom.Where(x => x.Parent == key).SelectMany(x => x.Rows).ToList();
            return AnAnData.StableSort(src.ToList(), (a, b) => Math.Abs(b.Gop).CompareTo(Math.Abs(a.Gop)));
        }
        public List<Dong> All() => AnAnData.StableSort(Nhom.SelectMany(n => n.Rows).ToList(), (a, b) => Math.Abs(b.Gop).CompareTo(Math.Abs(a.Gop)));
    }

    public sealed record Gop(string Key, int Count, double? TrongLuong, double Kg);

    /// <summary>Gộp dòng theo Tên hàng / theo bảng (cửa sổ chi tiết + Excel).</summary>
    public static List<Gop> GopTheo(IEnumerable<Dong> rows, Func<Dong, string> key) =>
        rows.GroupBy(r => key(r).Trim()).Select(g => new Gop(g.Key.Length == 0 ? "(trống)" : g.Key, g.Count(), g.Any(r => r.TrongLuong is not null) ? g.Sum(r => r.TrongLuong ?? 0) : null, g.Sum(r => r.Gop)))
            .OrderByDescending(g => Math.Abs(g.Kg)).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();

    private static Nhom Add(KetQua k, string key, string parent, string label) { var n = new Nhom { Key = key, Parent = parent, Label = label }; k.Nhom.Add(n); return n; }
    private static void ChuaRo(KetQua k, string parent, double? diff)
    {
        var n = Add(k, parent + ":?", parent, "± Chưa rõ nguồn"); n.ChuaRo = true;
        if (diff is double d) { var r = d - k.Of(parent).Where(x => !x.ChuaRo).Sum(x => x.Kg); n.Kg = BaoCaoTongTon.Lech(r) ? r : 0; }
    }
    private static void Fin(KetQua k) { foreach (var n in k.Nhom.Where(n => !n.ChuaRo)) n.Kg = n.Rows.Sum(r => r.Gop); }

    // ------------------------------------------------------------------ Tồn kho An An

    /// <summary>
    /// An An: «diff» = tổng 8 bảng (+ nhóm tự thêm) − Load Data; «dhlso» = Bảng Tổng Hợp HLSO − tổng tồn kho.
    /// Mỗi dòng i thuộc h bảng, kg theo cách tính của bảng wM (Tồn cuối (NET) nếu có × Trọng lượng), theo Load Data wA (Tồn cuối × Trọng lượng):
    /// góp vào diff = h·wM − wA = (h−1)·wM [đếm trùng] + (wM − wA) [lệch cột số lượng] (h ≥ 1), hoặc −wA [không thuộc bảng nào] (h = 0).
    /// Góp vào dhlso: mỗi bảng thuộc cụm Size của HLSO mà dòng có Size trống / Đặc tính trống / Đặc tính chưa gộp → −wM.
    /// </summary>
    public static KetQua AnAn(AnAnData d, double? diff, double? dHlso)
    {
        var k = new KetQua { LoHeader = "Hợp đồng", Nguon = "Tồn kho An An" };
        var b = d.WeightBasis(); var ba = d.WeightBasisAll();
        string H(int ci) => ci >= 0 && ci < d.Headers.Count ? d.Headers[ci] : "";
        var trung = Add(k, "diff:trung", "diff", "+ Đếm trùng ở từ 2 bảng trở lên");
        var mo = Add(k, "diff:mo", "diff", "− Không thuộc bảng nào");
        var net = Add(k, "diff:sl", "diff", b is { } bb && ba is { } bA && bb.Qty != bA.Qty ? $"± Lệch cột «{H(bb.Qty)}» (bảng) với «{H(bA.Qty)}» (Load Data)" : "± Lệch cột số lượng giữa bảng và Load Data");
        var sz = Add(k, "dhlso:size", "dhlso", "− Size trống (không vào cụm Size)");
        var dt = Add(k, "dhlso:dt", "dhlso", "− Đặc tính trống");
        var ung = Add(k, "dhlso:gop", "dhlso", "− Đặc tính chưa gộp nhóm");
        var ngoai = Add(k, "dhlso:ngoai", "dhlso", "− Bảng không có trong Bảng Tổng Hợp HLSO");
        if (d.HasData)
        {
            var order = AnAnData.FilterOrder;
            var sets = order.ToDictionary(id => id, id => d.BaseRows(id).ToHashSet());
            var staticIds = AnAnData.HlsoStaticRows.Select(l => AnAnData.FilterModules.FirstOrDefault(m => AnAnData.LabelKey(m.Label) == AnAnData.LabelKey(l))?.Id).OfType<string>().ToHashSet();
            var grpIds = AnAnData.HlsoGroupsAll.Select(g => g.Mod).ToHashSet();
            int ma = d.Col("Mã hàng"), ten = d.Col("Tên hàng"), hd = d.Col("Hợp đồng"), sci = d.Col("Size"), dci = d.Col("Đặc tính");
            for (var i = 0; i < d.Rows.Count; i++)
            {
                var hits = order.Where(id => sets[id].Contains(i)).ToList();
                double? wM = b is null ? null : d.RowWeight(i, b.Value), wA = ba is null ? null : d.RowWeight(i, ba.Value);
                var dtv = JsText.JsTrim(d.Cell(i, dci)); var size = JsText.JsTrim(d.Cell(i, sci));
                var thuoc = string.Join(", ", hits.Select(AnAnData.LabelOf));
                Dong Mk(Nhom n, string th, double gop) => new(n.Label.TrimStart('+', '−', '±', ' '), i + 1, d.Cell(i, ma), d.Cell(i, ten), d.Cell(i, hd), size, dtv, th, wM ?? wA, gop);
                void Put(Nhom n, string th, double gop) { if (BaoCaoTongTon.Lech(gop)) n.Rows.Add(Mk(n, th, gop)); }
                if (hits.Count == 0) { if (wA is double a) Put(mo, "", -a); continue; }
                if (hits.Count >= 2 && wM is double x) Put(trung, thuoc, x * (hits.Count - 1));
                Put(net, thuoc, (wM ?? 0) - (wA ?? 0));
                if (wM is not double w) continue;
                foreach (var id in hits)
                {
                    if (staticIds.Contains(id)) continue;
                    if (!grpIds.Contains(id)) { Put(ngoai, AnAnData.LabelOf(id), -w); continue; }
                    if (size.Length == 0) Put(sz, AnAnData.LabelOf(id), -w);
                    else if (dtv.Length == 0) Put(dt, AnAnData.LabelOf(id), -w);
                    else if (d.GroupOf(dtv) is null) Put(ung, AnAnData.LabelOf(id), -w);
                }
            }
        }
        Fin(k);
        ChuaRo(k, "diff", diff); ChuaRo(k, "dhlso", dHlso);
        return k;
    }

    // ------------------------------------------------------------------ Tồn kho gửi

    /// <summary>
    /// Kho gửi: «m» = tổng các nhóm Phân Loại − Load Data (đếm trùng +, không thuộc nhóm nào −); «b» = Bảng Tổng Hợp − tổng các nhóm
    /// (không suy ra được đặc tính −, đặc tính chưa gộp nhóm −). Phần còn lại là dòng «Chênh lệch chưa giải thích được» (khóa «c») sẵn có của bảng.
    /// Nhóm lấy đúng như tab Phân Loại (điều kiện lọc, mã chuyển nhóm, quy tắc, nhóm tự thêm) — xem <see cref="GuiData.ComputeDoiSoat"/>.
    /// </summary>
    public static KetQua Gui(GuiData.DoiSoat ds)
    {
        var k = new KetQua { LoHeader = "Số lô", Nguon = "Tồn kho gửi" };
        var dup = Add(k, "!dup", "m", "+ Đếm trùng ở nhiều nhóm");
        var mis = Add(k, "!mis", "m", "− Không thuộc nhóm nào");
        var ndt = Add(k, "!ndt", "b", "− Không suy ra được đặc tính");
        var ung = Add(k, "!ung", "b", "− Có đặc tính nhưng chưa gộp nhóm");
        Dong Mk(Nhom n, GuiData.DsItem x, double gop) => new(n.Label.TrimStart('+', '−', '±', ' '), x.So, x.MaHang, x.TenHang, x.SoLo, x.Size, x.DacTinh, x.Nhom, x.W, gop);
        dup.Rows.AddRange(ds.DupList.Select(x => Mk(dup, x, x.TrongLuong)));
        mis.Rows.AddRange(ds.MissingList.Select(x => Mk(mis, x, -x.TrongLuong)));
        ndt.Rows.AddRange(ds.NoDtList.Select(x => Mk(ndt, x, -x.TrongLuong)));
        ung.Rows.AddRange(ds.UngroupedList.Select(x => Mk(ung, x, -x.TrongLuong)));
        Fin(k);
        return k;
    }

    // ------------------------------------------------------------------ Excel

    /// <summary>File «Chi tiết chênh lệch»: sheet Tóm tắt (mỗi chênh lệch + nguyên nhân: số dòng, kg) + mỗi nguyên nhân có dòng một sheet.</summary>
    public static XlsxOut? Excel(KetQua k, IList<(string Key, string Label, double? Value)> parents, string dataDate)
    {
        if (k.Nhom.Count == 0) return null;
        var o = new XlsxOut();
        var ws = new XlsxOut.Sheet { Name = "Tóm tắt" };
        ws.Aoa.Add(new object?[] { "Nội dung", "Số dòng", "Trọng lượng (kg)" });
        var heads = new List<int>();
        foreach (var p in parents)
        {
            heads.Add(ws.Aoa.Count);
            ws.Aoa.Add(new object?[] { p.Label, null, p.Value });
            foreach (var n in k.Of(p.Key)) ws.Aoa.Add(new object?[] { "    " + n.Label, n.ChuaRo ? null : n.Count, n.Kg });
        }
        ws.Aoa.Add(new object?[] { $"{k.Nguon} · số liệu ngày {(dataDate.Length > 0 ? dataDate : "—")} · xuất lúc {DateTime.Now:dd/MM/yyyy HH:mm}", null, null });
        var last = ws.Aoa.Count - 1;
        ws.Widths = new double[] { 70, 12, 20 };
        for (var r = 0; r < last; r++)
            for (var c = 0; c < 3; c++)
                ws.Set(r, c, r == 0 ? new XlsxOut.St(true, "FFFFFF", "1F3864", "center", true) : new XlsxOut.St(heads.Contains(r), null, heads.Contains(r) ? "EEEBFC" : null, c == 0 ? "left" : "right", NumFmt: c == 2 ? "#,##0.00" : c == 1 ? "#,##0" : null));
        ws.Set(last, 0, new XlsxOut.St(false, "5D6B78", null, Border: false, Size: 12));
        o.Sheets.Add(ws);
        foreach (var n in k.Nhom.Where(n => n.Rows.Count > 0))
        {
            var s = new XlsxOut.Sheet { Name = SheetName(n.Label, o.Sheets.Select(x => x.Name)) };
            var cols = new (string L, bool Num)[] { ("Dòng", false), ("Mã hàng", false), ("Tên hàng", false), (k.LoHeader, false), ("Size", false), ("Đặc tính", false), ("Thuộc bảng", false), ("Trọng lượng (kg)", true), ("Góp vào chênh lệch (kg)", true) };
            s.Aoa.Add(cols.Select(c => (object?)c.L).ToArray());
            foreach (var x in AnAnData.StableSort(n.Rows.ToList(), (a, b) => Math.Abs(b.Gop).CompareTo(Math.Abs(a.Gop))))
                s.Aoa.Add(new object?[] { x.So, x.Ma, x.Ten, x.Lo, x.Size, x.DacTinh, x.Thuoc, x.TrongLuong, x.Gop });
            s.Aoa.Add(new object?[] { $"Tổng ({JsText.En(n.Count, 0, 0)} dòng)", null, null, null, null, null, null, n.Rows.Any(r => r.TrongLuong is not null) ? n.Rows.Sum(r => r.TrongLuong ?? 0) : null, n.Kg });
            s.Widths = XlsxOut.AutoWidths(s.Aoa);
            AnAnExport.StyleSheet(s, cols, s.Aoa.Count - 1);
            o.Sheets.Add(s);
        }
        return o;
    }

    private static string SheetName(string label, IEnumerable<string> used)
    {
        var t = label.TrimStart('+', '−', '±', ' ');
        foreach (var ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) t = t.Replace(ch, ' ');
        t = t.Replace('«', ' ').Replace('»', ' ').Trim();
        if (t.Length > 28) t = t[..28].Trim();
        var u = used.ToHashSet(StringComparer.OrdinalIgnoreCase); var name = t; var k = 2;
        while (u.Contains(name)) name = $"{t} {k++}";
        return name;
    }
}
