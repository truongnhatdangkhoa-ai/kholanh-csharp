using ClosedXML.Excel;
using KhoLanh.Core.Models;
using KhoLanh.Core.PhieuKho;
using KhoLanh.Core.Services;
using static KhoLanh.Core.LichXuat.LichXuatCore;

namespace KhoLanh.Core.LichXuat;

/// <summary>
/// 1.538 — Tổng quan › Thống kê (người dùng chốt 02/01/2027: số kg lấy theo PHIẾU XUẤT KHO đã tạo, không theo tồn kho ghi trên lịch).
/// Mỗi chuyến = 1 nhóm lịch (LSX chung cont) kèm phiếu xuất khẩu của nó; phiếu không thuộc lịch nào = 1 chuyến riêng; lịch chưa có phiếu vẫn đếm chuyến nhưng chưa có kg.
/// Mỗi phiếu chỉ tính đúng 1 lần.
/// </summary>
public static class ThongKeNam
{
    public sealed record Chuyen(string Ngay, bool Xuat, bool Xe, string Co, double Kg, string Lsx, string SoPhieu, string Thieu, List<(string Ten, double Kg)> Khach);
    public sealed class Thang
    {
        public double Kg, KgPlan; public int Cont, Xe, ContPlan, XePlan, An, Tp;
        public int Done => Cont + Xe; public int Plan => ContPlan + XePlan; public bool Co => Done + Plan > 0;
    }
    public sealed class KhachHang
    {
        public string Ten = ""; public readonly double[] Kg = new double[12]; public readonly int[] Cont = new int[12], Xe = new int[12];
        public double TongKg => Kg.Sum();
    }
    public sealed record Data(int Nam, Thang[] Thangs, List<KhachHang> Khachs, List<Chuyen> Chuyens)
    {
        public double Kg => Thangs.Sum(m => m.Kg);
        public int Done => Thangs.Sum(m => m.Done);
        /// <summary>Số chuyến đã xuất CÓ số kg (mẫu số của bình quân tấn / chuyến — chuyến chưa có phiếu không kéo bình quân xuống).</summary>
        public int CoKg(int thang = -1) => Chuyens.Count(c => c.Xuat && c.Kg > 0 && (thang < 0 || int.Parse(c.Ngay[5..7]) == thang + 1));
        /// <summary>Chuyến đã xuất mà chưa tính được (đủ) số kg.</summary>
        public List<Chuyen> Thieu => Chuyens.Where(c => c.Xuat && c.Thieu.Length > 0).ToList();
    }
    public const string KhongTen = "(chưa ghi khách hàng)";

    private sealed class Nhom { public List<Lich> G = new(); public List<Phieu> P = new(); public HashSet<string> Codes = new(); }

    private static string Khoa(string c) => TroLy.TroLyChuY.LsxCmp(PhieuKhoCore.LsxNorm(c));
    private static HashSet<string> KhoaPhieu(Phieu p) => PhieuKhoCore.LsxList(p.Lsx).SelectMany(x => Codes(x) is { Count: > 0 } c ? c : new List<string> { x }).Select(Khoa).ToHashSet();
    private static string ContCua(Phieu p) => PhieuKhoCore.LsxNorm(p.Xe.Cont);

    public static Data Build(IEnumerable<Lich> rows, IEnumerable<Phieu> phieus, int nam, DateTime now)
    {
        var groups = rows.Where(r => Keep(r) && IsIso(r.Ngay)).OrderBy(r => r.Ngay, StringComparer.Ordinal).ThenBy(r => r.Id, StringComparer.Ordinal).GroupBy(ContKey)
            .Select(g => new Nhom { G = g.ToList(), Codes = g.SelectMany(z => Codes(z.Lsx)).Select(Khoa).ToHashSet() }).ToList();
        var byId = new Dictionary<string, Nhom>(); foreach (var g in groups) foreach (var z in g.G) byId[z.Id] = g;
        var byCode = groups.SelectMany(g => g.Codes.Select(c => (c, g))).ToLookup(x => x.c, x => x.g);

        // phiếu trống (chưa có dòng hàng) xếp sau: chuyến có 2 phiếu thì nhận phiếu có hàng trước
        var con = phieus.Where(p => IsIso(p.Ngay)).Select(p => (P: p, K: KhoaPhieu(p), Kg: PhieuKhoCore.TotalsOf(p).Kg)).OrderByDescending(x => x.Kg > 0).ThenBy(x => x.P.CapNhat, StringComparer.Ordinal).ToList();
        // 1 chuyến nhận thêm phiếu khi cùng số cont, hoặc phiếu của LSX khác ghép chung cont; còn lại là chuyến riêng
        bool Nhan(Nhom g, Phieu p, HashSet<string> k)
        {
            if (g.P.Count > 0)
            {
                var c = ContCua(p); var cungCont = c.Length > 0 && g.P.Any(x => ContCua(x) == c);
                var khacLsx = !g.P.Any(x => KhoaPhieu(x).Overlaps(k)) && !(c.Length > 0 && g.P.Any(x => ContCua(x).Length > 0));
                if (!cungCont && !khacLsx) return false;
            }
            g.P.Add(p); return true;
        }
        con = con.Where(x =>   // 1) phiếu mang mã lịch
        {
            var g = (PhieuKhoService.TagOf(x.P)?.LichIds ?? new()).Select(id => byId.GetValueOrDefault(id)).FirstOrDefault(z => z is not null);
            return g is null || !Nhan(g, x.P, x.K);
        }).ToList();
        IEnumerable<Nhom> Cung(HashSet<string> k) => k.SelectMany(c => byCode[c]).Distinct();
        con = con.Where(x => !Cung(x.K).Where(g => g.G[0].Ngay == x.P.Ngay).OrderBy(g => g.P.Count).Any(g => Nhan(g, x.P, x.K))).ToList();   // 2) cùng LSX, cùng ngày
        con = con.Where(x =>   // 3) lịch đã xuất còn thiếu phiếu: phiếu cùng LSX lệch ngày (≤ 7 ngày), gần nhất
        {
            var g = Cung(x.K).Where(z => z.P.Count == 0 && z.G.All(l => l.TrangThai == "ok")).Select(z => (z, D: Math.Abs((DateOf(z.G[0].Ngay) - DateOf(x.P.Ngay)).TotalDays))).Where(z => z.D <= 7).OrderBy(z => z.D).Select(z => z.z).FirstOrDefault();
            return g is null || !Nhan(g, x.P, x.K);
        }).ToList();
        var le = new List<Nhom>();   // 4) phiếu không thuộc lịch nào
        foreach (var x in con) if (x.Kg > 0 && !le.Any(g => g.P[0].Ngay == x.P.Ngay && ContCua(x.P).Length > 0 && ContCua(g.P[0]) == ContCua(x.P) && Nhan(g, x.P, x.K))) le.Add(new Nhom { P = { x.P } });

        var today = Iso(now); var dau = nam + "-"; var ds = new List<Chuyen>();
        foreach (var g in groups.Concat(le))
        {
            var ngay = g.G.Count > 0 ? g.G[0].Ngay : g.P[0].Ngay; if (!ngay.StartsWith(dau, StringComparison.Ordinal)) continue;
            var xuat = g.G.Count > 0 ? g.G.All(z => z.TrangThai == "ok") : string.CompareOrdinal(ngay, today) < 0;
            double kg = 0; var thieuDong = false; var kh = new Dictionary<string, (string Ten, double Kg)>();
            void Cong(string ten, double v) { ten = TenKhach(ten); var k = PhieuKhoCore.LsxNorm(ten); kh[k] = (kh.TryGetValue(k, out var o) ? o.Ten : ten, (kh.TryGetValue(k, out o) ? o.Kg : 0) + v); }
            foreach (var p in g.P)
            {
                var t = PhieuKhoCore.TotalsOf(p); kg += t.Kg;
                for (var i = 0; i < p.Mh.Count; i++)
                {
                    var m = p.Mh[i]; if (t.Blocks[i].Kien == 0) continue;
                    thieuDong |= m.DongList.Any(d => PhieuKhoCore.Num(d.Kien) is > 0 && PhieuKhoCore.RowNet(d) is not > 0);
                    var mk = Codes(m.Lsx).Select(Khoa).ToHashSet(); if (mk.Count == 0) mk = KhoaPhieu(p);
                    var l = g.G.FirstOrDefault(z => z.Khach.Trim().Length > 0 && Codes(z.Lsx).Select(Khoa).Any(mk.Contains));
                    Cong(l?.Khach ?? (p.Khach.Trim().Length > 0 ? p.Khach : g.G.FirstOrDefault(z => z.Khach.Trim().Length > 0)?.Khach ?? ""), t.Blocks[i].Kg);
                }
            }
            if (kh.Count == 0) foreach (var k in g.G.Select(z => z.Khach).Concat(g.P.Select(p => p.Khach)).Where(z => z.Trim().Length > 0).DefaultIfEmpty("").Take(1)) Cong(k, 0);
            var thieu = g.P.Count == 0 ? "chưa có phiếu xuất kho" : kg <= 0 ? "phiếu chưa có số kiện / quy cách" : thieuDong ? "phiếu có dòng chưa có quy cách" : "";
            ds.Add(new Chuyen(ngay, xuat, g.P.Any(PhieuKhoCore.IsXe), g.G.Count > 0 && CoOf(g.G[0]) == "tp" || g.P.Select(PhieuKhoCore.TotalsOf).ToList() is var ts && ts.Sum(t => t.Tp) > ts.Sum(t => t.Aa) ? "tp" : "an", kg,
                string.Join(", ", (g.G.Count > 0 ? g.G.Select(z => z.Lsx) : g.P.Select(p => p.Lsx)).Where(z => z.Trim().Length > 0).Select(z => Label(z)).Distinct()), string.Join(", ", g.P.Select(p => p.SoPhieu).Where(z => z.Length > 0)), thieu, kh.Values.ToList()));
        }
        ds = ds.OrderBy(c => c.Ngay, StringComparer.Ordinal).ThenBy(c => c.SoPhieu, Comparer<string>.Create(PhieuKhoCore.NaturalCmp)).ToList();

        var ms = Enumerable.Range(0, 12).Select(_ => new Thang()).ToArray(); var ks = new Dictionary<string, KhachHang>();
        foreach (var c in ds)
        {
            var i = int.Parse(c.Ngay[5..7]) - 1; var m = ms[i];
            if (!c.Xuat) { m.KgPlan += c.Kg; if (c.Xe) m.XePlan++; else m.ContPlan++; continue; }
            m.Kg += c.Kg; if (c.Xe) m.Xe++; else m.Cont++; if (c.Co == "tp") m.Tp++; else m.An++;
            foreach (var (ten, kg) in c.Khach)
            {
                var k = PhieuKhoCore.LsxNorm(ten); if (!ks.TryGetValue(k, out var h)) ks[k] = h = new KhachHang { Ten = ten };
                h.Kg[i] += kg; if (c.Xe) h.Xe[i]++; else h.Cont[i]++;
            }
        }
        return new Data(nam, ms, ks.Values.OrderByDescending(k => k.TongKg).ThenBy(k => k.Ten, StringComparer.Ordinal).ToList(), ds);
    }

    private static string TenKhach(string? v) { var t = (v ?? "").Split(" · ")[0].Trim(); return t.Length > 0 ? t : KhongTen; }

    /// <summary>% thay đổi so với tháng liền trước (null = một trong hai tháng chưa có số kg).</summary>
    public static double? SoThangTruoc(Data d, int i) => i > 0 && d.Thangs[i].Kg > 0 && d.Thangs[i - 1].Kg > 0 ? (d.Thangs[i].Kg - d.Thangs[i - 1].Kg) / d.Thangs[i - 1].Kg * 100 : null;

    public static void Export(Data d, string path)
    {
        using var wb = new XLWorkbook();
        void Sheet(string ten, string tieuDe, string[] heads, List<object?[]> rows, object?[]? tong, int[] soLe, int phanTram = 0)
        {
            var ws = wb.AddWorksheet(ten); ws.Cell(1, 1).Value = tieuDe; ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
            ws.Cell(2, 1).Value = "Số kg theo phiếu xuất kho đã tạo"; ws.Cell(2, 1).Style.Font.Italic = true;
            for (var c = 0; c < heads.Length; c++) { var x = ws.Cell(4, c + 1); x.Value = heads[c]; x.Style.Font.SetBold().Font.SetFontColor(XLColor.White); x.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E78"); x.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; }
            var r = 5;
            foreach (var row in tong is null ? rows : rows.Append(tong))
            {
                for (var c = 0; c < row.Length; c++)
                {
                    var x = ws.Cell(r, c + 1);
                    if (row[c] is int n) { x.Value = n; x.Style.NumberFormat.Format = "#,##0"; }
                    else if (row[c] is double v) { x.Value = v; x.Style.NumberFormat.Format = phanTram == c + 1 ? "0.0%" : soLe.Contains(c + 1) ? "#,##0.00" : "#,##0"; }
                    else x.Value = row[c]?.ToString() ?? "";
                    if (ReferenceEquals(row, tong)) x.Style.Font.Bold = true;
                }
                r++;
            }
            ws.Range(4, 1, r - 1, heads.Length).Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
            ws.SheetView.FreezeRows(4); ws.Columns(1, heads.Length).AdjustToContents(4, r - 1);
        }
        double T(double kg) => Math.Round(kg / 1000, 3); var tk = d.Kg;
        Sheet("Theo tháng", $"THỐNG KÊ XUẤT HÀNG NĂM {d.Nam}", new[] { "Tháng", "Tấn đã xuất", "% cả năm", "Cont đã xuất", "Xe đã xuất", "Tấn / chuyến", "An An (chuyến)", "Thuận Phước (chuyến)", "Cont dự kiến", "Xe dự kiến", "Tấn dự kiến" },
            d.Thangs.Select((m, i) => new object?[] { $"{i + 1:00}/{d.Nam}", T(m.Kg), tk > 0 ? m.Kg / tk : 0.0, m.Cont, m.Xe, d.CoKg(i) > 0 ? T(m.Kg / d.CoKg(i)) : 0.0, m.An, m.Tp, m.ContPlan, m.XePlan, T(m.KgPlan) }).ToList(),
            new object?[] { "Cả năm", T(tk), tk > 0 ? 1.0 : 0.0, d.Thangs.Sum(m => m.Cont), d.Thangs.Sum(m => m.Xe), d.CoKg() > 0 ? T(tk / d.CoKg()) : 0.0, d.Thangs.Sum(m => m.An), d.Thangs.Sum(m => m.Tp), d.Thangs.Sum(m => m.ContPlan), d.Thangs.Sum(m => m.XePlan), T(d.Thangs.Sum(m => m.KgPlan)) }, new[] { 2, 6, 11 }, 3);
        Sheet("Khách hàng", $"KHÁCH HÀNG XUẤT NĂM {d.Nam} (TẤN)", new[] { "Khách hàng", "Cả năm", "Cont", "Xe" }.Concat(Enumerable.Range(1, 12).Select(i => "T" + i)).ToArray(),
            d.Khachs.Select(k => new object?[] { k.Ten, T(k.TongKg), k.Cont.Sum(), k.Xe.Sum() }.Concat(k.Kg.Select(v => (object?)T(v))).ToArray()).ToList(), null, Enumerable.Range(5, 12).Append(2).ToArray());
        Sheet("Từng chuyến", $"CÁC CHUYẾN XUẤT NĂM {d.Nam}", new[] { "Ngày", "LSX", "Số phiếu", "Khách hàng", "Loại", "Công ty", "Trạng thái", "Kg", "Ghi chú" },
            d.Chuyens.Select(c => new object?[] { Vn(c.Ngay), c.Lsx, c.SoPhieu, string.Join(" + ", c.Khach.Select(k => k.Ten)), c.Xe ? "Xe" : "Cont", c.Co == "tp" ? "Thuận Phước" : "An An", c.Xuat ? "Đã xuất" : "Dự kiến", Math.Round(c.Kg, 2), c.Thieu }).ToList(), null, new[] { 8 });
        wb.SaveInPlace(path);
    }
}

public sealed partial class LichXuatService
{
    /// <summary>1.538: xem được số kg ở Thống kê (số kg nằm trên Phiếu xuất kho).</summary>
    public bool XemKgPhieu => _session.Can(PhieuKhoService.PermKey, Perm.View);
    public bool CanXuatThongKe => CanView && _session.Can(PhieuKhoService.PermKey, Perm.Export);
    public ThongKeNam.Data ThongKe(int nam) { AutoDone(Rows, Now()); return ThongKeNam.Build(Rows, Phieus, nam, Now()); }
    public void XuatThongKe(ThongKeNam.Data d, string path)
    {
        if (!CanXuatThongKe) throw new BusinessException("Tài khoản không có quyền xuất file Phiếu xuất kho.");
        if (d.Chuyens.Count == 0) throw new BusinessException($"Năm {d.Nam} chưa có chuyến xuất nào.");
        ThongKeNam.Export(d, path);
        _audit.Log(_session.Username, "Lịch xuất", $"Xuất Excel thống kê năm {d.Nam}: {d.Done} chuyến, {d.Kg / 1000:#,0.00} tấn");
    }
}
