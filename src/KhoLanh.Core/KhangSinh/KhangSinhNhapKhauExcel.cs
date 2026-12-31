using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using KhoLanh.Core.TonKho;
using Nk = KhoLanh.Core.KhangSinh.KhangSinhNhapKhau;

namespace KhoLanh.Core.KhangSinh;

/// <summary>
/// 1.523 — Nạp kết quả TÔM NHẬP KHẨU từ Excel (trước chỉ nạp được PDF phiếu). Bảng một dòng = một MẪU; các dòng cùng
/// Số phiếu + Ngày phân tích + INVOICE + Contract là một phiếu → cho ra <see cref="Nk.Phieu"/> như bộ đọc PDF, dùng chung hộp xác nhận,
/// thay bản cũ và hoàn tác. Cột nhận theo tên + tên đồng nghĩa + tên đã nhớ (<see cref="CotNap"/>), không đoán im lặng.
/// Đặc tính / Kết quả để trống thì tính theo bảng Quy định; file có ghi thì giữ đúng chữ trong file.
/// </summary>
public static class KhangSinhNhapKhauExcel
{
    private static readonly (string Key, MauFile.Cot Cot, int W)[] Cols =
    {
        ("so", new("Số phiếu", "Phiếu", "Số PT"), 12), ("date", new("Ngày phân tích", "Ngày PT", "Ngày kiểm"), 15), ("nuoc", new("Nước", "Nước xuất xứ", "Xuất xứ", "Quốc gia"), 12),
        ("inv", new("INVOICE", "INV", "Số INVOICE", "INVOICE NO", "Số INV"), 22), ("invd", new("Ngày INVOICE", "Ngày INV"), 14),
        ("ct", new("Contract", "Số Contract", "Contract No"), 20), ("tp", new("TP", "Số TP"), 8),
        ("hang", new("Hàng", "Tên hàng", "Mặt hàng"), 14), ("size", new("Size", "Cỡ", "Cỡ tôm"), 10),
        ("mau", new("Mẫu", "Mẫu số", "STT mẫu", "Số thứ tự mẫu"), 8), ("ten", new("Tên mẫu"), 0), ("kien", new("Kiện", "Số kiện"), 8), ("dn", new("Ngày nhập", "Ngày nhập hàng"), 14),
        ("enro", new("Enro", "Enrofloxacin"), 9), ("cipro", new("Cipro", "Ciprofloxacin"), 9), ("oxy", new("Oxy", "Oxytetracyclin", "Oxytetracycline"), 9),
        ("doxy", new("Doxy", "Doxycyclin", "Doxycycline"), 9), ("sulfo", new("Sulfo", "Sulfonamides", "Sulfa"), 9), ("aoz", new("AOZ"), 9), ("cap", new("CAP", "Chloramphenicol"), 9),
        ("kq", new("Kết quả", "Kết quả đạt"), 26), ("dt", new("Đặc tính", "Đặt tính", "Ký hiệu"), 14), ("gc", new("Ghi chú"), 34),
    };
    private static readonly string[] Need = { "date", "inv", "size", "mau" };
    private static readonly List<MauFile.Cot> Defs = Cols.Select(c => c.Cot).ToList();
    /// <summary>Cột bắt buộc (hộp chọn cột khi file đổi tên).</summary>
    public static IReadOnlyList<MauFile.Cot> CotBatBuoc => Cols.Where(c => Need.Contains(c.Key)).Select(c => c.Cot).ToList();

    private const string SheetHuongDan = "Hướng dẫn";
    private static bool LaHuongDan(string ten) => KhangSinhCore.NormText(ten).StartsWith("huong dan", StringComparison.Ordinal);

    public static List<Nk.Phieu> Read(byte[] bytes, string fileName, IReadOnlyList<KhangSinhCore.Rule> rules, IReadOnlyDictionary<string, List<string>>? alias = null)
    {
        using var wb = WorkbookIo.OpenXlsx(bytes);
        var phieu = new Dictionary<string, Nk.Phieu>();
        var chung = new List<string>();        // cảnh báo của cả file
        List<string>? thieuHead = null; var thieuTen = "";
        var coBang = false;
        foreach (var ws in wb.Worksheets.Where(w => !LaHuongDan(w.Name)))
        {
            var used = ws.RangeUsed(); if (used is null) continue;
            int r2 = used.LastRow().RowNumber(), c2 = used.LastColumn().ColumnNumber();
            var gop = NapLuoi.Gop(ws);
            var grid = new List<string[]>();
            for (var r = 1; r <= r2; r++)
                grid.Add(Enumerable.Range(1, c2).Select(c => KhangSinhService.CellText(NapLuoi.O(ws, gop, r, c)).Trim()).ToArray());
            var h = NapLuoi.DongTieuDe(grid, Defs, alias, 3);
            if (h < 0) continue;
            var khop = NapLuoi.Khop(grid[h], Defs, alias);
            var col = Cols.Where(c => khop.ContainsKey(c.Cot.Label)).ToDictionary(c => c.Key, c => khop[c.Cot.Label]);
            // có cột «Tên mẫu» kiểu "Tôm HLSO 51/60 nhập khẩu" thì Size lấy ở đó được
            var thieu = Need.Where(k => !col.ContainsKey(k) && !(k == "size" && col.ContainsKey("ten"))).ToList();
            var ctCo = Nk.Keys.Where(col.ContainsKey).ToList();
            if (thieu.Count > 0 || ctCo.Count == 0)
            {
                if (thieuHead is null || khop.Count > 0)
                {
                    thieuHead ??= grid[h].Where(x => x.Length > 0).ToList();
                    if (thieuTen.Length == 0) thieuTen = $"sheet «{ws.Name}» thiếu cột: " + string.Join(", ", thieu.Select(k => Cols.First(c => c.Key == k).Cot.Label).Concat(ctCo.Count == 0 ? new[] { "các chỉ tiêu Enro … CAP" } : Array.Empty<string>()));
                }
                chung.Add($"– Bỏ qua sheet «{ws.Name}»: không đủ cột của bảng tôm nhập khẩu.");
                continue;
            }
            coBang = true;
            var khongCo = KhangSinhCore.Fields.Where(f => !col.ContainsKey(f.Key)).Select(f => f.Label).ToList();
            if (khongCo.Count > 0) chung.Add($"– Sheet «{ws.Name}» không có cột {string.Join(", ", khongCo)} → để trống.");
            for (var r = h + 1; r < grid.Count; r++)
            {
                string G(string k) => col.TryGetValue(k, out var i) ? grid[r][i] : "";
                // dòng trống / dòng tổng / chữ ký cuối bảng: không INVOICE, không số mẫu
                if (G("inv").Length == 0 && G("mau").Length == 0) continue;
                var loi = new List<string>();
                string Ngay(string k, string ten)
                {
                    var iso = Nk.ParseDate(G(k));
                    if (iso is null) loi.Add($"– {ws.Name} dòng {r + 1}: {ten} «{G(k)}» không hiểu → để trống.");
                    return iso ?? "";
                }
                string so = G("so"), inv = G("inv"), ct = G("ct"), date = Ngay("date", "Ngày phân tích");
                var key = string.Join("|", Nk.Fold(so), Nk.Fold(inv), Nk.Fold(ct), date);
                if (!phieu.TryGetValue(key, out var p))
                    phieu[key] = p = new Nk.Phieu { File = fileName, Bytes = bytes, TuExcel = true, So = so, Date = date, Invoice = inv, Contract = ct };
                if (p.Country.Length == 0) p.Country = G("nuoc");
                if (p.InvDate.Length == 0) p.InvDate = Ngay("invd", "Ngày INVOICE");
                if (p.Tp.Length == 0)
                {
                    var tp = Regex.Match(G("tp"), @"\d+");
                    if (!tp.Success) tp = Regex.Match(ct, @"(?<=^TP[\s\-]*)\d+", RegexOptions.IgnoreCase);
                    if (tp.Success) p.Tp = tp.Value.TrimStart('0') is { Length: > 0 } t ? t : tp.Value;
                }
                var m = new Nk.Mau { NgayNhap = Ngay("dn", "Ngày nhập"), Kq = G("kq"), DatTinh = G("dt").Replace(" ", ""), GhiChu = G("gc") };
                var stt = Regex.Match(G("mau"), @"^\s*(?:M[ẫa]u\s*)?(\d{1,4})\s*$", RegexOptions.IgnoreCase);
                if (stt.Success) m.Stt = int.Parse(stt.Groups[1].Value, CultureInfo.InvariantCulture);
                else { m.Stt = p.MaxStt + 1; loi.Add($"– {ws.Name} dòng {r + 1}: số mẫu «{G("mau")}» không phải số → đánh số {m.Stt}."); }
                // Hàng + Size nằm trong tên mẫu, như phiếu PDF
                var (hang, size) = G("ten").Length > 0 ? Nk.HangSize(G("ten")) : ("", "");
                if (G("hang").Length > 0) hang = Nk.HangSize(G("hang")).Hang;
                if (G("size").Length > 0) size = Regex.Replace(G("size"), @"\s+", "");
                Nk.SetHangSize(new[] { m }, hang, size);
                var kien = G("kien").Replace(",", "");
                if (int.TryParse(kien, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) && k >= 0) m.Kien = k;
                else if (kien.Length > 0) loi.Add($"– {ws.Name} dòng {r + 1}: số kiện «{G("kien")}» không phải số nguyên → để trống.");
                foreach (var f in Nk.Keys) m.Inputs[f] = G(f).Equals("nd", StringComparison.OrdinalIgnoreCase) ? "ND" : G(f);
                DienKetQua(m, rules);
                p.Mau.Add(m); p.Issues.AddRange(loi);
            }
        }
        if (!coBang)
            throw thieuHead is null
                ? new Services.BusinessException("Không thấy bảng tôm nhập khẩu trong file (cần các cột INVOICE, Ngày phân tích, Size, Mẫu và các chỉ tiêu). Bấm ⋯ Thêm › «Tải file Excel mẫu…» để lấy mẫu.")
                : new CotThieuException($"File chưa đúng mẫu tôm nhập khẩu — {thieuTen}.\nBấm ⋯ Thêm › «Tải file Excel mẫu…» để lấy mẫu.", thieuHead);
        // phiếu ngày sau nạp sau → bản mới nhất là bản còn lại khi trùng INV + Contract + Size
        var list = phieu.Values.OrderBy(p => p.Date, StringComparer.Ordinal).ToList();
        if (list.Count == 0) throw new Services.BusinessException("Bảng tôm nhập khẩu chưa có dòng mẫu nào.");
        list[0].Issues.InsertRange(0, chung);
        foreach (var g in list.SelectMany(p => p.BySize().Select(s => (P: p, s.Hang, s.Size)))
                     .GroupBy(x => (Nk.Fold(x.P.Invoice), Nk.Fold(x.P.Contract), Nk.Fold(x.Hang), Nk.Fold(x.Size))).Where(g => g.Count() > 1))
            foreach (var x in g.SkipLast(1))
                x.P.Issues.Add($"– INV {x.P.Invoice} · {x.Hang} {x.Size} có ở nhiều phiếu trong file: nạp hết thì phiếu ngày {KhangSinhCore.Dmy(g.Last().P.Date)} thay phiếu ngày {KhangSinhCore.Dmy(x.P.Date)} (bản cũ giữ ở lịch sử).");
        foreach (var p in list) { p.Mau = p.Mau.OrderBy(m => m.Stt).ToList(); Nk.Check(p, rules); }
        return list;
    }

    /// <summary>Đặc tính / Kết quả còn trống → theo bảng Quy định (*** = không phân tích, coi như không có số đo). Chỉ tiêu còn ô trống → không tính.</summary>
    private static void DienKetQua(Nk.Mau m, IReadOnlyList<KhangSinhCore.Rule> rules)
    {
        KhangSinhCore.Rule? rule;
        if (m.DatTinh.Length > 0)
            rule = int.TryParse(Regex.Match(m.DatTinh, @"^\d+").Value, out var n) ? rules.FirstOrDefault(r => r.Stt == n) : null;
        else
        {
            if (m.Inputs.Values.Any(v => v.Length == 0)) return;
            rule = KhangSinhCore.PickBest(rules, m.Inputs.ToDictionary(x => x.Key, x => x.Value.StartsWith('*') ? "" : x.Value));
            if (rule is not null) m.DatTinh = rule.KyHieu;
        }
        if (rule is not null && m.Kq.Length == 0) m.Kq = rule.Dat;
    }

    /// <summary>File mẫu trống để điền: sheet nạp + sheet hướng dẫn có dòng ví dụ (sheet hướng dẫn không được nạp).</summary>
    public static void GhiMau(string path)
    {
        using var wb = new XLWorkbook();
        var cols = Cols.Where(c => c.W > 0).ToList();
        void Dau(IXLWorksheet ws, int r)
        {
            for (var i = 0; i < cols.Count; i++)
            {
                var c = ws.Cell(r, i + 1); c.Value = cols[i].Cot.Label; c.Style.Font.Bold = true;
                c.Style.Fill.BackgroundColor = XLColor.FromHtml(Need.Contains(cols[i].Key) || Nk.Keys.Contains(cols[i].Key) ? "#FFF2D6" : "#E8EEF6");
                c.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; c.Style.Border.OutsideBorderColor = XLColor.FromHtml("#C9D2DC");
                c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Column(i + 1).Width = cols[i].W;
            }
        }
        var ws1 = wb.AddWorksheet("Tôm nhập khẩu");
        Dau(ws1, 1); ws1.SheetView.FreezeRows(1);
        foreach (var k in new[] { "so", "inv", "ct", "size" }) ws1.Column(cols.FindIndex(c => c.Key == k) + 1).Style.NumberFormat.Format = "@";   // 51/60, 19/11… không bị Excel đổi thành ngày
        foreach (var k in new[] { "date", "invd", "dn" }) ws1.Column(cols.FindIndex(c => c.Key == k) + 1).Style.NumberFormat.Format = "dd/mm/yyyy";

        var ws2 = wb.AddWorksheet(SheetHuongDan);
        var vd = new Dictionary<string, XLCellValue>
        {
            ["so"] = "19/KS 11", ["nuoc"] = "Ấn Độ", ["inv"] = "INV-001/2026", ["ct"] = "TP-143/26-ABC", ["tp"] = 143, ["hang"] = "Tôm HLSO", ["size"] = "51/60", ["kien"] = 50,
            ["date"] = new DateTime(2026, 11, 19), ["invd"] = new DateTime(2026, 11, 1), ["dn"] = new DateTime(2026, 11, 18),
        };
        Dau(ws2, 1);
        for (var r = 0; r < 2; r++)
            for (var i = 0; i < cols.Count; i++)
            {
                var k = cols[i].Key; var c = ws2.Cell(r + 2, i + 1);
                if (k is "date" or "invd" or "dn") c.Style.NumberFormat.Format = "dd/mm/yyyy"; else if (k is "so" or "size") c.Style.NumberFormat.Format = "@";
                if (vd.TryGetValue(k, out var v)) c.Value = v;
                else if (k == "mau") c.Value = r + 1;
                else if (Nk.Keys.Contains(k)) { if (r == 1 && k == "aoz") c.Value = 0.11; else c.Value = "ND"; }
            }
        var huong = new[]
        {
            "Mỗi dòng là một mẫu. Các dòng cùng Số phiếu + Ngày phân tích + INVOICE + Contract là một phiếu; một file chứa nhiều phiếu được.",
            "Cột vàng phải điền: Ngày phân tích, INVOICE, Size, Mẫu và 7 chỉ tiêu (ND = không phát hiện, *** = không phân tích, hoặc số đo).",
            "Kết quả và Đặc tính để trống thì app tự tính theo bảng Quy định kháng sinh; có ghi thì app giữ đúng chữ trong file.",
            "Số phiếu, Contract thiếu vẫn nạp được nhưng dòng sẽ vàng, phải tự tích duyệt ở hộp xác nhận.",
            "Trùng INVOICE + Contract + Hàng + Size với phiếu đã nạp: phiếu mới thay phiếu cũ, bản cũ giữ trong lịch sử.",
            "Sheet «Hướng dẫn» này không được nạp.",
        };
        for (var i = 0; i < huong.Length; i++) ws2.Cell(i + 6, 1).Value = huong[i];
        wb.SaveInPlace(path);
    }
}
