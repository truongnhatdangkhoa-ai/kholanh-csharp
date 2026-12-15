using KhoLanh.Core.TonKhoGui;

namespace KhoLanh.Core.TonKho;

/// <summary>Một cảnh báo đối soát: <see cref="Loi"/> = lệch số chưa giải thích (đỏ), ngược lại = cần kiểm tra (vàng). <see cref="Key"/> = dòng bảng đối soát liên quan.</summary>
public sealed record CanhBao(string Key, bool Loi, string Text);

/// <summary>
/// Tab "Báo Cáo" của Tồn kho An An (1.69): bảng Báo Cáo Tổng Tồn gộp dòng Tồn Kho Gửi như app cũ (PC 5.35, renderBaoCao:
/// dòng "Kho Gửi" nằm ngay dưới TỔNG TỒN KHO, KHÔNG cộng vào tổng; file Excel có thêm "TỔNG TỒN KHO AN AN + KHO GỬI") +
/// bảng Đối soát và các cảnh báo lệch số. Hàm thuần trên <see cref="AnAnData"/>.
/// </summary>
public static class BaoCaoTongTon
{
    public const double Eps = 0.005;
    public static bool Lech(double? v) => v is double x && !double.IsNaN(x) && Math.Abs(x) >= Eps;

    /// <summary>Kind: manual (Bột + Sốt + Bếp) · module · total (TỔNG TỒN KHO) · khogui · grand.</summary>
    public sealed record Dong(string Label, double? Weight, string Kind);

    /// <summary>Chưa nhập "Bột + Sốt + Bếp" (trống hoặc 0) → dòng vẫn hiện số 0 và xuất Excel phải nhắc.</summary>
    public static bool ManualMissing(AnAnData d) => !AnAnData.HasStock(d.ManualValues.GetValueOrDefault(AnAnData.LabelKey(AnAnData.ManualLabel)));

    public static List<Dong> Bang(AnAnData d)
    {
        var rows = d.TongTonRows();
        var list = rows.Select(r => new Dong(r.Label, r.Weight, r.Manual ? "manual" : "module")).ToList();
        var total = AnAnData.TotalOf(rows);
        list.Add(new Dong(AnAnExport.TongTonMainTotal, total, "total"));
        var kg = d.KhoGui;
        list.Add(new Dong(AnAnExport.TongTonKhoGuiRow, kg, "khogui"));
        list.Add(new Dong(AnAnExport.TongTonGrand, total is null && kg is null ? null : (total ?? 0) + (kg ?? 0), "grand"));
        return list;
    }

    /// <summary>Nhắc trước khi xuất Excel tổng tồn (chỉ bản đủ 8 bảng — bản HLSO không có dòng nhập tay).</summary>
    public static List<string> CanhBaoXuat(AnAnData d)
    {
        var o = new List<string>();
        if (ManualMissing(d)) o.Add($"“{AnAnData.ManualLabel}” chưa nhập số liệu (đang là 0 kg) — nhập ở tab Tổng Hợp › Báo cáo ngoài sổ sách.");
        if (d.KhoGui is null) o.Add("Tồn Kho Gửi chưa có số liệu — bấm “Lấy Kho Gửi từ Tồn kho gửi” hoặc nạp dữ liệu bên Tồn kho gửi.");
        return o;
    }

    /// <summary>Dòng bảng Đối soát. <see cref="So"/> = số dòng Load Data gây lệch (dòng nguyên nhân); <see cref="Con"/> = dòng con (nguyên nhân) của một chênh lệch.</summary>
    public sealed record DsDong(string Key, string Label, double? Value, bool Has = true, int? So = null, bool Con = false);
    public sealed class DsKq
    {
        public List<DsDong> Rows = new(); public List<CanhBao> CanhBao = new(); public bool Lech => CanhBao.Count > 0;
        /// <summary>1.434: chi tiết từng dòng gây lệch (cửa sổ chi tiết + Xuất chi tiết chênh lệch).</summary>
        public TruyNguonLech.KetQua Truy = new();
    }

    /// <summary>
    /// Bảng "Đối Soát: 8 Module vs Load Data". Khác app cũ: tổng 8 module KHÔNG gồm dòng nhập tay Bột + Sốt + Bếp (số đó không có trong
    /// Load Data — trước đây nhập số là "lệch" ngay); so với Bảng Tổng Hợp HLSO thì dùng tổng tồn kho (có Bột + Sốt + Bếp, HLSO cũng có dòng này).
    /// 1.434: dưới mỗi chênh lệch có dòng con theo nguyên nhân (số dòng + kg, <see cref="TruyNguonLech"/>); cảnh báo cả khi dư và thiếu bù nhau ra 0.
    /// </summary>
    public static DsKq DoiSoat(AnAnData d)
    {
        var k = new DsKq();
        var rows = d.TongTonRows();
        var mods = AnAnData.TotalOf(rows.Where(r => !r.Manual));
        var tong = AnAnData.TotalOf(rows);
        var all = d.TotalWeightAll(); var (hl, hasHl) = d.HlsoGrandTotal();
        double? Diff(double? a, double? b) => a is double x && b is double y ? x - y : null;
        var diff = Diff(mods, all); var dHl = hasHl ? Diff(hl, tong) : null;
        var t = k.Truy = d.HasData ? TruyNguonLech.AnAn(d, diff, dHl) : new TruyNguonLech.KetQua();
        void Con(string parent) { foreach (var n in t.Shown(parent)) k.Rows.Add(new(n.Key, "      " + n.Label, n.Kg, true, n.ChuaRo ? null : n.Count, true)); }
        k.Rows.Add(new("all", "Tổng toàn bộ dữ liệu Load Data", all));
        k.Rows.Add(new("mod", "Tổng cộng 8 module (không gồm Bột + Sốt + Bếp)", mods));
        k.Rows.Add(new("diff", "Chênh lệch (8 module − Load Data)", diff, true, t.Of("diff").Where(n => n.CoLech).Sum(n => n.Count)));
        Con("diff");
        k.Rows.Add(new("tong", "Tổng tồn kho (bảng Báo Cáo Tổng Tồn)", tong));
        k.Rows.Add(new("hlso", "Tổng Bảng Tổng Hợp HLSO", hasHl ? hl : null, hasHl));
        k.Rows.Add(new("dhlso", "Chênh lệch (HLSO − Tổng tồn kho)", dHl, hasHl, hasHl ? t.Of("dhlso").Where(n => n.CoLech).Sum(n => n.Count) : null));
        if (hasHl) Con("dhlso");
        if (!d.HasData) return k;
        string Why(string parent) => string.Join(" · ", t.Shown(parent).Select(n => n.ChuaRo ? $"chưa rõ nguồn {AnAnData.KgText(n.Kg)} kg" : $"{JsText.En(n.Count, 0, 0)} dòng {Lower(n.Label)} ({Signed(n.Kg)} kg)"));
        if (Lech(diff) || t.CoLech("diff"))
            k.CanhBao.Add(new("diff", true, (Lech(diff) ? $"Tổng 8 bảng Phân Loại lệch Load Data {AnAnData.KgText(diff)} kg: " : "Tổng 8 bảng Phân Loại bằng Load Data nhưng dư và thiếu đang bù nhau: ") + Why("diff") + "."));
        if (hasHl && (Lech(dHl) || t.CoLech("dhlso")))
            k.CanhBao.Add(new("dhlso", false, (Lech(dHl) ? $"Bảng Tổng Hợp HLSO lệch tổng tồn kho {AnAnData.KgText(dHl)} kg: " : "Bảng Tổng Hợp HLSO bằng tổng tồn kho nhưng còn dòng lệch bù nhau: ") + Why("dhlso") + "."));
        return k;
    }

    private static string Lower(string label) { var s = label.TrimStart('+', '−', '±', ' '); return s.Length == 0 ? s : char.ToLower(s[0]) + s[1..]; }
    private static string Signed(double v) => (v > 0 ? "+" : "") + AnAnData.KgText(v);

    /// <summary>Đối soát Tồn kho gửi: tổng Load Data ↔ các nhóm Phân Loại ↔ Bảng Tổng Hợp. Key trùng khóa dòng của bảng Đối Soát (GuiView).</summary>
    public static List<CanhBao> GuiCanhBao(GuiData.DoiSoat ds, double pivotTotal)
    {
        var o = new List<CanhBao>();
        var diff = GuiUnexplained(ds, pivotTotal);
        if (Lech(diff)) o.Add(new("c", true, $"Chênh lệch chưa giải thích được {AnAnData.KgText(diff)} kg giữa tổng Phân Loại và Bảng Tổng Hợp."));
        if (Lech(ds.DupSum) || Lech(ds.MissingSum))
        {
            var why = new List<string>();
            if (ds.DupCount > 0) why.Add($"{JsText.En(ds.DupCount, 0, 0)} dòng đếm ở nhiều nhóm (+{AnAnData.KgText(ds.DupSum)} kg)");
            if (ds.MissingCount > 0) why.Add($"{JsText.En(ds.MissingCount, 0, 0)} dòng không thuộc nhóm nào (−{AnAnData.KgText(ds.MissingSum)} kg)");
            var m = ds.ModuleTotal - ds.LoadTotal;
            o.Add(new("m", false, (Lech(m) ? $"Tổng các nhóm Phân Loại lệch Load Data {AnAnData.KgText(m)} kg" : "Tổng các nhóm Phân Loại bằng Load Data nhưng dư và thiếu đang bù nhau") + $" ({string.Join(" · ", why)})."));
        }
        if (Lech(ds.NoDtSum)) o.Add(new("!ndt", false, $"{JsText.En(ds.NoDtCount, 0, 0)} dòng không suy ra được đặc tính ({AnAnData.KgText(ds.NoDtSum)} kg) — chưa vào Bảng Tổng Hợp."));
        if (Lech(ds.UngroupedSum)) o.Add(new("!ung", false, $"{JsText.En(ds.UngroupedCount, 0, 0)} dòng có đặc tính chưa gộp nhóm ({AnAnData.KgText(ds.UngroupedSum)} kg) — chưa vào Bảng Tổng Hợp."));
        return o;
    }

    /// <summary>
    /// 1.434: phần Bảng Tổng Hợp không giải thích được = tổng các nhóm − (không đặc tính) − (chưa gộp) − Bảng Tổng Hợp. Trước đây trừ thêm phần đếm trùng,
    /// nhưng Bảng Tổng Hợp cộng dòng đếm trùng ở MỖI nhóm của nó (như tổng các nhóm) → có dòng trùng là báo «chưa giải thích» sai đúng bằng phần trùng.
    /// </summary>
    public static double GuiUnexplained(GuiData.DoiSoat ds, double pivotTotal) => ds.ModuleTotal - ds.NoDtSum - ds.UngroupedSum - pivotTotal;
}
