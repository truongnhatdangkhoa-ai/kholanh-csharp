using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KhoLanh.Core.Modules;
using KhoLanh.Core.SoDo;
using KhoLanh.Core.TonKho;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.389 — Nhập kiểm kê › popup «Thêm hàng nhập sau kiểm kê (F6)» (người dùng duyệt mẫu 09/12/2026, https://claude.ai/artifact/4NxNfpwUzkteoHJycDJDTh):
/// trong thời gian kiểm kê vẫn có hàng nhập (sản xuất, gởi kho, kiểm hàng, nhập khác…). Khu đã đếm xong mà có hàng nhập lên lại → người dùng CHỌN TAY dòng cần thêm vào trang kiểm kê.
/// <list type="bullet">
/// <item>File nhập của phần mềm chính («Báo cáo Kho 07 · Nhập xuất chi tiết» hoặc «Kho 08 · Nhập xuất trong ngày»): chỉ lấy Số lệnh (5RO-…) + Ngày chứng từ + Loại chứng từ.
/// Nạp nhiều file / nhiều ngày thì cộng dồn (sheet <see cref="Sheet"/>), mỗi số lệnh 1 ngày.</item>
/// <item>Hàng, vị trí HIỆN TẠI, số lượng lấy từ Tồn theo vị trí (Sơ đồ kho): dòng có Lô (Batch) bắt đầu bằng số lệnh. Khu Z (chưa vào vị trí) ngoài phạm vi kiểm kê → bỏ.</item>
/// <item>Gợi ý tích sẵn (người dùng vẫn sửa tay): khu đã đếm xong TRƯỚC ngày nhập và ngày nhập không sau ngày chốt tồn. Khu = Kho + Khu (VD TG2.E), ngày đếm xong = ngày trang kiểm kê cuối có vị trí thuộc khu.</item>
/// <item>Dòng thêm vào trang ghi Ghi chú «<see cref="GhiTag"/> 5RO-…» — nhờ đó lần sau biết dòng đã thêm (chống trùng), không cần lưu riêng.</item>
/// </list>
/// </summary>
public static class NhapSauKk
{
    public const string Sheet = "CS_NhapSauKk", GhiTag = "nhập sau KK ·";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Regex ReSo = new(@"^\s*([A-Za-z0-9]{2,}-\d{3,})", RegexOptions.Compiled);

    /// <summary>1 phiếu nhập: số lệnh (chữ hoa), ngày yyyy-MM-dd, loại chứng từ.</summary>
    public sealed record Phieu(string So, string Ngay, string Loai);
    public sealed class DocKq
    {
        public List<Phieu> Phieus = new(); public int Dong, BoQua; public string Sheet = ""; public List<string> Notes = new();
    }

    /// <summary>Số lệnh ở đầu chuỗi (VD «5RO-010201 NSX/14/C1/…» → «5RO-010201»), không có → "".</summary>
    public static string SoOf(string? s) => ReSo.Match(s ?? "") is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : "";

    /// <summary>Đọc bảng chữ của file nhập. Dòng tiêu đề (trong 20 dòng đầu) phải có «Số lệnh» + «Ngày chứng từ»; dòng không có số lệnh (dòng nhóm «Sum:», dòng tổng) bỏ qua.</summary>
    public static DocKq Doc(IReadOnlyList<string[]> rows, int nearYear, string? nearIso = null)
    {
        var o = new DocKq();
        int hr = -1; List<int> soCols = new(); int ngCol = -1, loaiCol = -1;
        for (var r = 0; r < Math.Min(20, rows.Count) && hr < 0; r++)
        {
            var hs = rows[r].Select(KiemKeCore.Hk).ToList();
            var so = hs.Select((h, i) => (h, i)).Where(x => x.h is "solenh" or "sochungtu" or "sophieu").Select(x => x.i).ToList();
            var ng = hs.FindIndex(h => h is "ngaychungtu" or "ngaynhap" or "ngayct");
            if (so.Count > 0 && ng >= 0) { hr = r; soCols = so; ngCol = ng; loaiCol = hs.FindIndex(h => h is "loaichungtu" or "loaict" or "loai"); }
        }
        if (hr < 0) { o.Notes.Add("Không thấy dòng tiêu đề có cột «Số lệnh» và «Ngày chứng từ»."); return o; }
        string Cell(string[] row, int c) => c >= 0 && c < row.Length ? (row[c] ?? "").Trim() : "";
        var by = new Dictionary<string, Phieu>(StringComparer.Ordinal); var lech = new HashSet<string>();
        for (var r = hr + 1; r < rows.Count; r++)
        {
            var row = rows[r];
            var so = soCols.Select(c => SoOf(Cell(row, c))).FirstOrDefault(x => x.Length > 0) ?? "";
            if (so.Length == 0) { if (row.Any(x => !string.IsNullOrWhiteSpace(x))) o.BoQua++; continue; }
            o.Dong++;
            var d = PhatSinh.ParseNgay(Cell(row, ngCol), nearYear, nearIso).Iso;
            var loai = Regex.Replace(Cell(row, loaiCol), @"\s+", " ").Trim();
            if (!by.TryGetValue(so, out var cur)) { by[so] = new Phieu(so, d, loai); continue; }
            if (d.Length > 0 && cur.Ngay.Length > 0 && d != cur.Ngay) lech.Add(so);
            if ((cur.Ngay.Length == 0 || (d.Length > 0 && string.CompareOrdinal(d, cur.Ngay) < 0)) || (cur.Loai.Length == 0 && loai.Length > 0))
                by[so] = cur with { Ngay = cur.Ngay.Length == 0 || (d.Length > 0 && string.CompareOrdinal(d, cur.Ngay) < 0) ? d : cur.Ngay, Loai = cur.Loai.Length > 0 ? cur.Loai : loai };
        }
        o.Phieus = by.Values.OrderBy(p => p.So, StringComparer.Ordinal).ToList();
        var thieu = o.Phieus.Count(p => p.Ngay.Length == 0);
        if (thieu > 0) o.Notes.Add($"{thieu} số lệnh không đọc được ngày chứng từ — sẽ không gợi ý tích.");
        if (lech.Count > 0) o.Notes.Add($"{lech.Count} số lệnh có nhiều ngày khác nhau ({string.Join(", ", lech.Take(5))}) — lấy ngày sớm nhất.");
        return o;
    }

    /// <summary>Đọc file nhập: sheet đầu tiên có dòng tiêu đề hợp lệ.</summary>
    public static DocKq DocFile(string path, int nearYear, string? nearIso = null)
    {
        var book = SheetText.Read(path); DocKq? first = null;
        foreach (var name in book.SheetNames)
        {
            var k = Doc(book.Sheets[name], nearYear, nearIso); k.Sheet = name;
            if (k.Phieus.Count > 0) return k;
            first ??= k;
        }
        return first ?? new DocKq { Notes = { "File không có trang tính nào." } };
    }

    // ------------------------------------------------------------------ lưu (cộng dồn)

    public sealed class Kho
    {
        public Dictionary<string, Phieu> Phieus = new(StringComparer.Ordinal); public List<string> Files = new();
        public string TuNgay => Phieus.Values.Select(p => p.Ngay).Where(x => x.Length > 0).DefaultIfEmpty("").Min() ?? "";
        public string DenNgay => Phieus.Values.Select(p => p.Ngay).Where(x => x.Length > 0).DefaultIfEmpty("").Max() ?? "";
    }
    private static JsonArray Arr(ISheetSource s, string sheet) { try { return JsonNode.Parse(s.Read(KiemKeService.Db, sheet)) as JsonArray ?? new(); } catch { return new(); } }
    private static string S(JsonNode? n) => ViTri.ViTriService.S(n);

    public static Kho Load(ISheetSource src)
    {
        var k = new Kho();
        foreach (var o in Arr(src, Sheet).OfType<JsonObject>())
        {
            var so = SoOf(S(o["so"])); if (so.Length == 0) continue;
            k.Phieus[so] = new Phieu(so, S(o["ngay"]), S(o["loai"]));
            var f = S(o["file"]); if (f.Length > 0 && !k.Files.Contains(f)) k.Files.Add(f);
        }
        return k;
    }

    /// <summary>Cộng dồn phiếu vào sheet (cùng số lệnh → thay bằng bản mới). Trả về (mới, cập nhật).</summary>
    public static (int Moi, int CapNhat) Merge(ISheetSource src, IEnumerable<Phieu> phieus, string file, string user)
    {
        var arr = Arr(src, Sheet); var idx = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var o in arr.OfType<JsonObject>()) { var so = SoOf(S(o["so"])); if (so.Length > 0) idx[so] = o; }
        int moi = 0, cn = 0; var at = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv);
        foreach (var p in phieus)
        {
            var row = new JsonObject { ["so"] = p.So, ["ngay"] = p.Ngay, ["loai"] = p.Loai, ["file"] = file, ["at"] = at, ["by"] = user };
            if (idx.TryGetValue(p.So, out var old)) { if (S(old["ngay"]) != p.Ngay || S(old["loai"]) != p.Loai) cn++; arr.Remove(old); }
            else moi++;
            arr.Add(row); idx[p.So] = row;
        }
        src.Write(KiemKeService.Db, new Dictionary<string, JsonArray?> { [Sheet] = arr });
        return (moi, cn);
    }
    public static void Clear(ISheetSource src) => src.Write(KiemKeService.Db, new Dictionary<string, JsonArray?> { [Sheet] = new JsonArray() });

    /// <summary>Ngày chốt tồn của Kiểm kê: ngày chốt đặt tay, không có → ngày dữ liệu file Tồn kho An An đã nạp (yyyy-MM-dd hoặc "").</summary>
    public static string ChotOf(ISheetSource src)
    {
        static JsonObject? J(JsonArray a) { if (a.Count == 0 || a[0] is not JsonObject o) return null; var t = S(o["data"]); if (t.StartsWith("__JSON__", StringComparison.Ordinal)) t = t[8..]; try { return JsonNode.Parse(t) as JsonObject; } catch { return null; } }
        var st = J(Arr(src, KiemKeService.SheetState)); var c = S(st?["chotDate"]);
        if (PhatSinh.IsoOk(c)) return c;
        var d = S(J(Arr(src, KiemKeService.SheetSnapMeta))?["date"]);
        var iso = PhatSinh.ParseNgay(d, DateTime.Today.Year).Iso;
        return PhatSinh.IsoOk(iso) ? iso : "";
    }

    // ------------------------------------------------------------------ ghép với Tồn theo vị trí + gợi ý

    /// <summary>Khu của vị trí («TG2.E»), khu Z / không đọc được → "".</summary>
    public static string KhuOf(string? vt) => Parse(vt) is { Z: false } p ? p.Kho + "." + p.Khu : "";

    /// <summary>Ngày đếm xong từng khu = ngày lớn nhất của các trang kiểm kê có vị trí thuộc khu (vt, ngày trang yyyy-MM-dd).</summary>
    public static Dictionary<string, string> KhuDates(IEnumerable<(string Vt, string Ngay)> lines)
    {
        var o = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (vt, ng) in lines)
        {
            var k = KhuOf(vt); if (k.Length == 0 || !PhatSinh.IsoOk(ng)) continue;
            if (!o.TryGetValue(k, out var cur) || string.CompareOrdinal(ng, cur) > 0) o[k] = ng;
        }
        return o;
    }

    /// <summary>1.393 (người dùng chốt 09/12/2026): mốc so sánh = cột «Ngày nhập» của các dòng trên trang kiểm kê, theo từng VỊ TRÍ
    /// (không phải ngày lưu / ngày tạo trang; trước đây lấy ngày trang cuối của cả khu nên gợi ý sai). Vị trí có dòng kiểm kê → Ngày nhập lớn nhất ở vị trí đó;
    /// vị trí chưa có dòng (ô trống lúc đếm) → lớn nhất của dãy; dãy chưa có → của khu. Dòng không có Ngày nhập thì bỏ qua.</summary>
    public sealed class DemNgay
    {
        public readonly Dictionary<string, string> Vt = new(StringComparer.Ordinal), Day = new(StringComparer.Ordinal), Khu = new(StringComparer.Ordinal);
        private static void Max(Dictionary<string, string> d, string k, string ng) { if (!d.TryGetValue(k, out var c) || string.CompareOrdinal(ng, c) > 0) d[k] = ng; }
        public static DemNgay Of(IEnumerable<(string Vt, string Ngay)> lines)
        {
            var o = new DemNgay();
            foreach (var (vt, ng) in lines)
            {
                if (Parse(vt) is not { Z: false } p || !PhatSinh.IsoOk(ng)) continue;
                Max(o.Vt, p.Code, ng); Max(o.Day, $"{p.Kho}.{p.Khu}.{p.D}", ng); Max(o.Khu, p.Kho + "." + p.Khu, ng);
            }
            return o;
        }
        /// <summary>(ngày đếm, cấp: «vị trí» / «dãy» / «khu») của 1 vị trí; chưa đếm → ("", "").</summary>
        public (string Ngay, string Cap) At(string kho, string khu, int d, string code)
        {
            if (Vt.TryGetValue(code, out var a)) return (a, "vị trí");
            if (Day.TryGetValue($"{kho}.{khu}.{d}", out var b)) return (b, "dãy");
            if (Khu.TryGetValue(kho + "." + khu, out var c)) return (c, "khu");
            return ("", "");
        }
    }

    public const string GoiY = "goiy", Truoc = "truoc", Cung = "cung", ChuaKk = "chuakk", SauChot = "sauchot", ThieuNgay = "thieungay";

    /// <summary>1 dòng có thể thêm: hàng của 1 số lệnh tại 1 vị trí (gộp các dòng cùng mã).</summary>
    public sealed class Dong
    {
        public string Code = "", Kho = "", Khu = "", Ma = "", Ten = "", So = "", Ngay = "", Loai = "", Dv = "kiện", State = "", KhuNgay = "", DemCap = "khu";
        public int D, T, K; public double Sl, Tl; public bool Added;
        /// <summary>1.394: cảnh báo trùng hàng đã đếm (cùng mã, cùng tầng) — "" nếu không.</summary>
        public string Trung = ""; public double TrungSl;
        /// <summary>1.445: dòng có được do gõ số lệnh (không có trong file nhập đã nạp) — chưa có ngày nhập / loại nhập.</summary>
        public bool Tim;
        public string Key => KeyOf(So, Code, Ma);
        public bool Tick => State == GoiY && !Added && Trung.Length == 0;
        public string Why => State switch
        {
            GoiY => $"{DemCap} đã đếm hàng nhập đến {Dm(KhuNgay)}: hàng mới",
            Truoc => $"{DemCap} đã đếm hàng nhập đến {Dm(KhuNgay)}: đã có trong số đếm",
            Cung => $"{DemCap} đã đếm hàng nhập {Dm(KhuNgay)}, cùng ngày: xem lại",
            ChuaKk => "khu chưa kiểm kê",
            SauChot => "sau ngày chốt tồn",
            ThieuNgay => Tim ? "tìm theo số lệnh · chưa có ngày nhập" : "phiếu không có ngày",
            _ => "",
        };
    }
    public static string KeyOf(string so, string code, string ma) => $"{so}|{code}|{KeyMa(ma)}";
    public static string Dm(string iso) => PhatSinh.IsoOk(iso) ? $"{iso[8..10]}/{iso[5..7]}" : iso;

    public static string StateOf(string ngay, string khuNgay, string chot)
    {
        if (!PhatSinh.IsoOk(ngay)) return ThieuNgay;
        if (PhatSinh.IsoOk(chot) && string.CompareOrdinal(ngay, chot) > 0) return SauChot;
        if (!PhatSinh.IsoOk(khuNgay)) return ChuaKk;
        var c = string.CompareOrdinal(ngay, khuNgay);
        return c > 0 ? GoiY : c < 0 ? Truoc : Cung;
    }

    /// <summary>Dòng hàng nhập (theo Tồn theo vị trí) của các phiếu đã nạp, bỏ khu Z. <paramref name="added"/> = khóa dòng đã thêm vào trang kiểm kê.</summary>
    public static List<Dong> Ghep(IEnumerable<Pos> pos, IReadOnlyDictionary<string, Phieu> phieus, IReadOnlyDictionary<string, string> khuNgay, string chot, IReadOnlySet<string> added)
    {
        var dn = new DemNgay(); foreach (var kv in khuNgay) dn.Khu[kv.Key] = kv.Value;
        return Ghep(pos, phieus, dn, chot, added);
    }
    /// <summary>1.393: như trên, ngày đếm theo vị trí → dãy → khu (<see cref="DemNgay"/>).
    /// 1.445: <paramref name="tim"/> = số lệnh người dùng gõ (<see cref="TimOf"/>) — lấy cả hàng của số lệnh khớp dù không có trong file nhập
    /// (dòng đó <see cref="Dong.Tim"/>, không có ngày / loại nhập → không tích sẵn). Số lệnh vừa có trong file vừa gõ → dùng ngày / loại của file.</summary>
    public static List<Dong> Ghep(IEnumerable<Pos> pos, IReadOnlyDictionary<string, Phieu> phieus, DemNgay dem, string chot, IReadOnlySet<string> added, IReadOnlyList<string>? tim = null)
    {
        var o = new Dictionary<string, Dong>(StringComparer.Ordinal);
        foreach (var p in pos)
        {
            if (p.Z) continue;
            foreach (var it in p.It)
            {
                var so = SoOf(it.Lo); if (so.Length == 0) continue;
                var timOnly = false;
                if (!phieus.TryGetValue(so, out var ph))
                {
                    if (tim is null || tim.Count == 0 || !Khop(so, tim)) continue;
                    ph = new Phieu(so, "", ""); timOnly = true;
                }
                var key = KeyOf(so, p.Code, it.Ma);
                if (!o.TryGetValue(key, out var d))
                {
                    var (kn, cap) = dem.At(p.Kho, p.Khu, p.D, p.Code);
                    o[key] = d = new Dong
                    {
                        Code = p.Code, Kho = p.Kho, Khu = p.Khu, D = p.D, T = p.T, K = p.K, Ma = it.Ma, Ten = it.Ten, Tl = it.Tl, Dv = it.Dv, So = so, Ngay = ph.Ngay, Loai = ph.Loai,
                        KhuNgay = kn, DemCap = cap.Length > 0 ? cap : "khu", State = StateOf(ph.Ngay, kn, chot), Added = added.Contains(key), Tim = timOnly,
                    };
                }
                d.Sl += it.Sl; if (d.Tl == 0) d.Tl = it.Tl;
            }
        }
        return o.Values.OrderBy(d => d.Kho, StringComparer.Ordinal).ThenBy(d => d.Khu, StringComparer.Ordinal).ThenBy(d => d.D).ThenBy(d => d.T).ThenBy(d => d.K)
            .ThenBy(d => d.Ngay, StringComparer.Ordinal).ThenBy(d => d.So, StringComparer.Ordinal).ThenBy(d => d.Ma, StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ 1.445: tìm theo số lệnh (người dùng 17/12/2026: «tìm theo số lệnh từ tồn vị trí để nhập vào»)

    /// <summary>Tách ô số lệnh người dùng gõ / dán (cách nhau bằng dấu cách, phẩy, chấm phẩy, xuống dòng, Tab) → các số lệnh, chữ hoa, không trùng.
    /// Gõ đủ «5RO-010208» hoặc chỉ phần số «010208» / «10208» (≥ 3 chữ số) đều được; chữ khác (VD «NSX/1» dán kèm lô) bỏ qua.</summary>
    public static List<string> TimOf(string? text)
    {
        var o = new List<string>();
        foreach (var raw in Regex.Split(text ?? "", @"[\s,;]+"))
        {
            var t = raw.Trim().ToUpperInvariant(); if (t.Length == 0) continue;
            var so = SoOf(t); var v = so.Length > 0 ? so : t.All(char.IsDigit) && t.Length >= 3 ? t : "";
            if (v.Length == 0) continue;
            if (!o.Contains(v)) o.Add(v);
        }
        return o;
    }

    /// <summary>Số lệnh <paramref name="so"/> (VD «5RO-010208») khớp 1 trong các từ tìm: trùng nguyên, hoặc từ chỉ là phần số và bằng phần số sau dấu «-» (bỏ số 0 đầu).</summary>
    public static bool Khop(string so, IEnumerable<string> tim)
    {
        var i = so.LastIndexOf('-'); var num = (i >= 0 ? so[(i + 1)..] : so).TrimStart('0');
        foreach (var t in tim)
        {
            if (string.Equals(t, so, StringComparison.OrdinalIgnoreCase)) return true;
            if (t.All(char.IsDigit) && t.TrimStart('0') is { Length: > 0 } tn && tn == num) return true;
        }
        return false;
    }

    /// <summary>Từ tìm (<see cref="TimOf"/>) không thấy trong Tồn theo vị trí: (không có ở đâu, chỉ có ở khu Z).</summary>
    public static (List<string> KhongCo, List<string> ChiKhuZ) TimThieu(IEnumerable<Pos> pos, IReadOnlyList<string> tim)
    {
        var ngoai = new HashSet<string>(StringComparer.Ordinal); var z = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in pos) foreach (var it in p.It) { var so = SoOf(it.Lo); if (so.Length > 0) (p.Z ? z : ngoai).Add(so); }
        var khong = new List<string>(); var chiZ = new List<string>();
        foreach (var t in tim)
        {
            if (ngoai.Any(so => Khop(so, new[] { t }))) continue;
            (z.Any(so => Khop(so, new[] { t })) ? chiZ : khong).Add(t);
        }
        return (khong, chiZ);
    }

    /// <summary>Khóa các dòng đã thêm, đọc từ Ghi chú «nhập sau KK · 5RO-…» trên các trang kiểm kê (vt, mã, ghi chú).</summary>
    public static HashSet<string> AddedOf(IEnumerable<(string Vt, string Ma, string Ghi)> rows)
    {
        var o = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (vt, ma, ghi) in rows)
        {
            var i = (ghi ?? "").IndexOf(GhiTag, StringComparison.OrdinalIgnoreCase); if (i < 0) continue;
            var so = SoOf(ghi![(i + GhiTag.Length)..]); if (so.Length == 0) continue;
            var code = Parse(vt)?.Code ?? (vt ?? "").Trim().ToUpperInvariant();
            o.Add(KeyOf(so, code, ma));
        }
        return o;
    }

    /// <summary>Giá trị từng ô của 1 dòng thêm vào trang: Vị trí, Mã hàng, Tên, Size, Số lượng, Trọng lượng, Đặc tính, Ngày nhập (= ngày chứng từ), Ghi chú «nhập sau KK · số lệnh».</summary>
    public static List<(int C, string V)> Cells(SoDoChon.Cot c, int ngayCol, Dong d, Func<string, string, string> sizeOf)
    {
        var o = new List<(int, string)>();
        void Put(int col, string v) { if (col >= 0) o.Add((col, v)); }
        Put(c.Vt, d.Code); Put(c.Ma, d.Ma); Put(c.Ten, d.Ten); Put(c.Size, sizeOf(d.Ma, d.Ten));
        Put(c.Sl, Math.Round(d.Sl, 4).ToString("R", Inv));
        if (d.Tl != 0) Put(c.Tl, d.Tl.ToString("R", Inv));
        if (SoDoChon.DacTinh(d.Ten) is { Length: > 0 } dt) Put(c.Dt, dt);
        if (SoDoChon.HopDong(d.Ten) is { Length: > 0 } hd) Put(c.Hd, hd);
        if (PhatSinh.IsoOk(d.Ngay)) Put(ngayCol, $"{d.Ngay[8..10]}/{d.Ngay[5..7]}/{d.Ngay[..4]}");
        Put(c.Ghi, $"{GhiTag} {d.So}" + (d.Loai.Length > 0 ? " · " + d.Loai : ""));
        return o;
    }

    /// <summary>Vị trí · Ngày nhập của dòng (yyyy-MM-dd, "" nếu trống — 1.393, trước là ngày trang) · mã · ghi chú của mọi dòng trên các trang kiểm kê
    /// (để tính mốc ngày theo vị trí + dòng đã thêm).</summary>
    public static List<(string Vt, string Ngay, string Ma, string Ghi, double Con, string Page)> KkRows(Entry.EntryService entry)
    {
        var o = new List<(string, string, string, string, double, string)>();
        foreach (var p in entry.Pages().Where(KiemKeService.IsKkPage))
        {
            var c = KiemKeCore.PageCols(p.Columns.Select(x => x.Header)); if (!c.TryGetValue("vt", out var vt)) continue;
            int ma = c.GetValueOrDefault("ma", -1), gc = c.GetValueOrDefault("gc", -1), nd = NgayNhapCol(p.Columns.Select(x => x.Header));
            var near = KiemKeCore.NgayOf(p.Name, p.CreatedAt);
            string At(string[] r, int i) => i >= 0 && i < r.Length ? r[i] ?? "" : "";
            int sk = c.GetValueOrDefault("sk", -1), xs = c.GetValueOrDefault("xs", -1), sc = c.GetValueOrDefault("sc", -1);
            foreach (var r in entry.Load(p)) { var v = At(r, vt).Trim(); if (v.Length > 0) o.Add((v, NgayIso(At(r, nd), near), At(r, ma).Trim(), At(r, gc), ConLai(At(r, sk), At(r, xs), At(r, sc)), p.Id)); }
        }
        return o;
    }

    /// <summary>Số còn lại của 1 dòng kiểm kê: cột «Số lượng còn lại» nếu có số, không thì Số lượng − SL xuất (hàng đã xuất hết → 0).</summary>
    public static double ConLai(string? sl, string? xuat, string? conLai)
    {
        if (KiemKeCore.Num(conLai) is { } c && !double.IsNaN(c)) return Math.Max(0, c);
        var a = KiemKeCore.Num(sl) is { } x && !double.IsNaN(x) ? x : 0; var b = KiemKeCore.Num(xuat) is { } y && !double.IsNaN(y) ? y : 0;
        return Math.Max(0, a - b);
    }

    /// <summary>1.394 (người dùng yêu cầu 09/12/2026): cảnh báo dòng nhập mới có thể TRÙNG hàng đã đếm trên trang kiểm kê.
    /// Cùng mã, cùng Kho · Khu · Dãy · TẦNG — cho phép lệch khoang trong tầng (1 tầng ≤ 4 khoang ≈ 4 pallet ≈ 200–240 kiện); bỏ dòng đã xuất hết
    /// (còn lại = 0) và dòng do chính popup thêm. Dòng nghi trùng không tích sẵn. <paramref name="maxKhoang"/> = độ lệch khoang tối đa (mặc định 3 → cả tầng 4 khoang).</summary>
    public static void DanhTrung(IEnumerable<Dong> rows, IEnumerable<(string Vt, string Ma, string Ghi, double Con)> kk, int maxKhoang = 3)
    {
        var idx = new Dictionary<string, List<(int K, double Con)>>(StringComparer.Ordinal);
        foreach (var (vt, ma, ghi, con) in kk)
        {
            if (con <= 0 || (ghi ?? "").Contains(GhiTag, StringComparison.OrdinalIgnoreCase) || Parse(vt) is not { Z: false } p) continue;
            var key = $"{p.Kho}.{p.Khu}.{p.D}.{p.T}|{KeyMa(ma)}";
            if (!idx.TryGetValue(key, out var l)) idx[key] = l = new();
            l.Add((p.K, con));
        }
        foreach (var d in rows)
        {
            d.Trung = ""; d.TrungSl = 0;
            if (d.Added || !idx.TryGetValue($"{d.Kho}.{d.Khu}.{d.D}.{d.T}|{KeyMa(d.Ma)}", out var l)) continue;
            var m = l.Where(x => Math.Abs(x.K - d.K) <= maxKhoang).ToList(); if (m.Count == 0) continue;
            d.TrungSl = m.Sum(x => x.Con);
            var ks = string.Join(", ", m.Select(x => x.K).Distinct().OrderBy(x => x));
            d.Trung = $"trùng? tầng {d.T} đã đếm {d.TrungSl.ToString("#,0.##", Inv)} {d.Dv} (khoang {ks})";
        }
    }

    /// <summary>Ô Ngày nhập (dd/MM/yyyy, dd/MM…) → yyyy-MM-dd; trống / sai → "". <paramref name="near"/> = ngày trang (đoán năm khi thiếu).</summary>
    public static string NgayIso(string? raw, string near)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var y = PhatSinh.IsoOk(near) ? int.Parse(near[..4]) : DateTime.Today.Year;
        var iso = PhatSinh.ParseNgay(raw, y, PhatSinh.IsoOk(near) ? near : null).Iso;
        return PhatSinh.IsoOk(iso) ? iso : "";
    }

    /// <summary>Cột «Ngày nhập» của trang (không phải Ngày xuất), -1 = không có.</summary>
    public static int NgayNhapCol(IEnumerable<string> headers) =>
        headers.Select((h, i) => (h: KiemKeCore.Hk(h), i)).Where(x => x.h is "ngaynhap").Select(x => x.i).DefaultIfEmpty(-1).First();
}
