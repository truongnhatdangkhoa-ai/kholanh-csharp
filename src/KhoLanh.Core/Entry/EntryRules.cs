using System.Globalization;
using System.Text.RegularExpressions;
using KhoLanh.Core.Grid;
using KhoLanh.Core.SoDo;

namespace KhoLanh.Core.Entry;

/// <summary>
/// Ô TỰ ĐIỀN của trang Nhập liệu (1.62) — hàm thuần, dùng cho lưới (mỗi lần sửa / dán) và khi lưu:
///  · cột "tự điền theo mã" (Tên hàng / Size / Trọng lượng): đổi Mã hàng (gõ, dán nhiều dòng, điền xuống) → cập nhật theo danh mục / tồn;
///    cột cùng tên ở trang cũ (chưa đặt tự điền) chỉ được điền khi ô đang trống hoặc đang là giá trị tự điền của mã cũ;
///  · cột "Ngày tạo dòng": dòng trống được nhập lần đầu → ngày hôm nay; sửa dòng về sau KHÔNG đổi ngày (sửa tay được);
///  · cột công thức: tính lại cho dòng vừa đổi.
/// Dòng bị xóa hết phần nhập tay → các ô tự điền / công thức của dòng cũng được xóa.
/// </summary>
public static class EntryRules
{
    public const string Ten = "ten", Size = "size", Tl = "tl", Today = "today", NgayXuat = "ngayxuat", Dt = "dt";

    public static readonly (string Key, string Label)[] AutoKinds =
    {
        ("", "Không"), (Ten, "Tên hàng theo mã"), (Size, "Size theo mã"), (Tl, "Trọng lượng theo mã"), (Today, "Ngày tạo dòng"), (NgayXuat, "Ngày khi gõ SL xuất"),
        (Dt, "Đặc tính theo lô (kết quả kháng sinh)"),
    };
    public static string AutoLabel(string? key) => AutoKinds.FirstOrDefault(a => a.Key == (key ?? "")).Label ?? "Không";
    /// <summary>Chữ người dùng gõ / chọn ở ô "Tự điền" → khóa.</summary>
    public static string AutoKey(string? label)
    {
        var f = GridFilter.Fold(label ?? "").Trim();
        if (f.Length == 0 || f.StartsWith("khong")) return "";
        if (f == NgayXuat || (f.StartsWith("ngay") && f.Contains("xuat"))) return NgayXuat;
        if (f.StartsWith("ngay") || f.Contains("hom nay") || f == Today) return Today;
        if (f.StartsWith("dac tinh") || f == Dt) return Dt;
        if (f.StartsWith("ten") || f == Ten) return Ten;
        if (f.StartsWith("size") || f.StartsWith("co")) return Size;
        if (f.StartsWith("trong") || f.StartsWith("tl") || f.StartsWith("kg")) return Tl;
        return "";
    }

    /// <summary>Thông tin một mã hàng để tự điền. <paramref name="TlCu"/> (1.442) = Trọng lượng sai các bản trước từng tự điền cho mã (kg của 1 gói) —
    /// ô đang đúng số đó vẫn coi là ô tự điền, được thay khi gõ lại mã.</summary>
    public sealed record Info(string Ten, string Size, string Tl, string TlCu = "");

    private static readonly string[] CodeNames = { "ma hang", "ma", "ma hh", "ma sp", "ma san pham", "item code", "code" };
    public static bool IsCodeCol(GridColumn c) => CodeNames.Contains(GridFilter.Fold(c.Header).Trim());
    public static int CodeCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++) if (IsCodeCol(cols[i])) return i;
        return -1;
    }

    /// <summary>Cột Đặc tính: đặt tự điền «dt» hoặc (trang cũ) tên cột là «Đặc tính».</summary>
    public static bool IsDtCol(GridColumn c) => c.Auto == Dt || (c.Auto.Length == 0 && c.Formula.Length == 0 && GridFilter.Fold(c.Header).Trim() == "dac tinh");

    /// <summary>Cột chưa đặt tự điền nhưng tên cột cho biết nội dung (trang cũ / mẫu tự làm): Tên hàng, Size, Trọng lượng / Kg / thùng.</summary>
    public static string ImplicitAuto(GridColumn c)
    {
        if (c.Auto.Length > 0 || c.Formula.Length > 0) return "";
        return GridFilter.Fold(c.Header).Trim() switch
        {
            "ten hang" or "ten" or "ten san pham" => Ten,
            "size" or "kich co" => Size,
            "trong luong" or "tl" or "kg / thung" or "kg/thung" or "kg thung" or "tl thung" or "trong luong thung" => Tl,
            _ => "",
        };
    }

    /// <summary>1.130: cột Vị trí (Vị trí / VT).</summary>
    public static int VtCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() is "vi tri" or "vt" or "vitri") return i;
        return -1;
    }

    private const string Sep = @"[.\s\-/]*";
    private static readonly Regex ReVtFull = new(@"^(?:(?:TG)?(\d{1,2})" + Sep + @")?([A-Z]{1,2})" + Sep + @"(\d{1,3})" + Sep + @"(\d)" + Sep + @"(\d)$", RegexOptions.IgnoreCase);
    private static readonly Regex ReVtNum = new(@"^(\d{1,3})" + Sep + @"(\d)" + Sep + @"(\d)$");

    /// <summary>
    /// 1.130 gõ vị trí nhanh (người dùng duyệt): "a0112" / "a.1.1.2" / "a 01 1 2" → "TG1.A.01.1.2" (kho lấy theo vị trí <paramref name="refVt"/>
    /// = dòng trên gần nhất), "0113" (chỉ số) → cùng kho + khu với dòng trên, "tg2a0112" / "2a0112" → kho TG2, "tg1.a.01.1.2" → viết hoa đúng dạng.
    /// Không hiểu / không có dòng trên để lấy kho → giữ nguyên (Kiểm tra kiểm kê vẫn báo vị trí lạ).
    /// </summary>
    /// <para>1.306 (người dùng: "gõ tắt, cập nhật TG1, TG2… theo sơ đồ kho"): gõ không có kho (vd "E.01.2.1", kể cả ở dòng đầu) → kho tra theo
    /// <paramref name="known"/> = mọi vị trí của Sơ đồ kho: kho của dòng trên có vị trí đó → giữ kho dòng trên; không thì đúng 1 kho có vị trí đó
    /// → kho đó; nhiều kho cùng có (vd TG1 và TG2 đều có E.01.2.1) mà không có dòng trên → giữ nguyên (không đoán). Gõ có số kho → theo số đã gõ.</para>
    public static string NormVt(string? text, string? refVt, IReadOnlySet<string>? known = null)
    {
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return raw;
        if (SoDoCore.Parse(raw) is { } full) return full.Code;
        var rf = SoDoCore.Parse(refVt);
        string? kho = rf?.Kho, khu = rf?.Khu; int d, t, k;
        var m = ReVtFull.Match(raw); var khoGo = false;
        if (m.Success)
        {
            if (khoGo = m.Groups[1].Success) kho = "TG" + int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            khu = m.Groups[2].Value.ToUpperInvariant();
            (d, t, k) = (int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value));
        }
        else if ((m = ReVtNum.Match(raw)).Success && khu is not null)
            (d, t, k) = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        else return raw;
        if (!khoGo) kho = KhoTheoSoDo(kho, khu!, d, t, k, known) ?? kho;
        if (kho is null) return raw;
        return SoDoCore.Parse(SoDoCore.CodeOf(kho, khu!, d, t, k))?.Code ?? raw;
    }

    /// <summary>1.306: kho của vị trí gõ tắt theo Sơ đồ kho (null = không xác định được bằng sơ đồ).</summary>
    private static string? KhoTheoSoDo(string? refKho, string khu, int d, int t, int k, IReadOnlySet<string>? known)
    {
        if (known is null || known.Count == 0) return null;
        if (refKho is not null && known.Contains(SoDoCore.CodeOf(refKho, khu, d, t, k))) return refKho;
        var suffix = SoDoCore.CodeOf("", khu, d, t, k);   // ".E.01.2.1"
        string? found = null;
        foreach (var c in known)
        {
            if (c.Length <= suffix.Length || !c.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var kho = c[..^suffix.Length];
            if (found is null) found = kho;
            else if (found != kho) return null;   // nhiều kho cùng có vị trí này → không đoán
        }
        return found;
    }

    private static readonly Regex ReCalc = new(@"^[\d\s.,+\-*/xX×()]+$");
    /// <summary>
    /// 1.130 ô số tính được (người dùng duyệt): "10+5" → 15, "3x12" / "3*12" → 36, "1,500-20" → 1480 (dấu phẩy = ngăn nghìn như toàn app).
    /// Chỉ khi có phép tính giữa 2 số; không phải phép tính / lỗi → null (giữ nguyên chữ người dùng gõ).
    /// </summary>
    public static string? Calc(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.Length < 3 || !ReCalc.IsMatch(s) || !Regex.IsMatch(s, @"[\d)]\s*[+\-*/xX×]\s*[\d(]")) return null;
        var expr = Regex.Replace(s.Replace(",", ""), "[xX×]", "*");
        var v = CongThuc.Eval("=" + expr, NoRow.Instance);
        return CongThuc.IsError(v) || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? null : v;
    }
    /// <summary>1.130: ô người dùng gõ (cột số: mọi phép; cột chữ: chỉ + / * hoặc "=" đầu — "10/12", "1-2" ở cột chữ thường là ngày / khoảng, giữ nguyên).</summary>
    public static string? CalcCell(string? text, bool numberCol)
    {
        var s = (text ?? "").Trim();
        if (s.StartsWith('=') && s.Length > 1 && ReCalc.IsMatch(s[1..]))
        {
            var e = s[1..].Trim();
            if (Calc(e) is { } r) return r;
            return EntryService.TryNumber(e, out var d) && double.IsFinite(d) ? CongThuc.Num(d) : null;   // "=15" → 15
        }
        if (numberCol) return Calc(s);
        return s.IndexOfAny(new[] { '+', '*' }) >= 0 ? Calc(s) : null;
    }
    private static bool CalcAllowed(IReadOnlyList<GridColumn> cols, int c, int code, int vt, int lo)
    {
        var col = cols[c];
        if (c == code || c == vt || c == lo || col.Type == "date" || col.Formula.Length > 0) return false;
        if (col.Auto.Length > 0 || ImplicitAuto(col).Length > 0) return false;
        return true;
    }

    private sealed class NoRow : CongThuc.IRow { public static readonly NoRow Instance = new(); public string? ByName(string h) => null; public string? ByIndex(int c) => null; }

    /// <summary>1.115: cột Lô (Lô / Số lô / Lô batch).</summary>
    public static int LoCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() is "lo" or "so lo" or "lo batch" or "lo hang") return i;
        return -1;
    }

    /// <summary>
    /// 1.116: chuẩn hóa ngày trong ô Lô: "22.05 L16" → "22.05.2026 L16" (không gõ năm = năm hiện tại; ngày đó còn ở tương lai thì năm trước —
    /// nguyên liệu không thể có ngày tương lai), "22.05.25" → "22.05.2025", "2/5/25" → "02.05.2025". Không có ngày / ngày sai → giữ nguyên.
    /// </summary>
    public static string NormLo(string? text, DateTime today)
    {
        var s = text ?? "";
        var m = System.Text.RegularExpressions.Regex.Match(s, @"(?<!\d)(\d{1,2})\s*[./\-]\s*(\d{1,2})(?:\s*[./\-]\s*(\d{4}|\d{2}))?(?!\d)");
        if (!m.Success) return s;
        int d = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value);
        if (mo < 1 || mo > 12 || d < 1 || d > 31) return s;
        int y;
        if (m.Groups[3].Success) { y = int.Parse(m.Groups[3].Value); if (y < 100) y += 2000; }
        else { y = today.Year; if (new DateTime(y, mo, Math.Min(d, DateTime.DaysInMonth(y, mo))) > today.Date) y--; }
        if (d > DateTime.DaysInMonth(y, mo)) return s;
        return s[..m.Index] + $"{d:00}.{mo:00}.{y}" + s[(m.Index + m.Length)..];
    }

    /// <summary>1.317: gõ tắt ngày trong ô ngày: "3.12" / "3/12" / "3-12" → "03/12/2026" (năm hiện tại), "3.12.26" → "03/12/2026". Không phải ngày → giữ nguyên.</summary>
    public static string NormNgay(string? text, DateTime today)
    {
        var s = (text ?? "").Trim();
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^(\d{1,2})\s*[./\-]\s*(\d{1,2})(?:\s*[./\-]\s*(\d{4}|\d{2}))?$");
        if (!m.Success) return text ?? "";
        int d = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value);
        var y = today.Year;
        if (m.Groups[3].Success) { y = int.Parse(m.Groups[3].Value); if (y < 100) y += 2000; }
        if (mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) return text ?? "";
        return $"{d:00}/{mo:00}/{y}";
    }

    /// <summary>Cột ngày: kiểu «date» hoặc tiêu đề bắt đầu bằng «Ngày».</summary>
    public static bool IsDateCol(GridColumn c) => c.Type == "date" || GridFilter.Fold(c.Header).Trim().StartsWith("ngay");

    /// <summary>1.379: tổng «Số lượng» (số kiện đã đếm) và «Tổng Net(kg)» của một trang — đúng như dòng Tổng khi mở trang; null = trang không có cột đó.
    /// Danh sách trang (Nhập kiểm kê) hiện 2 số này cho từng trang.</summary>
    public static (double? Kien, double? Net) PageTotals(IReadOnlyList<GridColumn> cols, IEnumerable<IReadOnlyList<string>> rows)
    {
        string F(int i) => GridFilter.Fold(cols[i].Header).Replace(" ", "").Trim();
        int ck = -1, cn = -1;
        for (var i = 0; i < cols.Count; i++)
        {
            var h = F(i);
            if (ck < 0 && h == "soluong") ck = i;
            if (cn < 0 && (h.StartsWith("tongnet") || h.StartsWith("net")) && !h.Contains("conlai")) cn = i;
        }
        if (ck < 0 && cn < 0) return (null, null);
        double k = 0, n = 0;
        foreach (var r in rows)
        {
            if (ck >= 0 && ck < r.Count && GridFilter.TryNumber(r[ck] ?? "", out var a)) k += a;
            if (cn >= 0 && cn < r.Count && GridFilter.TryNumber(r[cn] ?? "", out var b)) n += b;
        }
        return (ck >= 0 ? k : null, cn >= 0 ? Math.Round(n, 4) : null);
    }

    /// <summary>Cột số lượng xuất (Số lượng xuất / SL xuất / Số kiện xuất).</summary>
    public static int XuatQtyCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++)
            if (GridFilter.Fold(cols[i].Header).Trim() is "so luong xuat" or "sl xuat" or "so kien xuat" or "so thung xuat") return i;
        return -1;
    }

    /// <summary>Hai ô bằng nhau (chữ giống, hoặc cùng số: "10.80" = "10.8").</summary>
    private static bool SameVal(string a, string b)
    {
        a = a.Trim(); b = b.Trim();
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        return GridFilter.TryNumber(a, out var x) && GridFilter.TryNumber(b, out var y) && Math.Abs(x - y) < 1e-9;
    }

    private static string Field(Info? i, string kind) => i is null ? "" : kind switch { Ten => i.Ten, Size => i.Size, Tl => i.Tl, _ => "" };

    /// <summary>Ô "tự động" (không tính là phần người dùng nhập khi xét dòng trống).</summary>
    private static bool Derived(GridColumn c) => c.Auto.Length > 0 || c.Formula.Length > 0;

    public static string TodayText(DateTime today) => today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Các ô cần ghi thêm sau một lần sửa. <paramref name="get"/> đọc giá trị HIỆN TẠI (đã áp phần vừa sửa);
    /// <paramref name="lookup"/> tra mã hàng (null = chưa nạp / không có).
    /// </summary>
    public static List<(int r, int c, string v)> Derive(IReadOnlyList<GridColumn> cols, Func<int, int, string> get,
        IEnumerable<(int r, int c, string before, string after)> changed, Func<string, Info?> lookup, DateTime today,
        Func<string, string?>? loLookup = null, IReadOnlySet<string>? vtKnown = null)
    {
        var res = new List<(int r, int c, string v)>();
        var byRow = changed.Where(x => x.c < cols.Count).GroupBy(x => x.r);
        var code = CodeCol(cols);
        var hasFx = cols.Any(c => c.Formula.Length > 0);
        var hasToday = cols.Any(c => c.Auto == Today);
        var hasXuatDay = cols.Any(c => c.Auto == NgayXuat);
        var loCol = cols.Any(c => c.Auto == Dt) ? LoCol(cols) : -1;
        var loAny = LoCol(cols);
        var vtCol = VtCol(cols);
        foreach (var g in byRow)
        {
            var r = g.Key;
            var cur = new Dictionary<int, string>();
            string Get(int c) => cur.TryGetValue(c, out var v) ? v : get(r, c);
            void Set(int c, string v) { if (Get(c) != v) { cur[c] = v; } }
            var userChanged = g.Select(x => x.c).ToHashSet();
            var before = g.ToDictionary(x => x.c, x => x.before);

            // 1. dòng không còn phần nhập tay → xóa ô tự động
            var userEmpty = Enumerable.Range(0, cols.Count).Where(c => !Derived(cols[c]) || (userChanged.Contains(c) && IsDtCol(cols[c]))).All(c => Get(c).Trim().Length == 0);
            if (userEmpty)
            {
                for (var c = 0; c < cols.Count; c++) if (Derived(cols[c]) && !userChanged.Contains(c)) Set(c, "");
                foreach (var (c, v) in cur) res.Add((r, c, v));
                continue;
            }

            // 2. đổi mã hàng → tự điền theo mã
            if (code >= 0 && before.TryGetValue(code, out var oldCode))
            {
                var newCode = Get(code).Trim();
                Info? ni = newCode.Length > 0 ? lookup(newCode) : null, oi = oldCode.Trim().Length > 0 ? lookup(oldCode.Trim()) : null;
                for (var c = 0; c < cols.Count; c++)
                {
                    if (c == code || userChanged.Contains(c)) continue;          // ô người dùng vừa dán cùng lúc → giữ
                    var explicitKind = cols[c].Auto is Ten or Size or Tl ? cols[c].Auto : "";
                    var kind = explicitKind.Length > 0 ? explicitKind : ImplicitAuto(cols[c]);
                    if (kind.Length == 0) continue;
                    string nv = Field(ni, kind), ov = Field(oi, kind), now = Get(c).Trim();
                    var wasAuto = now.Length == 0 || (ov.Length > 0 && SameVal(now, ov));
                    // 1.442: Trọng lượng — số người dùng đã sửa tay (khác giá trị tự điền của mã cũ) được GIỮ khi đổi / gõ lại mã;
                    // số sai bản cũ tự điền (kg của 1 gói, Info.TlCu) vẫn coi là tự điền để được thay.
                    if (kind == Tl && !wasAuto && (SameVal(now, oi?.TlCu ?? "") || SameVal(now, ni?.TlCu ?? ""))) wasAuto = true;
                    var overwrite = explicitKind.Length > 0 && kind != Tl;
                    if (nv.Length > 0) { if (overwrite || wasAuto) Set(c, nv); }
                    else if (now.Length > 0 && ov.Length > 0 && now == ov) Set(c, "");   // mã mới không tra được → bỏ giá trị của mã cũ
                }
            }

            // 1b. (1.130) gõ phép tính như Excel → kết quả: cột số mọi phép ("10+5" → 15, "3x12" → 36); cột chữ / trang trống "5+5+5", "4*3"
            //     hoặc có "=" đầu ("=10/2"); KHÔNG đụng Mã hàng / Vị trí / Lô / ngày / cột công thức / tự điền
            foreach (var c in userChanged)
                if (CalcAllowed(cols, c, code, vtCol, loAny) && CalcCell(Get(c), cols[c].Type == "number") is { } kq) Set(c, kq);

            // 1c. (1.130) vị trí: gõ tắt → đủ dạng ("a0112" → TG1.A.01.1.2, kho / khu theo dòng trên); dòng mới để trống vị trí → lấy vị trí dòng trên
            if (vtCol >= 0)
            {
                string? Above() { for (var rr = r - 1; rr >= 0 && rr >= r - 300; rr--) { var v = get(rr, vtCol).Trim(); if (v.Length > 0) return v; } return null; }
                if (userChanged.Contains(vtCol))
                {
                    var raw = Get(vtCol); var norm = NormVt(raw, Above(), vtKnown);
                    if (norm != raw.Trim()) Set(vtCol, norm);
                }
                else if (Get(vtCol).Trim().Length == 0 && userChanged.Any(c => !Derived(cols[c]))
                         && Enumerable.Range(0, cols.Count).Where(c => !Derived(cols[c])).All(c => (before.TryGetValue(c, out var b) ? b : Get(c)).Trim().Length == 0)
                         && Above() is { } up && SoDoCore.Parse(up) is not null)
                    Set(vtCol, up);
            }

            // 2a. (1.116) gõ lô → chuẩn hóa ngày (22.05 → 22.05.2026, 22.05.25 → 22.05.2025)
            if (loAny >= 0 && userChanged.Contains(loAny))
            {
                var raw = Get(loAny); var norm = NormLo(raw, today);
                if (norm != raw) Set(loAny, norm);
            }

            // 2a'. (1.317) gõ tắt ngày ở mọi cột ngày
            foreach (var dc in userChanged) if (dc < cols.Count && IsDateCol(cols[dc]) && cols[dc].Formula.Length == 0)
            {
                var raw = Get(dc); var norm = NormNgay(raw, today);
                if (norm != raw) Set(dc, norm);
            }

            // 2b. (1.115) đổi lô → Đặc tính = kết quả kháng sinh của lô (như phiếu xuất nội địa); lô không tra được → bỏ giá trị của lô cũ
            if (loCol >= 0 && loLookup is not null && before.TryGetValue(loCol, out var oldLo))
            {
                var newLo = Get(loCol).Trim();
                string nv = newLo.Length > 0 ? loLookup(newLo) ?? "" : "", ov = oldLo.Trim().Length > 0 ? loLookup(oldLo.Trim()) ?? "" : "";
                for (var c = 0; c < cols.Count; c++)
                {
                    if (cols[c].Auto != Dt || userChanged.Contains(c)) continue;
                    var now = Get(c).Trim();
                    if (nv.Length > 0) Set(c, nv);
                    else if (now.Length > 0 && (now == ov || newLo.Length == 0)) Set(c, "");
                }
            }

            // 2c. (1.289) gõ SỐ đặc tính 1–83 vào cột Đặc tính → tự điền ký hiệu theo bảng quy định 83 trường hợp (77 → «77.N-AS-H…»)
            foreach (var uc in userChanged)
            {
                if (uc >= cols.Count || !IsDtCol(cols[uc])) continue;
                var raw = Get(uc).Trim();
                if (raw.Length is 0 or > 3 || !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var stt)) continue;
                if (KhoLanh.Core.PhieuKho.CargoCore.KsRule(stt) is { } ks) { var lb = KhoLanh.Core.PhieuKho.CargoCore.KsLabel(ks); if (lb.Length > 0 && lb != raw) Set(uc, lb); }
            }

            // 3. ngày tạo dòng: dòng trước đó trống hoàn toàn (phần nhập tay)
            if (hasToday)
            {
                var wasEmpty = Enumerable.Range(0, cols.Count).Where(c => !Derived(cols[c]))
                    .All(c => (before.TryGetValue(c, out var b) ? b : Get(c)).Trim().Length == 0);
                if (wasEmpty)
                    for (var c = 0; c < cols.Count; c++)
                        if (cols[c].Auto == Today && !userChanged.Contains(c) && Get(c).Trim().Length == 0) Set(c, TodayText(today));
            }

            // 3b. (1.71) ngày xuất: vừa gõ số lượng xuất (ô trước đó trống) mà ô ngày xuất còn trống → hôm nay
            if (hasXuatDay)
            {
                var xs = XuatQtyCol(cols);
                if (xs >= 0 && userChanged.Contains(xs) && Get(xs).Trim().Length > 0 && (before.TryGetValue(xs, out var bx) ? bx : "").Trim().Length == 0)
                    for (var c = 0; c < cols.Count; c++)
                        if (cols[c].Auto == NgayXuat && !userChanged.Contains(c) && Get(c).Trim().Length == 0) Set(c, TodayText(today));
            }

            // 4. công thức
            if (hasFx) foreach (var (c, v) in Formulas(cols, Get)) if (!userChanged.Contains(c) || cols[c].Formula.Length > 0) Set(c, v);

            foreach (var (c, v) in cur) res.Add((r, c, v));
        }
        return res;
    }

    /// <summary>
    /// 1.442: sửa Trọng lượng SAI các bản trước tự điền cho mã chưa có tồn (kg của 1 gói, vd 1.8 thay vì 10.8 = 1.8 kg × 6 gói/thùng):
    /// ô Trọng lượng (cột tự điền theo mã) đang đúng <see cref="Info.TlCu"/> của mã → thay bằng Trọng lượng đúng + tính lại công thức dòng đó.
    /// Ô người dùng gõ số khác giữ nguyên. Trả các ô cần ghi.
    /// </summary>
    public static List<(int r, int c, string v)> SuaTlCu(IReadOnlyList<GridColumn> cols, Func<int, int, string> get, int rowCount, Func<string, Info?> lookup)
    {
        var res = new List<(int, int, string)>();
        var code = CodeCol(cols);
        if (code < 0) return res;
        var tls = Enumerable.Range(0, cols.Count).Where(c => (cols[c].Auto == Tl) || ImplicitAuto(cols[c]) == Tl).ToList();
        if (tls.Count == 0) return res;
        var hasFx = cols.Any(c => c.Formula.Length > 0);
        for (var r = 0; r < rowCount; r++)
        {
            var ma = get(r, code).Trim();
            if (ma.Length == 0 || lookup(ma) is not { } i || i.TlCu.Length == 0 || i.Tl.Length == 0 || SameVal(i.Tl, i.TlCu)) continue;
            var cur = new Dictionary<int, string>();
            foreach (var c in tls) if (SameVal(get(r, c), i.TlCu)) cur[c] = i.Tl;
            if (cur.Count == 0) continue;
            if (hasFx) foreach (var (c, v) in Formulas(cols, c => cur.TryGetValue(c, out var x) ? x : get(r, c))) if (get(r, c) != v) cur[c] = v;
            foreach (var (c, v) in cur) res.Add((r, c, v));
        }
        return res;
    }

    /// <summary>Tính các cột công thức của một dòng (2 lượt để công thức dùng cột công thức khác).</summary>
    public static List<(int c, string v)> Formulas(IReadOnlyList<GridColumn> cols, Func<int, string> get)
    {
        var vals = new Dictionary<int, string>();
        string Val(int c) => vals.TryGetValue(c, out var v) ? v : get(c);
        var row = new RowView(cols, Val);
        for (var pass = 0; pass < 2; pass++)
            for (var c = 0; c < cols.Count; c++)
                if (cols[c].Formula.Length > 0) vals[c] = CongThuc.Eval(cols[c].Formula, row);
        return vals.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>Tính lại mọi cột công thức của cả bảng (khi lưu / đổi công thức). Dòng không có phần nhập tay → ô công thức trống.</summary>
    public static List<(int r, int c, string v)> RecomputeAll(IReadOnlyList<GridColumn> cols, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var res = new List<(int, int, string)>();
        if (!cols.Any(c => c.Formula.Length > 0)) return res;
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            string G(int c) => c < row.Count ? row[c] ?? "" : "";
            var empty = Enumerable.Range(0, cols.Count).Where(c => !Derived(cols[c])).All(c => G(c).Trim().Length == 0);
            foreach (var (c, v) in empty ? cols.Select((x, i) => (i, x)).Where(t => t.x.Formula.Length > 0).Select(t => (t.i, "")).ToList() : Formulas(cols, G))
                if (G(c) != v) res.Add((r, c, v));
        }
        return res;
    }

    private sealed class RowView : CongThuc.IRow
    {
        private readonly IReadOnlyList<GridColumn> _cols; private readonly Func<int, string> _get;
        public RowView(IReadOnlyList<GridColumn> cols, Func<int, string> get) { _cols = cols; _get = get; }
        public string? ByIndex(int col) => col >= 0 && col < _cols.Count ? _get(col) : null;
        public string? ByName(string header)
        {
            var f = GridFilter.Fold(header).Trim();
            for (var i = 0; i < _cols.Count; i++) if (GridFilter.Fold(_cols[i].Header).Trim() == f) return _get(i);
            var k = Squash(header);
            for (var i = 0; i < _cols.Count; i++) if (Squash(_cols[i].Header) == k) return _get(i);
            return null;
        }
        private static string Squash(string s) => new(GridFilter.Fold(s).Where(char.IsLetterOrDigit).ToArray());
    }
}
