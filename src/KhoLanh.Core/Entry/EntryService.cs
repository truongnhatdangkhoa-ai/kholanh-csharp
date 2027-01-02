using KhoLanh.Core.KiemKe;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Entry;

/// <summary>
/// Module NHẬP LIỆU dùng chung: mỗi "trang" là một bảng kiểu Excel (cột tự đặt hoặc theo mẫu).
/// Lưu vào database module "nhap-lieu" (đi qua ISheetSource nên tự đồng bộ LAN):
///  - sheet "DanhSach": mỗi dòng một trang (id, tên, cột, mẫu, ngày tạo / sửa, người sửa, đã xóa);
///  - sheet "T-&lt;id&gt;": dữ liệu của trang (mỗi dòng một object c0..cN);
///  - sheet "Mau": các mẫu do người dùng lưu.
/// Mỗi trang là một sheet riêng nên hai máy sửa hai trang khác nhau không đụng nhau.
/// </summary>
public sealed partial class EntryService
{
    public const string NhapLieuDb = "nhap-lieu", PermKey = "m6";
    private const string ListSheet = "DanhSach", TplSheet = "Mau";
    private readonly Func<ISheetSource> _src;
    private readonly Session _session;
    private readonly AuditService _audit;
    /// <summary>1.423: database của bộ trang này — "nhap-lieu" (Nhập liệu / Kiểm kê) hoặc database riêng của module khác dùng lại cùng lõi (Gia công: "gia-cong-nxt").</summary>
    public string Db { get; }
    /// <summary>1.436: khóa quyền và tên module (để lưu file Excel gốc đã nạp).</summary>
    public string Quyen => _perm;
    public string TenModule => _ten;
    private readonly string _perm, _ten;
    private readonly Template[] _builtIn;
    /// <summary>Mẫu có sẵn của bộ trang này (Nhập liệu: <see cref="BuiltIn"/>; Gia công: <see cref="GiaCongTpl"/>).</summary>
    public IReadOnlyList<Template> OwnBuiltIn => _builtIn;

    public EntryService(Func<ISheetSource> source, Session session, AuditService audit) : this(source, session, audit, NhapLieuDb, PermKey, "Nhập liệu", null) { }

    /// <summary>1.423: cùng lõi trang Nhập liệu nhưng lưu ở database <paramref name="db"/>, quyền <paramref name="perm"/>, tên module <paramref name="ten"/> (nhật ký / thông báo), mẫu có sẵn riêng.</summary>
    public EntryService(Func<ISheetSource> source, Session session, AuditService audit, string db, string perm, string ten, Template[]? builtIn)
    { _src = source; _session = session; _audit = audit; Db = db; _perm = perm; _ten = ten; _builtIn = builtIn ?? BuiltIn; }

    public record PageInfo(string Id, string Name, string Template, string CreatedAt, string UpdatedAt, string UpdatedBy, int Rows, bool Deleted, List<GridColumn> Columns)
    {
        /// <summary>1.250: người dùng xác nhận "Đã nhập xong" (tích xanh ở Danh sách trang) — ai / lúc nào; rỗng = chưa.</summary>
        public string DoneBy { get; init; } = "";
        public string DoneAt { get; init; } = "";
        public bool Done => DoneAt.Length > 0;
        /// <summary>1.448: thứ tự người dùng tự xếp (trường <c>thuTu</c>, dùng chung mọi máy); null = chưa xếp → theo tên tự nhiên (<see cref="TrangThuTu"/>).</summary>
        public double? Order { get; init; }
        /// <summary>1.461 (Ghi chú): người tạo trang và mức chia sẻ (<see cref="ShareAll"/> / <see cref="ShareXem"/> / <see cref="ShareRieng"/>); trang module khác để trống.</summary>
        public string Owner { get; init; } = "";
        public string Share { get; init; } = "";
        /// <summary>1.531 (người dùng 31/12): cột «Tồn» ở Kiểm kê › Danh sách trang — true = người dùng đã TẮT, trang không tính vào Tồn kiểm kê
        /// (PC + điện thoại). Mặc định mở. Chỗ khác (Số liệu tổng hợp, Đối chiếu, Chốt kỳ, Xuất kiểm kê, chống nhập trùng…) KHÔNG xét cờ này.</summary>
        public bool TonTat { get; init; }
    }
    /// <summary>Mẫu cột. <paramref name="Edited"/> = mẫu có sẵn đã được sửa (lưu đè trong sheet "Mau", "Về mặc định" để bỏ).</summary>
    public record Template(string Id, string Name, List<GridColumn> Columns, bool BuiltIn, bool Edited = false);

    /// <summary>Khóa lưu màu tô ô của một dòng ("c1:y,c3:r" — theo mã cột, xem <see cref="CellColors"/>).</summary>
    public const string ColorKey = "_bg";
    /// <summary>1.256: cột ẩn (rộng 0) của trang GỘP — mỗi dòng ghi mã trang gốc để «Tách trang» chia lại đúng.</summary>
    public const string GopKey = "_gop";
    public static bool IsMerged(PageInfo p) => p.Columns.Any(c => c.Key == GopKey);

    public static readonly Template[] BuiltIn =
    {
        new("trong", "Trống (cột A–J)", Enumerable.Range(0, 10).Select(i => new GridColumn("c" + i, GridModel.ColumnName(i), 110)).ToList(), true),
        // 1.62: mẫu kiểm kê mới — Size / Trọng lượng theo mã, Net = Số lượng × Trọng lượng, Ngày nhập = ngày tạo dòng (không tự đổi khi sửa)
        // 1.71: Net(kg) → Tổng Net(kg); thêm Số lượng xuất · Số lượng còn lại (= Số lượng − SL xuất, là số đối chiếu kiểm kê) ·
        //       Tổng Net(kg) còn lại (= SL còn lại × Trọng lượng) · Ngày xuất (tự điền khi gõ SL xuất)
        // 1.115: thêm Lô · Đặc tính (theo lô, kết quả kháng sinh) trước Ghi chú — khóa c12 / c13 để khóa các cột cũ không đổi
        new("kiem-ke", "Kiểm kê", KkLoDt(Cols(("Vị trí", "text", 110, "", ""), ("Mã hàng", "text", 190, "", ""), ("Size", "text", 90, EntryRules.Size, ""),
            ("Trọng lượng", "number", 100, EntryRules.Tl, ""), ("Số lượng", "number", 90, "", ""), ("Tổng Net(kg)", "number", 110, "", "=[Số lượng]*[Trọng lượng]"),
            ("Ghi chú", "text", 200, "", ""), ("Ngày nhập", "date", 100, EntryRules.Today, ""),
            (KkXuat, "number", 110, "", ""), (KkConLai, "number", 120, "", "=[Số lượng]-[Số lượng xuất]"),
            (KkNetConLai, "number", 140, "", "=[Số lượng còn lại]*[Trọng lượng]"), ("Ngày xuất", "date", 100, EntryRules.NgayXuat, ""))), true),
    };

    public const string KkXuat = "Số lượng xuất", KkConLai = "Số lượng còn lại", KkNetConLai = "Tổng Net(kg) còn lại";

    /// <summary>
    /// 1.478 (người dùng 23/12/2026): trong module Gia công cột hợp đồng tên «INV» (trang, bảng, file báo cáo). Số liệu của nó VẪN là cột
    /// «Hợp đồng» của file gốc phần mềm chính (Tồn kho An An / Tồn theo vị trí) — các bảng tồn đó không đổi tên.
    /// </summary>
    public const string GcInv = "INV";
    /// <summary>1.486 (người dùng 24/12/2026): cột Loại nhập của trang Gia công, sau Ngày nhập — lấy theo Tồn vị trí (số RO đầu Lô, <see cref="ViTri.NgayNhapRo"/>).
    /// Lưu hẳn trên trang vì hàng đưa đi gia công rồi sẽ không còn trong Tồn vị trí.</summary>
    public const string GcLoaiNhap = "Loại nhập";
    private static List<GridColumn> GcThemLoaiNhap(List<GridColumn> cols)
    {
        static string F(GridColumn c) => GridFilter.Fold(c.Header).Trim();
        if (cols.Count == 0 || cols.Any(c => F(c) == "loai nhap")) return cols;
        var next = cols.Select(c => c.Key.StartsWith("c") && int.TryParse(c.Key[1..], out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;
        var res = cols.ToList(); var i = res.FindIndex(c => F(c) == "ngay nhap");
        res.Insert(i < 0 ? res.Count : i + 1, new GridColumn("c" + next, GcLoaiNhap, 130, "text"));
        return res;
    }

    /// <summary>1.478: trang / mẫu Gia công tạo trước bản này → cột «Hợp đồng» đổi tên thành «INV» (khóa cột giữ nguyên nên dữ liệu không đổi).
    /// 1.486: thêm cột «Loại nhập» nếu chưa có.</summary>
    public static List<GridColumn> UpgradeGiaCong(List<GridColumn> cols) => GcThemLoaiNhap(GcDoiTenInv(cols));
    private static List<GridColumn> GcDoiTenInv(List<GridColumn> cols)
    {
        static string F(GridColumn c) => GridFilter.Fold(c.Header).Trim();
        if (cols.Any(c => F(c) == "inv") || !cols.Any(c => F(c) == "hop dong")) return cols;
        var first = cols.First(c => F(c) == "hop dong").Key;
        return RenameRefs(cols, cols.Select(c => c.Key != first ? c : new GridColumn(c.Key, GcInv, c.Width, c.Type) { Auto = c.Auto, Formula = c.Formula, ReadOnly = c.ReadOnly }).ToList());
    }

    /// <summary>
    /// 1.423: mẫu GIA CÔNG (người dùng duyệt 13/12/2026: Gia công có 3 tab Nhập · Xuất · Tồn theo cách của Kiểm kê) = các cột của mẫu Kiểm kê
    /// + «Loại» (Nguyên liệu / Thành phẩm), «LSX», «INV» (= Hợp đồng). Lưu ở database riêng của Gia công nên không lẫn vào số liệu kiểm kê.
    /// </summary>
    public static readonly Template GiaCongTpl = new("gia-cong", "Gia công", GcThemLoaiNhap(KkLoDt(Cols(("Loại", "text", 100, "", ""), ("Vị trí", "text", 110, "", ""), ("Mã hàng", "text", 190, "", ""),
        ("Size", "text", 90, EntryRules.Size, ""), ("Trọng lượng", "number", 100, EntryRules.Tl, ""), ("Số lượng", "number", 90, "", ""), ("Tổng Net(kg)", "number", 110, "", "=[Số lượng]*[Trọng lượng]"),
        ("LSX", "text", 100, "", ""), (GcInv, "text", 100, "", ""),
        ("Ghi chú", "text", 200, "", ""), ("Ngày nhập", "date", 100, EntryRules.Today, ""),
        (KkXuat, "number", 110, "", ""), (KkConLai, "number", 120, "", "=[Số lượng]-[Số lượng xuất]"),
        (KkNetConLai, "number", 140, "", "=[Số lượng còn lại]*[Trọng lượng]"), ("Ngày xuất", "date", 100, EntryRules.NgayXuat, "")))), true);

    /// <summary>1.71: trang / mẫu kiểm kê tạo trước bản này → đổi tên Net(kg) thành Tổng Net(kg) và thêm 4 cột mới (dữ liệu cũ giữ nguyên;
    /// cột công thức tính lại khi lưu). Chỉ áp khi trang có đủ Số lượng + Trọng lượng.</summary>
    public static List<GridColumn> UpgradeKiemKe(List<GridColumn> cols)
    {
        string F(GridColumn c) => GridFilter.Fold(c.Header).Replace(" ", "");
        if (!cols.Any(c => F(c) == "soluong") || !cols.Any(c => F(c) == "trongluong")) return cols;
        var res = cols.Select(c => F(c) is "net(kg)" or "netkg" or "net" && c.Formula.Replace(" ", "") == "=[Sốlượng]*[Trọnglượng]" ? new GridColumn(c.Key, "Tổng Net(kg)", c.Width, c.Type) { Auto = c.Auto, Formula = c.Formula, ReadOnly = c.ReadOnly } : c).ToList();
        var next = res.Select(c => c.Key.StartsWith("c") && int.TryParse(c.Key[1..], out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;
        void Add(string h, string type, double w, string auto, string fx)
        {
            if (res.Any(c => GridFilter.Fold(c.Header).Trim() == GridFilter.Fold(h).Trim())) return;
            res.Add(new GridColumn("c" + next++, h, w, type) { Auto = auto, Formula = fx });
        }
        Add(KkXuat, "number", 110, "", "");
        Add(KkConLai, "number", 120, "", "=[Số lượng]-[Số lượng xuất]");
        Add(KkNetConLai, "number", 140, "", "=[Số lượng còn lại]*[Trọng lượng]");
        Add("Ngày xuất", "date", 100, EntryRules.NgayXuat, "");
        return KkLoDt(res);
    }

    /// <summary>1.115: chèn Lô (nhập tay) + Đặc tính (tự điền theo lô) trước Ghi chú nếu chưa có (khóa cột mới = số tiếp theo).</summary>
    private static List<GridColumn> KkLoDt(List<GridColumn> cols)
    {
        string F(GridColumn c) => GridFilter.Fold(c.Header).Trim();
        var res = cols.ToList();
        var next = res.Select(c => c.Key.StartsWith("c") && int.TryParse(c.Key[1..], out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;
        int At() { var i = res.FindIndex(c => F(c) == "ghi chu"); return i < 0 ? res.Count : i; }
        if (!res.Any(c => F(c) is "lo" or "so lo" or "lo batch" or "lo hang")) res.Insert(At(), new GridColumn("c" + next++, "Lô", 110, "text"));
        if (!res.Any(c => F(c) == "dac tinh")) res.Insert(At(), new GridColumn("c" + next++, "Đặc tính", 130, "text") { Auto = EntryRules.Dt });
        return res;
    }

    /// <summary>
    /// 1.117: cột HỆ THỐNG của mẫu có sẵn = cột tự điền / công thức do app đặt sẵn (Size, Trọng lượng, Đặc tính, Tổng Net…) — ở tab Mẫu
    /// khóa cứng: chỉ đổi tên / độ rộng, không đổi kiểu / tự điền / công thức, không xóa (tránh xóa nhầm). Mẫu tự tạo / bản sao: không khóa.
    /// </summary>
    public static HashSet<string> SystemKeys(Template t)
    {
        var def = t.BuiltIn ? BuiltIn.Append(GiaCongTpl).FirstOrDefault(b => b.Id == t.Id) : null;
        if (def is null) return new();
        static bool Sys(GridColumn c) => c.Auto.Length > 0 || c.Formula.Length > 0;
        return t.Columns.Where(c => Sys(c) && def.Columns.Any(d => d.Key == c.Key && Sys(d))).Select(c => c.Key).ToHashSet();
    }

    /// <summary>1.117: bộ cột vừa sửa của mẫu có sẵn — cột hệ thống giữ kiểu / tự điền / công thức như trước (chỉ nhận tên, độ rộng mới);
    /// thiếu cột hệ thống → <paramref name="error"/>.</summary>
    public static List<GridColumn> KeepSystemCols(Template t, List<GridColumn> cols, out string? error)
    {
        error = null;
        var keys = SystemKeys(t);
        if (keys.Count == 0) return cols;
        var res = cols.Select(c => keys.Contains(c.Key) && t.Columns.FirstOrDefault(o => o.Key == c.Key) is { } o
            ? new GridColumn(c.Key, c.Header, c.Width, o.Type) { Auto = o.Auto, Formula = o.Formula, ReadOnly = o.ReadOnly } : c).ToList();
        var miss = t.Columns.Where(o => keys.Contains(o.Key) && !res.Any(c => c.Key == o.Key)).Select(o => o.Header).ToList();
        if (miss.Count > 0)
            error = $"Không xóa được cột hệ thống “{string.Join("”, “", miss)}” — cột tự điền / công thức có sẵn chỉ đổi tên được. Bấm Ctrl+Z hoặc chọn lại mẫu để lấy lại cột.";
        return res;
    }

    /// <summary>1.117: đổi tên cột → công thức đang gọi <c>[tên cũ]</c> tự đổi theo tên mới (khớp theo mã cột, không phân biệt hoa / dấu).</summary>
    public static List<GridColumn> RenameRefs(IReadOnlyList<GridColumn> before, List<GridColumn> after)
    {
        static string N(string h) => GridFilter.Fold(h).Trim();
        if (!after.Any(a => before.FirstOrDefault(b => b.Key == a.Key) is { } b && N(b.Header) != N(a.Header))) return after;
        string Fix(string fx) => System.Text.RegularExpressions.Regex.Replace(fx, @"\[([^\[\]]*)\]", m =>
        {
            var name = N(m.Groups[1].Value);
            if (after.Any(a => N(a.Header) == name) && !before.Any(b => N(b.Header) == name)) return m.Value;   // đã gọi tên mới
            var key = before.FirstOrDefault(b => N(b.Header) == name)?.Key;
            var now = key is null ? null : after.FirstOrDefault(a => a.Key == key);
            return now is null ? m.Value : "[" + now.Header.Trim() + "]";
        });
        return after.Select(c => c.Formula.Length == 0 ? c : new GridColumn(c.Key, c.Header, c.Width, c.Type) { Auto = c.Auto, Formula = Fix(c.Formula), ReadOnly = c.ReadOnly }).ToList();
    }

    private static List<GridColumn> Cols(params (string h, string t, double w, string auto, string fx)[] cols) =>
        cols.Select((c, i) => new GridColumn("c" + i, c.h, c.w, c.t) { Auto = c.auto, Formula = c.fx }).ToList();

    // ------------------------------------------------------------------ quyền

    private void Require(string level)
    {
        if (!_session.Can(_perm, level))
            throw new BusinessException(level == Perm.Edit ? $"Tài khoản không có quyền sửa {_ten}." : $"Tài khoản không có quyền xem {_ten}.");
    }

    public bool CanEdit => _session.Can(_perm, Perm.Edit);
    public bool CanExport => _session.Can(_perm, Perm.Export);

    // ------------------------------------------------------------------ danh sách trang

    private JsonArray ReadArr(string sheet) => JsonNode.Parse(_src().Read(Db, sheet)) as JsonArray ?? new JsonArray();

    private static string S(JsonNode? n) => n switch { null => "", JsonValue v when v.TryGetValue<string>(out var s) => s, _ => n.ToString() };

    private static List<GridColumn> ParseCols(string json)
    {
        try
        {
            return (JsonNode.Parse(json) as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .Select(o => new GridColumn(S(o["k"]), S(o["h"]), double.TryParse(S(o["w"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ? w : 110, S(o["t"]) is { Length: > 0 } t ? t : "text")
                    { Auto = S(o["a"]), Formula = S(o["f"]) })
                .ToList();
        }
        catch { return new(); }
    }

    private static string ColsJson(IEnumerable<GridColumn> cols) =>
        new JsonArray(cols.Select(c =>
        {
            var o = new JsonObject { ["k"] = c.Key, ["h"] = c.Header, ["w"] = Math.Round(c.Width), ["t"] = c.Type };
            if (c.Auto.Length > 0) o["a"] = c.Auto;          // 1.62: tự điền / công thức (trang cũ không có → cột nhập tay như trước)
            if (c.Formula.Length > 0) o["f"] = c.Formula;
            return (JsonNode)o;
        }).ToArray()).ToJsonString();

    private static PageInfo ToInfo(JsonObject o)
    {
        var cols = ParseCols(S(o["cot"]));
        if (S(o["mau"]) == "kiem-ke") cols = UpgradeKiemKe(cols);   // 1.71
        else if (S(o["mau"]) == "gia-cong") cols = UpgradeGiaCong(cols);   // 1.478
        return new(S(o["id"]), S(o["ten"]), S(o["mau"]), S(o["tao"]), S(o["sua"]), S(o["nguoi"]),
            int.TryParse(S(o["dong"]), out var n) ? n : 0, S(o["xoa"]) == "1", cols) { DoneAt = S(o["xong"]), DoneBy = S(o["xongBoi"]),
              Order = double.TryParse(S(o["thuTu"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var tt) ? tt : null,
              Owner = S(o["chu"]), Share = S(o["chiaSe"]), TonTat = S(o["tonTat"]) == "1" };
    }

    private static JsonObject ToRow(PageInfo p)
    {
        var o = BaseRow(p);
        if (p.Owner.Length > 0) o["chu"] = p.Owner;   // 1.461: chỉ trang Ghi chú có
        if (p.Share.Length > 0) o["chiaSe"] = p.Share;
        if (p.TonTat) o["tonTat"] = "1";   // 1.531: chỉ ghi khi tắt
        return o;
    }
    private static JsonObject BaseRow(PageInfo p) => new()
    {
        ["id"] = p.Id, ["ten"] = p.Name, ["mau"] = p.Template, ["tao"] = p.CreatedAt, ["sua"] = p.UpdatedAt, ["nguoi"] = p.UpdatedBy,
        ["dong"] = p.Rows, ["xoa"] = p.Deleted ? "1" : "", ["cot"] = ColsJson(p.Columns),
        ["xong"] = p.DoneAt, ["xongBoi"] = p.DoneBy,
        ["thuTu"] = p.Order is { } t ? t.ToString(CultureInfo.InvariantCulture) : "",
    };

    /// <summary>1.250: đánh dấu / bỏ đánh dấu "Đã nhập xong" cho các trang (ghi người + giờ; dùng chung mọi máy).</summary>
    public void SetDone(IEnumerable<string> ids, bool done)
    {
        Require(Perm.Edit);
        var set = ids.ToHashSet();
        if (set.Count == 0) return;
        var names = new List<string>();
        SaveList(l => l.Select(p =>
        {
            if (!set.Contains(p.Id)) return p;
            names.Add(p.Name);
            return done ? p with { DoneAt = Now, DoneBy = _session.Username } : p with { DoneAt = "", DoneBy = "" };
        }).ToList());
        _audit.Log(_session.Username, done ? _ten + ": đánh dấu đã nhập xong" : _ten + ": bỏ đánh dấu đã nhập", string.Join(", ", names));
    }

    /// <summary>1.531: mở / tắt trang vào Tồn kiểm kê (dùng chung mọi máy, không đổi giờ sửa trang). Gọi qua <see cref="KiemKe.KiemKeService.SetTon"/> để xét kỳ đã chốt.</summary>
    internal int SetTon(IEnumerable<string> ids, bool mo)
    {
        Require(Perm.Edit);
        var set = ids.ToHashSet(); var names = new List<string>();
        SaveList(l =>
        {
            names.Clear();
            return l.Select(p => { if (!set.Contains(p.Id) || p.TonTat == !mo) return p; names.Add(p.Name); return p with { TonTat = !mo }; }).ToList();
        });
        if (names.Count > 0) _audit.Log(_session.Username, _ten + (mo ? ": đưa trang vào Tồn kiểm kê" : ": bỏ trang khỏi Tồn kiểm kê"), string.Join(", ", names));
        return names.Count;
    }

    public List<PageInfo> Pages(bool deleted = false)
    {
        Require(Perm.View);
        var list = ReadArr(ListSheet).OfType<JsonObject>().Select(ToInfo).Where(p => p.Id.Length > 0 && p.Deleted == deleted && (!CoChu || CanSee(p)));
        // 1.448: trang đang dùng theo thứ tự tự xếp / tên tự nhiên; thùng rác vẫn mới sửa (mới xóa) lên đầu
        return deleted ? list.OrderByDescending(p => p.UpdatedAt, StringComparer.Ordinal).ToList() : TrangThuTu.Sort(list);
    }

    /// <summary>1.448: lưu thứ tự trang người dùng xếp (<paramref name="wanted"/> = mã trang đang thấy theo thứ tự muốn; trang khác giữ chỗ). Không đổi giờ sửa trang.</summary>
    public void SetOrder(IReadOnlyList<string> wanted)
    {
        Require(Perm.Edit);
        SaveList(l =>
        {
            var map = TrangThuTu.Reorder(TrangThuTu.Sort(l.Where(p => p.Id.Length > 0 && !p.Deleted)), wanted);
            return l.Select(p => map.TryGetValue(p.Id, out var o) ? p with { Order = o } : p).ToList();
        });
        _audit.Log(_session.Username, _ten + ": đổi thứ tự trang", string.Join(", ", wanted.Take(3)) + (wanted.Count > 3 ? "…" : ""));
    }

    /// <summary>1.448: bỏ thứ tự tự xếp → mọi trang về thứ tự theo tên tự nhiên.</summary>
    public void ResetOrder()
    {
        Require(Perm.Edit);
        SaveList(l => l.Select(p => p.Order is null ? p : p with { Order = null }).ToList());
        _audit.Log(_session.Username, _ten + ": xếp lại thứ tự trang theo tên", "");
    }

    /// <summary>Đọc danh sách trang / dữ liệu trang không xét quyền Nhập liệu — cho module khác (Đối chiếu kiểm kê) chỉ ĐỌC số liệu.</summary>
    internal List<PageInfo> PagesForRead() => TrangThuTu.Sort(ReadArr(ListSheet).OfType<JsonObject>().Select(ToInfo).Where(p => p.Id.Length > 0 && !p.Deleted));
    internal List<string[]> LoadForRead(PageInfo p)
    {
        var keys = p.Columns.Select(c => c.Key).ToList();
        return ReadArr(DataSheet(p.Id)).OfType<JsonObject>().Select(o => keys.Select(k => S(o[k])).ToArray()).ToList();
    }

    private void SaveList(Func<List<PageInfo>, List<PageInfo>> change)
    {
        // Danh sách trang dùng chung mọi máy: máy khác vừa đổi → đọc lại rồi áp lại thay đổi của mình (tối đa 3 lần).
        for (var attempt = 0; ; attempt++)
        {
            var list = change(ReadArr(ListSheet).OfType<JsonObject>().Select(ToInfo).ToList());
            try
            {
                _src().Write(Db, new Dictionary<string, JsonArray?> { [ListSheet] = new JsonArray(list.Select(p => (JsonNode)ToRow(p)).ToArray()) });
                return;
            }
            catch (SheetConflictException) when (attempt < 2) { }
        }
    }

    private static string Now => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    private static string DataSheet(string id) => "T-" + id;

    private static readonly object IdLock = new(); private static long _lastId;
    /// <summary>1.258: mã trang = giờ (giây) + 3 số ngẫu nhiên, TĂNG DẦN trong 1 máy — trước chỉ ngẫu nhiên nên tạo nhiều trang trong cùng 1 giây (gộp / tách trang) có thể trùng mã → ghi đè trang khác.</summary>
    private static string NewPageId()
    {
        lock (IdLock)
        {
            var v = long.Parse(DateTime.Now.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture) + Random.Shared.Next(100, 999), CultureInfo.InvariantCulture);
            if (v <= _lastId) v = _lastId + 1;
            _lastId = v; return v.ToString(CultureInfo.InvariantCulture);
        }
    }
    public PageInfo Create(string name, Template tpl)
    {
        Require(Perm.Edit);
        name = string.IsNullOrWhiteSpace(name) ? tpl.Name + " " + DateTime.Now.ToString("dd/MM/yyyy") : name.Trim();
        var id = NewPageId();
        var p = new PageInfo(id, name, tpl.Id, Now, Now, _session.Username, 0, false, tpl.Columns.Select(Clone).ToList()) { Owner = CoChu ? _session.Username : "" };
        SaveList(l => { l.Add(p); return l; });
        _src().Write(Db, new Dictionary<string, JsonArray?> { [DataSheet(id)] = new JsonArray() });
        _audit.Log(_session.Username, _ten + ": tạo trang", name);
        return p;
    }

    private static GridColumn Clone(GridColumn c) => c.Clone();

    public void Rename(string id, string name)
    {
        Require(Perm.Edit);
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("Tên trang không được để trống.");
        CheckPage(id, CanEditPage, "đổi tên");
        SaveList(l => l.Select(p => p.Id == id ? p with { Name = name.Trim(), UpdatedAt = Now, UpdatedBy = _session.Username } : p).ToList());
    }

    /// <summary>Đưa vào thùng rác (khôi phục được) hoặc xóa hẳn nếu đã ở thùng rác.</summary>
    public void Delete(string id, bool forever = false)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".xoa");
        CheckPage(id, forever ? CanPurgePage : CanDeletePage, "xóa");
        string name = "";
        SaveList(l =>
        {
            name = TenNhatKy(l.FirstOrDefault(p => p.Id == id));
            return forever ? l.Where(p => p.Id != id).ToList() : l.Select(p => p.Id == id ? p with { Deleted = true, UpdatedAt = Now } : p).ToList();
        });
        if (forever) _src().Write(Db, new Dictionary<string, JsonArray?> { [DataSheet(id)] = null });
        _audit.Log(_session.Username, forever ? _ten + ": xóa hẳn trang" : _ten + ": xóa trang", name);
    }

    public void Restore(string id)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".xoa");
        CheckPage(id, CanDeletePage, "khôi phục");
        SaveList(l => l.Select(p => p.Id == id ? p with { Deleted = false, UpdatedAt = Now } : p).ToList());
    }

    // ------------------------------------------------------------------ dữ liệu trang

    public List<string[]> Load(PageInfo p)
    {
        Require(Perm.View);
        CheckPage(p.Id, CanSee, "xem");
        var keys = p.Columns.Select(c => c.Key).ToList();
        return Fill(p, ReadArr(DataSheet(p.Id)).OfType<JsonObject>().Select(o => keys.Select(k => S(o[k])).ToArray()).ToList());
    }

    /// <summary>1.71: trang kiểm kê cũ vừa được thêm cột công thức (Số lượng còn lại…) → tính sẵn khi mở, không phải đợi lưu lại.</summary>
    private static List<string[]> Fill(PageInfo p, List<string[]> rows)
    {
        // 1.522: tên hàng các bản trước tự điền bằng « • » → viết lại như file gốc
        for (var i = 0; i < p.Columns.Count; i++)
            if (p.Columns[i] is var col && (col.Auto == EntryRules.Ten || GridFilter.Fold(col.Header).Trim() == "ten hang"))
                foreach (var r in rows) if (i < r.Length) r[i] = TongHop.TenHang.Phay(r[i]);
        if (p.Template is not ("kiem-ke" or "gia-cong") || rows.Count == 0) return rows;
        foreach (var (r, c, v) in EntryRules.RecomputeAll(p.Columns, rows)) if (c < rows[r].Length) rows[r][c] = v;
        return rows;
    }

    /// <summary>Như <see cref="Load"/> nhưng mỗi dòng thêm 1 phần tử cuối = màu tô ô của dòng (<see cref="ColorKey"/>).</summary>
    public List<string[]> LoadWithColors(PageInfo p)
    {
        Require(Perm.View);
        CheckPage(p.Id, CanSee, "xem");
        var keys = p.Columns.Select(c => c.Key).Append(ColorKey).ToList();
        return Fill(p, ReadArr(DataSheet(p.Id)).OfType<JsonObject>().Select(o => keys.Select(k => S(o[k])).ToArray()).ToList());
    }

    /// <summary>
    /// Lưu dữ liệu + cột của trang (bỏ dòng trống ở cuối; cột công thức được tính lại). Dòng dài hơn số cột 1 phần tử → phần tử cuối là màu ô.
    /// Trang đã bị máy khác sửa → SheetConflictException.
    /// </summary>
    public PageInfo Save(PageInfo p, IReadOnlyList<GridColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Require(Perm.Edit);
        CheckPage(p.Id, CanEditPage, "sửa");
        using var _perf = KhoLanh.Core.TroLy.Perf.Measure(CoChu ? "Lưu trang Ghi chú" : "Lưu trang Nhập liệu", CoChu ? "" : p.Name); _perf.Rows = rows.Count;
        var fx = EntryRules.RecomputeAll(columns, rows);
        if (fx.Count > 0)
        {
            var copy = rows.Select(r => r.ToArray()).ToList();
            foreach (var (r, c, v) in fx) if (c < copy[r].Length) copy[r][c] = v;
            rows = copy;
        }
        var n = rows.Count;
        // 1.472: dòng đã xóa hết nội dung chỉ còn số RO lưu ngầm = dòng trống
        bool Trong(IReadOnlyList<string> r) => r.Take(columns.Count).All(string.IsNullOrWhiteSpace) && (r.Count <= columns.Count || CellColors.SetRo(r[columns.Count], "", "").Length == 0);
        while (n > 0 && Trong(rows[n - 1])) n--;
        var arr = new JsonArray();
        for (var r = 0; r < n; r++)
        {
            var o = new JsonObject();
            for (var c = 0; c < columns.Count; c++)
            {
                var v = c < rows[r].Count ? rows[r][c] : "";
                if (v.Length > 0) o[columns[c].Key] = v;
            }
            if (rows[r].Count > columns.Count && CellColors.Clean(rows[r][columns.Count], columns) is { Length: > 0 } bg)
            {
                if (rows[r].Take(columns.Count).All(string.IsNullOrWhiteSpace)) bg = CellColors.SetRo(bg, "", "");
                if (bg.Length > 0) o[ColorKey] = bg;
            }
            arr.Add(o);
        }
        _src().Write(Db, new Dictionary<string, JsonArray?> { [DataSheet(p.Id)] = arr });
        var updated = p with { Columns = columns.Select(Clone).ToList(), Rows = n, UpdatedAt = Now, UpdatedBy = _session.Username };
        PageInfo? stored = null;
        SaveList(l => l.Select(x => x.Id == p.Id ? (stored = updated with { Name = x.Name, DoneAt = x.DoneAt, DoneBy = x.DoneBy, Order = x.Order, Owner = x.Owner, Share = x.Share, TonTat = x.TonTat }) : x).ToList());   // 1.250: giữ «đã nhập» theo bản trong danh sách
        return stored ?? updated;
    }

    // ------------------------------------------------------------------ mẫu

    public List<Template> Templates()
    {
        var rows = ReadArr(TplSheet).OfType<JsonObject>()
            .Select(o => new Template(S(o["id"]), S(o["ten"]), ParseCols(S(o["cot"])), false))
            .Where(t => t.Id.Length > 0 && t.Columns.Count > 0).ToList();
        var over = rows.Where(t => _builtIn.Any(b => b.Id == t.Id)).ToDictionary(t => t.Id);
        var builtIn = _builtIn.Select(b => over.TryGetValue(b.Id, out var o) ? o with { BuiltIn = true, Edited = true, Columns = b.Id == "kiem-ke" ? UpgradeKiemKe(o.Columns) : b.Id == "gia-cong" ? UpgradeGiaCong(o.Columns) : o.Columns } : b);
        return builtIn.Concat(rows.Where(t => !over.ContainsKey(t.Id)).OrderBy(t => t.Name, StringComparer.CurrentCulture)).ToList();
    }

    /// <summary>
    /// Lưu mẫu. Có <paramref name="id"/> → sửa đúng mẫu đó (mẫu có sẵn thì lưu bản sửa đè lên, "Về mặc định" để bỏ);
    /// không có → mẫu trùng tên thì thay, còn lại thêm mẫu mới.
    /// </summary>
    public Template SaveTemplate(string name, IEnumerable<GridColumn> columns, string? id = null)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".mau");
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("Đặt tên cho mẫu.");
        var cols = columns.Select(Clone).ToList();
        if (cols.Count == 0) throw new BusinessException("Mẫu phải có ít nhất một cột.");
        var dup = cols.GroupBy(c => c.Header.Trim(), StringComparer.CurrentCultureIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new BusinessException($"Mẫu có 2 cột trùng tên “{dup.Key}”.");
        foreach (var c in cols.Where(c => c.Formula.Length > 0))
            if (CongThuc.Check(c.Formula) is { } err) throw new BusinessException($"Cột “{c.Header}”: {err}");
        var arr = ReadArr(TplSheet);
        var nm = name.Trim();
        bool Same(JsonObject o) => S(o["ten"]).Equals(nm, StringComparison.CurrentCultureIgnoreCase);
        var builtIn = id is not null ? _builtIn.FirstOrDefault(b => b.Id == id) : _builtIn.FirstOrDefault(b => b.Name.Equals(nm, StringComparison.CurrentCultureIgnoreCase));
        var existing = builtIn is not null ? arr.OfType<JsonObject>().FirstOrDefault(o => S(o["id"]) == builtIn.Id)
            : id is not null ? arr.OfType<JsonObject>().FirstOrDefault(o => S(o["id"]) == id)
            : arr.OfType<JsonObject>().FirstOrDefault(Same);
        if (id is not null && builtIn is null && arr.OfType<JsonObject>().Any(o => Same(o) && S(o["id"]) != id))
            throw new BusinessException($"Đã có mẫu khác tên “{nm}”.");
        var newId = builtIn?.Id ?? (existing is not null ? S(existing["id"]) : "u" + DateTime.Now.ToString("yyMMddHHmmss") + Random.Shared.Next(10, 99));
        if (existing is not null) arr.Remove(existing);
        arr.Add(new JsonObject { ["id"] = newId, ["ten"] = name.Trim(), ["cot"] = ColsJson(cols) });
        _src().Write(Db, new Dictionary<string, JsonArray?> { [TplSheet] = arr });
        _audit.Log(_session.Username, _ten + ": lưu mẫu", name.Trim());
        return new Template(newId, name.Trim(), cols, builtIn is not null, builtIn is not null);
    }

    /// <summary>Xóa mẫu tự làm; với mẫu có sẵn đã sửa → trở về mặc định.</summary>
    public void DeleteTemplate(string id)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".mau");
        var arr = ReadArr(TplSheet);
        foreach (var o in arr.OfType<JsonObject>().Where(o => S(o["id"]) == id).ToList()) arr.Remove(o);
        _src().Write(Db, new Dictionary<string, JsonArray?> { [TplSheet] = arr });
        _audit.Log(_session.Username, _builtIn.Any(b => b.Id == id) ? _ten + ": mẫu về mặc định" : _ten + ": xóa mẫu", id);
    }

    // ------------------------------------------------------------------ áp dụng mẫu cho trang đã tạo (1.295)

    /// <summary>Thay đổi dự kiến của một trang khi áp dụng mẫu.</summary>
    public record TemplateChange(PageInfo Page, List<GridColumn> NewColumns, string Summary);

    private const string ApplyUndoSheet = "MauTruoc";

    /// <summary>Ghép bộ cột mẫu vào bộ cột của trang theo MÃ CỘT: cột của mẫu theo thứ tự mẫu (cột mới chèn trống, cột đã có giữ kiểu / tự điền /
    /// công thức / độ rộng của trang, chỉ nhận tên mới), cột ngoài mẫu giữ nguyên ở cuối. Dữ liệu lưu theo mã cột nên không đổi. Không đổi gì → null.</summary>
    public static (List<GridColumn> cols, string summary)? MergeTemplateColumns(IReadOnlyList<GridColumn> page, IReadOnlyList<GridColumn> tpl)
    {
        var res = new List<GridColumn>();
        var added = new List<string>(); var renamed = new List<string>();
        foreach (var t in tpl)
        {
            var cur = page.FirstOrDefault(c => c.Key == t.Key);
            if (cur is null) { res.Add(t.Clone()); added.Add(t.Header); continue; }
            var c = cur.Clone();
            if (!string.Equals(c.Header, t.Header, StringComparison.Ordinal)) { renamed.Add($"{c.Header} → {t.Header}"); c.Header = t.Header; }
            res.Add(c);
        }
        var extra = page.Where(c => tpl.All(t => t.Key != c.Key)).ToList();
        res.AddRange(extra.Select(c => c.Clone()));
        var oldOrder = page.Select(c => c.Key).ToList();
        var newOrder = res.Select(c => c.Key).ToList();
        if (added.Count == 0 && renamed.Count == 0 && oldOrder.SequenceEqual(newOrder)) return null;
        var moved = !oldOrder.Where(k => newOrder.Contains(k) && tpl.Any(t => t.Key == k)).SequenceEqual(newOrder.Where(k => oldOrder.Contains(k) && tpl.Any(t => t.Key == k)));
        var parts = new List<string>();
        if (added.Count > 0) parts.Add("thêm cột " + string.Join(", ", added));
        if (moved) parts.Add("đổi chỗ cột");
        if (renamed.Count > 0) parts.Add("đổi tên " + string.Join(", ", renamed));
        if (extra.Count > 0) parts.Add($"{extra.Count} cột ngoài mẫu giữ ở cuối");
        res = RenameRefs(page, res);
        return (res, string.Join(" · ", parts));
    }

    /// <summary>Các trang tạo từ mẫu <paramref name="tpl"/> (chưa vào thùng rác, không phải trang gộp) mà bộ cột khác mẫu.</summary>
    public List<TemplateChange> PlanApplyTemplate(Template tpl)
    {
        Require(Perm.View);
        var list = new List<TemplateChange>();
        foreach (var p in Pages())
        {
            if (p.Template != tpl.Id || IsMerged(p)) continue;
            if (MergeTemplateColumns(p.Columns, tpl.Columns) is { } m) list.Add(new TemplateChange(p, m.cols, m.summary));
        }
        return list;
    }

    /// <summary>Áp dụng bộ cột mẫu cho các trang đã chọn (chỉ đổi danh sách cột; dữ liệu theo mã cột nên giữ nguyên). Lưu bản cũ để hoàn tác.</summary>
    public int ApplyTemplate(Template tpl, IEnumerable<string> pageIds)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".mau");
        var ids = pageIds.ToHashSet();
        var undo = new JsonArray(); var n = 0;
        SaveList(l =>
        {
            undo = new JsonArray(); n = 0;
            return l.Select(p =>
            {
                if (!ids.Contains(p.Id) || p.Template != tpl.Id || IsMerged(p) || MergeTemplateColumns(p.Columns, tpl.Columns) is not { } m) return p;
                undo.Add(new JsonObject { ["id"] = p.Id, ["cot"] = ColsJson(p.Columns) });
                n++;
                return p with { Columns = m.cols, UpdatedAt = Now, UpdatedBy = _session.Username };
            }).ToList();
        });
        if (n > 0)
        {
            var meta = new JsonObject { ["mau"] = tpl.Id, ["ten"] = tpl.Name, ["luc"] = Now, ["nguoi"] = _session.Username, ["trang"] = undo };
            _src().Write(Db, new Dictionary<string, JsonArray?> { [ApplyUndoSheet] = new JsonArray(new JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });
            _audit.Log(_session.Username, _ten + ": áp dụng mẫu cho trang đã tạo", $"{tpl.Name} · {n} trang");
        }
        return n;
    }

    /// <summary>Lần áp dụng gần nhất còn hoàn tác được: (tên mẫu, lúc, số trang) hoặc null.</summary>
    public (string name, string at, int pages)? LastApply()
    {
        var o = ReadApplyUndo();
        return o is null ? null : (S(o["ten"]), S(o["luc"]), (o["trang"] as JsonArray)?.Count ?? 0);
    }

    private JsonObject? ReadApplyUndo()
    {
        try
        {
            var d = ReadArr(ApplyUndoSheet).OfType<JsonObject>().FirstOrDefault()?["data"]?.GetValue<string>();
            return d is { Length: > 0 } && d.StartsWith("__JSON__") ? JsonNode.Parse(d[8..]) as JsonObject : null;
        }
        catch { return null; }
    }

    /// <summary>Hoàn tác lần áp dụng gần nhất: trả bộ cột cũ cho các trang (trang đã xóa hẳn thì bỏ qua). Trả số trang.</summary>
    public int UndoApplyTemplate()
    {
        Require(Perm.Edit); _session.Viec(_perm + ".mau");
        var o = ReadApplyUndo();
        if (o?["trang"] is not JsonArray arr || arr.Count == 0) throw new BusinessException("Không có lần áp dụng mẫu nào để hoàn tác.");
        var old = arr.OfType<JsonObject>().ToDictionary(x => S(x["id"]), x => ParseCols(S(x["cot"])));
        var n = 0;
        SaveList(l => { n = 0; return l.Select(p => { if (!old.TryGetValue(p.Id, out var cols) || cols.Count == 0) return p; n++; return p with { Columns = cols, UpdatedAt = Now, UpdatedBy = _session.Username }; }).ToList(); });
        _src().Write(Db, new Dictionary<string, JsonArray?> { [ApplyUndoSheet] = new JsonArray() });
        _audit.Log(_session.Username, _ten + ": hoàn tác áp dụng mẫu", $"{S(o["ten"])} · {n} trang");
        return n;
    }

    // ------------------------------------------------------------------ Excel

    /// <summary>Xuất Excel (dòng dài hơn số cột 1 phần tử → phần tử cuối là màu ô, tô nền ô tương ứng).</summary>
    public void ExportExcel(string path, string title, IReadOnlyList<GridColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Require(Perm.Export);
        using var wb = new XLWorkbook();
        WriteSheet(wb, title, columns, rows, CoChu);
        wb.SaveInPlace(path);
        _audit.Log(_session.Username, _ten + ": xuất Excel", CoChu ? "1 trang" : $"{title} → {path}");
    }

    /// <summary>1.324: xuất nhiều bảng vào 1 file Excel — mỗi nhóm (Kho / Khu / Dãy) 1 sheet (trùng tên thêm số).</summary>
    public void ExportSheets(string path, IReadOnlyList<(string Name, IReadOnlyList<GridColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows)> sheets)
    {
        Require(Perm.Export);
        if (sheets.Count == 0) throw new BusinessException("Không có dòng nào để xuất.");
        using var wb = new XLWorkbook();
        foreach (var s in sheets) WriteSheet(wb, s.Name, s.Columns, s.Rows);
        wb.SaveInPlace(path);
        _audit.Log(_session.Username, _ten + ": xuất Excel", $"{sheets.Count} sheet ({string.Join(", ", sheets.Select(x => x.Name))}) → {path}");
    }

    /// <summary>1.334: xuất tách theo mẫu Phiếu in vị trí (mỗi dãy 1 sheet, Số lượng = còn lại) + các bảng phụ (nếu có).</summary>
    public void ExportPhieuViTri(string path, IReadOnlyList<XuatPhieuViTri.Page> pages, IReadOnlyList<(string Name, IReadOnlyList<GridColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows)>? extra = null)
    {
        Require(Perm.Export);
        if (pages.Count == 0) throw new BusinessException("Không có vị trí nào để xuất.");
        XuatPhieuViTri.Write(path, pages, wb => { if (extra is not null) foreach (var s in extra) WriteSheet(wb, s.Name, s.Columns, s.Rows); });
        _audit.Log(_session.Username, _ten + ": xuất Excel", $"{pages.Count} sheet phiếu in vị trí → {path}");
    }

    /// <summary>1.539: Tồn kiểm kê — bản in kiểm tra, mã rút gọn (<see cref="TonKkIn"/>).</summary>
    public void ExportTonIn(string path, string title, string sub, IReadOnlyList<TonKkIn.Dong> rows, Func<string, string, string> tagOf)
    {
        Require(Perm.Export);
        if (rows.Count == 0) throw new BusinessException("Không có dòng nào để xuất.");
        TonKkIn.Write(path, title, sub, rows, tagOf);
        _audit.Log(_session.Username, _ten + ": xuất Excel", $"Bản in kiểm tra (mã rút gọn) · {rows.Count} dòng → {path}");
    }

    /// <summary>1.248: xuất nhiều trang vào 1 file Excel — mỗi trang 1 sheet (tên trang; trùng tên thì thêm số).</summary>
    public void ExportPages(string path, IReadOnlyList<PageInfo> pages)
    {
        Require(Perm.Export);
        if (pages.Count == 0) throw new BusinessException("Chưa chọn trang nào để xuất.");
        using var wb = new XLWorkbook();
        foreach (var p in pages) WriteSheet(wb, p.Name, p.Columns, LoadWithColors(p).Select(r => (IReadOnlyList<string>)r).ToList());
        wb.SaveInPlace(path);
        _audit.Log(_session.Username, _ten + ": xuất Excel", $"{pages.Count} trang ({string.Join(", ", pages.Select(p => p.Name))}) → {path}");
    }

    /// <summary>
    /// 1.248: gộp nhiều trang thành 1 trang MỚI (các trang cũ giữ nguyên). Cột = cột trang đầu + cột của trang sau chưa có (khớp theo mã cột, rồi theo tên cột);
    /// dòng nối theo thứ tự trang, giữ màu ô; cột công thức tính lại khi lưu.
    /// </summary>
    /// <summary>B (1.300): trang nạp từ Excel / mẫu «Trống» có mã cột theo THỨ TỰ (c0, c1…) — 2 file khác thứ tự cột mà ghép theo mã
    /// thì số đổ nhầm cột. Các trang này ghép theo TÊN cột trước (tên trống mới theo mã); trang theo mẫu ghép theo mã cột rồi tên.</summary>
    internal static bool ByHeader(PageInfo p) => p.Template is "excel" or "trong" or "";
    internal static int MatchCol(List<GridColumn> cols, GridColumn sc, bool byHeader)
    {
        static string H(string s) => (s ?? "").Trim().ToLowerInvariant();
        var h = H(sc.Header);
        if (byHeader && h.Length > 0) return cols.FindIndex(x => H(x.Header) == h);
        var i = cols.FindIndex(x => x.Key == sc.Key);
        if (i < 0 && h.Length > 0) i = cols.FindIndex(x => H(x.Header) == h);
        return i;
    }

    public PageInfo Merge(IReadOnlyList<PageInfo> pages, string name)
    {
        Require(Perm.Edit);
        if (pages.Count < 2) throw new BusinessException("Chọn ít nhất 2 trang để gộp.");
        var cols = pages[0].Columns.Select(Clone).ToList();
        cols.RemoveAll(c => c.Key == GopKey);   // gộp lại một trang đã gộp: dòng giữ nguồn gốc cũ nếu có
        var rows = new List<(Dictionary<int, string> cells, string bg, string src)>();   // trang sau có thể thêm cột → dựng dòng cuối cùng
        foreach (var p in pages)
        {
            var gopIdx = p.Columns.FindIndex(c => c.Key == GopKey);
            var map = new int[p.Columns.Count];
            for (var c = 0; c < p.Columns.Count; c++)
            {
                var sc = p.Columns[c];
                if (sc.Key == GopKey) { map[c] = -1; continue; }
                var i = MatchCol(cols, sc, ByHeader(p));
                if (i < 0)
                {
                    var nc = sc.Clone();
                    while (cols.Any(x => x.Key == nc.Key)) nc.Key += "_g";
                    cols.Add(nc); i = cols.Count - 1;
                }
                map[c] = i;
            }
            foreach (var r in LoadWithColors(p))
            {
                if (r.Take(p.Columns.Count).All(string.IsNullOrWhiteSpace)) continue;
                var cells = new Dictionary<int, string>(); var s2 = "";
                for (var c = 0; c < p.Columns.Count && c < r.Length; c++) if (map[c] >= 0 && !string.IsNullOrEmpty(r[c])) cells[map[c]] = r[c];
                if (r.Length > p.Columns.Count && r[p.Columns.Count] is { Length: > 0 } bg)
                {   // màu ô theo mã cột — đổi sang mã cột của trang gộp
                    // 1.298: tô cả dòng cũng tô cột ẩn «Nguồn gộp» (map = -1) → bỏ màu của cột đó, không văng «Index was out of range»
                    var codes = CellColors.Codes(bg).Where(kv => !(p.Columns.FindIndex(x => x.Key == CellColors.BaseKey(kv.Key)) is var c0 && c0 >= 0 && map[c0] < 0))
                        .Select(kv => (key: (p.Columns.FindIndex(x => x.Key == CellColors.BaseKey(kv.Key)) is var ci && ci >= 0 ? CellColors.Rekey(kv.Key, cols[map[ci]].Key) : kv.Key), code: kv.Value)).ToList();
                    foreach (var g in codes.GroupBy(x => x.code)) s2 = CellColors.Set(s2, g.Select(x => x.key).ToList(), g.Key);
                    var ngam = CellColors.Codes(bg).Where(kv => CellColors.IsNgam(kv.Key)).ToList();   // 1.472 số RO · 1.484 LSX trước khi xuất
                    if (ngam.Count > 0) { var d2 = CellColors.Codes(s2); foreach (var kv in ngam) d2[kv.Key] = kv.Value; s2 = CellColors.Join(d2); }
                }
                rows.Add((cells, s2, gopIdx >= 0 && gopIdx < r.Length && r[gopIdx].Length > 0 ? r[gopIdx] : p.Id));
            }
        }
        cols.Add(new GridColumn(GopKey, "Nguồn gộp", 0) { ReadOnly = true });
        var gi = cols.Count - 1;
        var tpl = new Template(pages[0].Template, pages[0].Name, cols, false);
        var np = Create(name, tpl);
        var full = rows.Select(x =>
        {
            var nr = new string[cols.Count + 1]; Array.Fill(nr, "");
            foreach (var (c, v) in x.cells) nr[c] = v;
            nr[gi] = x.src;
            nr[cols.Count] = x.bg;
            return (IReadOnlyList<string>)nr;
        }).ToList();
        var saved = Save(np, cols, full);
        _audit.Log(_session.Username, _ten + ": gộp trang", $"{string.Join(" + ", pages.Select(p => p.Name))} → {saved.Name} ({rows.Count} dòng)");
        return saved;
    }

    /// <summary>1.299: dữ liệu gộp của mọi trang cùng một loại mẫu — cột «Trang nguồn» đứng cuối.</summary>
    public record Aggregated(string TemplateId, List<GridColumn> Columns, List<string[]> Rows, int PageCount)
    {
        /// <summary>1.310: nguồn của từng dòng (song song <see cref="Rows"/>) — mã trang + số dòng (từ 0) trong trang đó, để mở đúng chỗ.</summary>
        public List<(string PageId, int Row)> Origin { get; init; } = new();
        /// <summary>Số vị trí trùng giữa các trang khác nhau (0 = không có cột cảnh báo).</summary>
        public int DupPositions { get; init; }
        /// <summary>1.339: số lượng đang CHỜ XỬ LÝ (hàng đã hạ, chưa xuất) của từng dòng (song song <see cref="Rows"/>; 0 = không chờ).</summary>
        public List<double> Cho { get; init; } = new();

        /// <summary>1.531: bỏ các dòng thuộc trang đang tắt «Tồn». Lọc SAU khi gộp nên dòng của trang nguồn đã tắt không bị tính lại qua trang gộp.</summary>
        public Aggregated BoTrang(IReadOnlySet<string> tat)
        {
            if (tat.Count == 0 || !Origin.Any(o => tat.Contains(o.PageId))) return this;
            var giu = Enumerable.Range(0, Rows.Count).Where(i => i >= Origin.Count || !tat.Contains(Origin[i].PageId)).ToList();
            return this with
            {
                Rows = giu.Select(i => Rows[i]).ToList(), PageCount = giu.Where(i => i < Origin.Count).Select(i => Origin[i].PageId).Distinct().Count(),
                Origin = giu.Where(i => i < Origin.Count).Select(i => Origin[i]).ToList(), Cho = giu.Where(i => i < Cho.Count).Select(i => Cho[i]).ToList(),
            };
        }
    }
    public const string SrcCol = "_trang", WarnCol = "_canhbao";

    /// <summary>
    /// 1.299: «Bảng dữ liệu» — gộp số liệu của MỌI trang (chưa vào thùng rác) theo từng loại mẫu. Cột = hợp các cột (khớp mã cột, rồi tên cột);
    /// dòng trống bỏ; dòng của trang gộp mà trang nguồn còn trong danh sách thì bỏ (đã tính ở trang nguồn, không đếm đôi).
    /// Chỉ đọc — không ghi gì; công thức / tự điền lấy theo giá trị đã lưu.
    /// </summary>
    public List<Aggregated> AggregateByTemplate(Func<PageInfo, bool>? only = null)
    {
        Require(Perm.View);
        var pages = Pages(false).Where(p => only is null || only(p)).OrderBy(p => p.CreatedAt, StringComparer.Ordinal).ThenBy(p => p.Id.Length).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
        var live = pages.Select(p => p.Id).ToHashSet();
        var choRaw = ChoRaw();
        var result = new List<Aggregated>();
        foreach (var g in pages.GroupBy(p => p.Template))
        {
            var cols = new List<GridColumn>(); var rows = new List<(Dictionary<int, string> cells, string src, string pid, int ri)>(); var used = 0;
            var choAt = new Dictionary<(string, int), double>();
            foreach (var p in g)
            {
                var gopIdx = p.Columns.FindIndex(c => c.Key == GopKey);
                var map = new int[p.Columns.Count];
                for (var c = 0; c < p.Columns.Count; c++)
                {
                    var sc = p.Columns[c];
                    if (sc.Key == GopKey || sc.Width == 0 && sc.Key.StartsWith('_')) { map[c] = -1; continue; }
                    var i = MatchCol(cols, sc, ByHeader(p));
                    if (i < 0) { var nc = sc.Clone(); while (cols.Any(x => x.Key == nc.Key)) nc.Key += "_g"; cols.Add(nc); i = cols.Count - 1; }
                    map[c] = i;
                }
                var any = false;
                var ri = -1;
                var pdata = LoadWithColors(p);
                foreach (var ci in choRaw.Where(c => c.PageId == p.Id))   // 1.339: khoản Chờ xử lý còn khớp dòng nào
                { var cr = ChoFindRow(p.Columns, pdata, ci); if (cr >= 0) choAt[(p.Id, cr)] = choAt.GetValueOrDefault((p.Id, cr)) + ci.Sl; }
                foreach (var r in pdata)
                {
                    ri++;
                    if (r.Take(p.Columns.Count).All(string.IsNullOrWhiteSpace)) continue;
                    if (gopIdx >= 0 && gopIdx < r.Length && live.Contains(r[gopIdx])) continue;   // dòng này đã có ở trang nguồn
                    var cells = new Dictionary<int, string>();
                    for (var c = 0; c < p.Columns.Count && c < r.Length; c++) if (map[c] >= 0 && !string.IsNullOrEmpty(r[c])) cells[map[c]] = r[c];
                    rows.Add((cells, p.Name, p.Id, ri)); any = true;
                }
                if (any) used++;
            }
            if (rows.Count == 0) continue;
            // 1.309: «Trang nguồn» đứng ĐẦU (bảng gộp rộng hơn màn hình — để cuối thì phải cuộn ngang mới thấy, như thiếu cột)
            var outCols = new List<GridColumn> { new(SrcCol, "Trang nguồn", 170) { ReadOnly = true } };
            outCols.AddRange(cols.Select(c => c.Clone()));
            var data = rows.Select(x =>
            {
                var nr = new string[outCols.Count + 1]; Array.Fill(nr, "");
                foreach (var (c, v) in x.cells) nr[c + 1] = v;
                nr[0] = x.src; return nr;
            }).ToList();
            // 1.310: cảnh báo cùng Vị trí xuất hiện ở ≥ 2 TRANG khác nhau (nhập trùng giữa các file); cùng vị trí nhiều dòng trong 1 trang thì không báo
            var dups = 0;
            var pcols = KiemKe.KiemKeCore.PageCols(outCols.Select(c => c.Header));
            if (pcols.TryGetValue("vt", out var vt))
            {
                var maI = pcols.TryGetValue("ma", out var mm) ? mm : -1;   // 1.317: dòng chỉ có Vị trí, trống Mã hàng = ô chưa có hàng → không tính trùng
                string Key(string[] r) => (r[vt] ?? "").Replace(" ", "").ToUpperInvariant();
                // 1.316: vị trí đã XUẤT HẾT (còn lại = 0) trước ngày nhập của dòng kia thì nhập hàng mới vào là bình thường → không tính trùng
                int ColOf(Func<string, bool> f) => outCols.FindIndex(c => f((c.Header ?? "").ToLowerInvariant()));
                var cRem = ColOf(h => h.Contains("còn lại") && !h.Contains("net"));
                var cIn = ColOf(h => h.StartsWith("ngày nhập"));
                var cOut = ColOf(h => h.StartsWith("ngày xuất"));
                string Cell(int i, int c) => c >= 0 ? (data[i][c] ?? "") : "";
                var cXuat = ColOf(h => h.Contains("số lượng xuất") || h.Contains("sl xuất"));
                bool Num0(string t, bool pos) => decimal.TryParse(t.Trim().Replace(",", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var q) && (pos ? q > 0 : q <= 0);
                // 1.322: Số lượng xuất đã nhập tay (> 0) → vị trí đó đã xuất → KHÔNG tính trùng (không xét ngày). Còn lại = 0 khi Số lượng trống không nói lên gì nên không dùng riêng
                bool Gone(int i, int j) => (cXuat >= 0 && Num0(Cell(i, cXuat), true)) || choAt.GetValueOrDefault((rows[i].pid, rows[i].ri)) > 0;   // 1.339: hàng đã hạ chờ xử lý = kệ cũ coi như trống
                bool Clash(int i, int j) => rows[i].pid != rows[j].pid && !Gone(i, j) && !Gone(j, i);
                var byPos = Enumerable.Range(0, data.Count).Where(i => Key(data[i]).Length > 0 && (maI < 0 || !string.IsNullOrWhiteSpace(data[i][maI]))).GroupBy(i => Key(data[i]))
                    .Select(gp => gp.Where(i => gp.Any(j => Clash(i, j))).ToList()).Where(l => l.Count > 0).ToList();
                dups = byPos.Count;
                outCols.Add(new GridColumn(WarnCol, "Cảnh báo", 260) { ReadOnly = true });
                foreach (var gp in byPos)
                    foreach (var i in gp)
                        data[i][^1] = "⚠ Trùng vị trí với: " + string.Join("; ", gp.Where(j => Clash(i, j)).GroupBy(j => rows[j].pid).Select(h => $"{rows[h.First()].src} (dòng {string.Join(", ", h.Take(3).Select(j => rows[j].ri + 1))}{(h.Count() > 3 ? "…" : "")})").Take(3));
            }
            if (data.Count > 0 && data[0].Length != outCols.Count) data = data.Select(r => r[..outCols.Count]).ToList();
            // 1.317: «Trang nguồn» chuyển xuống CUỐI bảng
            outCols.Add(outCols[0]); outCols.RemoveAt(0);
            data = data.Select(r => { var nr = new string[r.Length]; Array.Copy(r, 1, nr, 0, r.Length - 1); nr[^1] = r[0]; return nr; }).ToList();
            result.Add(new Aggregated(g.Key, outCols, data, used) { Origin = rows.Select(x => (x.pid, x.ri)).ToList(), DupPositions = dups, Cho = rows.Select(x => choAt.GetValueOrDefault((x.pid, x.ri))).ToList() });
        }
        return result;
    }

    // ------------------------------------------------------------------ 1.327: dòng đã xuất (khóa / hoàn xuất)

    /// <summary>Các dòng đã xuất (Mã hàng + Số lượng xuất &gt; 0) của những trang chọn bởi <paramref name="only"/> (trang chưa vào thùng rác).</summary>
    public List<XuatKk.Row> XuatList(Func<PageInfo, bool>? only = null)
    {
        Require(Perm.View);
        var res = new List<XuatKk.Row>();
        foreach (var p in Pages(false).Where(p => only is null || only(p)).OrderBy(p => p.CreatedAt, StringComparer.Ordinal).ThenBy(p => p.Id.Length).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            var cols = p.Columns;
            if (EntryRules.XuatQtyCol(cols) < 0 || XuatKk.MaCol(cols) < 0) continue;
            var vt = EntryRules.VtCol(cols); var ma = XuatKk.MaCol(cols); var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols);
            var i = -1;
            foreach (var r in LoadForRead(p))
            {
                i++;
                if (!XuatKk.IsXuat(cols, r)) continue;
                string G(int c) => c >= 0 && c < r.Length ? r[c] ?? "" : "";
                res.Add(new XuatKk.Row(p.Id, p.Name, i + 1, G(vt), G(ma), G(x), G(nx), p.CreatedAt));
            }
        }
        return res;
    }

    /// <summary>Số dòng đã xuất của từng trang (chỉ trang có).</summary>
    public Dictionary<string, int> XuatCounts(IEnumerable<string> pageIds)
    {
        var ids = pageIds.ToHashSet();
        return XuatList(p => ids.Contains(p.Id)).GroupBy(r => r.PageId).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>
    /// «Hoàn xuất»: xóa Số lượng xuất + Ngày xuất của các dòng (mã trang, dòng từ 0) rồi lưu trang (công thức tính lại) — dòng hết khóa. Bắt buộc có lý do, ghi nhật ký.
    /// Dòng chưa xuất bỏ qua. Trả số dòng đã hoàn.
    /// </summary>
    public int HoanXuat(IEnumerable<(string PageId, int Row)> rows, string lyDo)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".xuat");
        if (string.IsNullOrWhiteSpace(lyDo)) throw new BusinessException("Cần nhập lý do hoàn xuất.");
        var all = Pages(false).ToDictionary(p => p.Id);
        var n = 0; var names = new List<string>(); var detail = new List<string>(); var uu = new List<(string PageId, string Vt, string Ma, string Ngay)>();
        foreach (var g in rows.GroupBy(r => r.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) continue;
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols); var vt = EntryRules.VtCol(cols); var ma = XuatKk.MaCol(cols);
            if (x < 0) continue;
            var data = LoadWithColors(p); var any = false;
            foreach (var (_, ri) in g.Distinct())
            {
                if (ri < 0 || ri >= data.Count || !XuatKk.IsXuat(cols, data[ri])) continue;
                detail.Add($"{p.Name} #{ri + 1} {(vt >= 0 ? data[ri][vt] : "")} {(ma >= 0 ? data[ri][ma] : "")} SL xuất {data[ri][x]}".Replace("  ", " ").Trim());
                if (vt >= 0 && ma >= 0) uu.Add((p.Id, data[ri][vt], data[ri][ma], nx >= 0 ? data[ri][nx] : ""));
                data[ri][x] = ""; if (nx >= 0) data[ri][nx] = "";
                if (LsxSauHoan(cols, data[ri], data[ri][^1]) is { } h)   // 1.484: LSX do bước xuất điền → trả về như trước khi xuất
                {
                    if (data[ri][h.Col] != h.Lsx) detail[^1] += $" (LSX {data[ri][h.Col]} → {(h.Lsx.Length > 0 ? h.Lsx : "trống")})";
                    data[ri][h.Col] = h.Lsx; data[ri][^1] = h.Bg;
                }
                n++; any = true;
            }
            if (!any) continue;
            Save(p, p.Columns, data.Select(r => (IReadOnlyList<string>)r).ToList());
            names.Add(p.Name);
        }
        if (n > 0) { try { SoDongBo(rows.Select(r => r.PageId).Distinct().ToList(), NguonHoan, uu); } catch (BusinessException) { } }   // 1.342: sổ xuất triệt tiêu lần xuất gốc
        if (n > 0) _audit.Log(_session.Username, _ten + ": hoàn xuất", $"{n} dòng ({string.Join(", ", names)}) — lý do: {lyDo.Trim()} — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : ""));
        return n;
    }

    /// <summary>
    /// 1.484 (Gia công): ô LSX của dòng đã xuất sau khi «Hoàn xuất» — cột, giá trị trả lại, chuỗi màu mới. Có ghi nhớ lúc xuất → đúng LSX trước đó;
    /// dòng xuất từ bản cũ (chưa ghi nhớ): nguyên liệu → xóa trống (LSX nguyên liệu là LSX của lần xuất), thành phẩm → giữ (LSX là của chính lô hàng). null = không đụng.
    /// </summary>
    public (int Col, string Lsx, string Bg)? LsxSauHoan(IReadOnlyList<GridColumn> cols, IReadOnlyList<string> row, string bg)
    {
        if (Db != GiaCong.GiaCongCore.DbNxt) return null;
        var ci = HdrCol(cols, "lsx"); if (ci < 0 || cols[ci].Formula.Length > 0) return null;
        if (CellColors.LsxTruoc(bg) is { } cu) return (ci, cu, CellColors.SetLsxTruoc(bg, null));
        var lo = HdrCol(cols, "loai");
        return GiaCong.GcNxt.LoaiOf(lo >= 0 ? row[lo] : "") == GiaCong.GiaCongCore.Tp ? null : (ci, "", bg);
    }

    /// <summary>1.331: một dòng chọn xuất — mã trang, dòng (từ 0) trong trang, SL xuất ("" = xuất hết Số lượng của dòng).</summary>
    /// <summary>1.423: <paramref name="Set"/> = ô ghi thêm vào phần ĐÃ XUẤT của dòng (khóa = tên cột bỏ dấu, vd «lsx» → LSX xuất cho Gia công); cột không có / cột công thức bỏ qua.</summary>
    public record XuatItem(string PageId, int Row, string Sl, IReadOnlyDictionary<string, string>? Set = null);
    public record XuatResult(int Rows, List<string> Skipped);

    /// <summary>
    /// 1.331 «Chọn dòng xuất» ở tab Xuất kiểm kê: ghi Số lượng xuất + Ngày xuất vào đúng dòng của trang kiểm kê rồi lưu (công thức tính lại, dòng tự khóa như 1.327).
    /// Bỏ qua (ghi vào <see cref="XuatResult.Skipped"/>) dòng đã xuất, thiếu Mã hàng, SL xuất ≤ 0 hoặc lớn hơn Số lượng. Một nhật ký cho cả lượt. Không đụng Tồn kho An An.
    /// </summary>
    public XuatResult XuatDong(IEnumerable<XuatItem> items, string ngay)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".xuat");
        if (string.IsNullOrWhiteSpace(ngay)) throw new BusinessException("Cần nhập ngày xuất.");
        var all = Pages(false).ToDictionary(p => p.Id);
        var n = 0; var skipped = new List<string>(); var names = new List<string>(); var detail = new List<string>();
        foreach (var g in items.GroupBy(i => i.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { skipped.Add($"Trang đã bị xóa ({g.Count()} dòng)"); continue; }
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols); var ma = XuatKk.MaCol(cols); var vt = EntryRules.VtCol(cols);
            var sc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "so luong");
            if (x < 0 || ma < 0) { skipped.Add($"{p.Name}: thiếu cột Số lượng xuất / Mã hàng"); continue; }
            var data = LoadWithColors(p); var any = false; var before = data.Select(r => (string[])r.Clone()).ToList(); var splitAt = new List<int>();
            foreach (var it in g.GroupBy(i => i.Row).Select(z => z.First()).OrderByDescending(i => i.Row))   // từ dưới lên: chèn dòng «còn lại» không làm lệch dòng chưa xử lý
            {
                var ri = it.Row; var tag = $"{p.Name} #{ri + 1}";
                if (ri < 0 || ri >= data.Count) { skipped.Add(tag + ": không còn dòng này"); continue; }
                var row = data[ri];
                if (XuatKk.IsXuat(cols, row)) { skipped.Add(tag + ": đã xuất"); continue; }
                if (row[ma].Trim().Length == 0) { skipped.Add(tag + ": chưa có Mã hàng"); continue; }
                var sl = (it.Sl ?? "").Trim();
                if (sl.Length == 0 && sc >= 0) sl = row[sc].Trim();
                if (!double.TryParse(sl.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var q) || q <= 0) { skipped.Add(tag + ": SL xuất không hợp lệ"); continue; }
                if (sc >= 0 && double.TryParse(row[sc].Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var have) && q > have) { skipped.Add($"{tag}: SL xuất {sl} lớn hơn Số lượng {row[sc]}"); continue; }
                var tach = false;
                if (sc >= 0) { tach = ApplyXuatTach(cols, data, ri, q, ngay); if (tach) splitAt.Add(ri); }   // 1.349: xuất một phần → tách dòng còn lại
                else { row[x] = sl; if (nx >= 0) row[nx] = ngay.Trim(); }
                if (it.Set is { Count: > 0 })   // 1.423: dòng ri luôn là phần đã xuất (phần còn lại chèn bên dưới)
                    foreach (var (k, v) in it.Set)
                    {
                        var ci = HdrCol(cols, k); if (ci < 0 || cols[ci].Formula.Length > 0) continue;
                        if (k == "lsx") row[^1] = CellColors.SetLsxTruoc(row[^1], row[ci].Trim());   // 1.484: nhớ LSX cũ để «Hoàn xuất» trả lại
                        row[ci] = (v ?? "").Trim();
                    }
                detail.Add($"{p.Name} #{ri + 1} {(vt >= 0 ? row[vt] : "")} {row[ma]} SL xuất {sl}{(tach ? " — tách dòng còn lại" : "")}".Replace("  ", " ").Trim());
                n++; any = true;
            }
            if (!any) continue;
            if (splitAt.Count > 0) { var chos = ChoRaw(); RehintCho(chos, p.Id, cols, before, splitAt); ChoWrite(chos); }
            Save(p, p.Columns, data.Select(r => (IReadOnlyList<string>)r).ToList());
            names.Add(p.Name);
        }
        if (n > 0) _audit.Log(_session.Username, _ten + ": xuất kiểm kê", $"{n} dòng ({string.Join(", ", names)}) ngày {ngay.Trim()} — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : ""));
        return new XuatResult(n, skipped);
    }

    /// <summary>Ghi nhật ký «hoàn xuất» khi giao diện đã tự xóa ô trong trang đang mở (trang lưu theo đường lưu thường).</summary>
    public void NoteHoanXuat(string pageName, int n, string lyDo, string detail, string? pageId = null, IReadOnlyList<(string PageId, string Vt, string Ma, string Ngay)>? uuTien = null)
    {
        Require(Perm.Edit);
        if (pageId is not null) SoDongBo(new[] { pageId }, NguonHoan, uuTien);   // 1.342
        _audit.Log(_session.Username, _ten + ": hoàn xuất", $"{n} dòng ({pageName}) — lý do: {lyDo.Trim()} — {detail}");
    }

    /// <summary>1.311: một ô sửa trên Bảng dữ liệu — mã trang + dòng (từ 0) trong trang + cột của <see cref="Aggregated.Columns"/> + giá trị cũ / mới.</summary>
    public record CellEdit(string PageId, int Row, int Col, string Old, string New);
    public record ApplyResult(int Cells, List<string> Pages, List<string> Conflicts);

    /// <summary>
    /// 1.311: GHI NGƯỢC các ô đã sửa ở Bảng dữ liệu về đúng trang nguồn. Mỗi ô chỉ ghi khi giá trị hiện tại ở trang vẫn là <c>Old</c>
    /// (trang đã bị sửa nơi khác → ghi vào danh sách xung đột, không đè); cột Trang nguồn / Cảnh báo / công thức bỏ qua. Mỗi trang lưu 1 lần (công thức tính lại).
    /// </summary>
    public ApplyResult ApplyEdits(Aggregated a, IReadOnlyList<CellEdit> edits)
    {
        Require(Perm.Edit);
        var all = Pages(false).ToDictionary(p => p.Id);
        var conflicts = new List<string>(); var pages = new List<string>(); var cells = 0;
        foreach (var g in edits.GroupBy(e => e.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { conflicts.Add($"Trang đã bị xóa ({g.Count()} ô)"); continue; }
            var rows = LoadWithColors(p);
            var bh = ByHeader(p);
            var map = p.Columns.Select(sc => sc.Key == GopKey ? -1 : MatchCol(a.Columns, sc, bh)).ToArray();
            var changed = false;
            foreach (var e in g)
            {
                if (e.Col < 0 || e.Col >= a.Columns.Count || a.Columns[e.Col].Key is SrcCol or WarnCol) continue;
                var pc = Array.IndexOf(map, e.Col);
                if (pc < 0) { conflicts.Add($"{p.Name} dòng {e.Row + 1}: trang không có cột «{a.Columns[e.Col].Header}»"); continue; }
                if (p.Columns[pc].Formula.Length > 0) continue;
                if (e.Row < 0 || e.Row >= rows.Count) { conflicts.Add($"{p.Name} dòng {e.Row + 1}: dòng không còn"); continue; }
                if (XuatKk.IsXuat(p.Columns, rows[e.Row])) { conflicts.Add($"{p.Name} dòng {e.Row + 1}: dòng đã xuất bị khóa — «Hoàn xuất» trước khi sửa"); continue; }   // 1.327
                if ((rows[e.Row][pc] ?? "") != (e.Old ?? "")) { conflicts.Add($"{p.Name} dòng {e.Row + 1} «{a.Columns[e.Col].Header}»: đã đổi ở trang nguồn (đang là «{rows[e.Row][pc]}»)"); continue; }
                rows[e.Row][pc] = e.New; cells++; changed = true;
            }
            if (!changed) continue;
            Save(p, p.Columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());
            pages.Add(p.Name);
        }
        if (cells > 0) _audit.Log(_session.Username, _ten + ": sửa trên Bảng dữ liệu", $"{cells} ô → {string.Join(", ", pages)}");
        return new ApplyResult(cells, pages, conflicts);
    }

    /// <summary>
    /// 1.256: TÁCH trang đã gộp về các trang theo nguồn (cột ẩn <see cref="GopKey"/>; dòng thêm sau khi gộp đi theo dòng phía trên).
    /// Tên = tên trang gốc (còn trong danh sách / thùng rác) hoặc «tên trang gộp (phần n)»; bỏ cột trống hết trong phần đó (trừ cột công thức / tự điền).
    /// Trang gộp giữ nguyên (nơi gọi hỏi đưa vào thùng rác).
    /// </summary>
    public List<PageInfo> Split(PageInfo merged)
    {
        Require(Perm.Edit);
        var gi = merged.Columns.FindIndex(c => c.Key == GopKey);
        if (gi < 0) throw new BusinessException($"Trang “{merged.Name}” không phải trang gộp (tạo bằng «Gộp trang» từ bản 1.256) nên không tách được.");
        var rows = LoadWithColors(merged);
        var nc = merged.Columns.Count;
        var groups = new List<(string Src, List<string[]> Rows)>(); string cur = "";
        foreach (var r in rows)
        {
            if (r.Take(nc).Where((_, i) => i != gi).All(string.IsNullOrWhiteSpace)) continue;
            var src = gi < r.Length && r[gi].Trim().Length > 0 ? r[gi].Trim() : cur;
            if (src.Length == 0) src = "?";
            cur = src;
            var g = groups.FindIndex(x => x.Src == src);
            if (g < 0) { groups.Add((src, new())); g = groups.Count - 1; }
            groups[g].Rows.Add(r);
        }
        if (groups.Count < 2) throw new BusinessException("Trang gộp chỉ còn dòng của 1 trang gốc — không có gì để tách.");
        var all = Pages(false).Concat(Pages(true)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var outp = new List<PageInfo>(); var n = 0;
        foreach (var (src, list) in groups)
        {
            n++;
            var keep = Enumerable.Range(0, nc).Where(c => c != gi && (merged.Columns[c].Formula.Length > 0 || merged.Columns[c].Auto.Length > 0 || list.Any(r => c < r.Length && r[c].Trim().Length > 0))).ToList();
            var cols = keep.Select(c => Clone(merged.Columns[c])).ToList();
            var name = all.TryGetValue(src, out var orig) ? orig.Name : $"{merged.Name} (phần {n})";
            var np = Create(name, new Template(merged.Template, name, cols, false));
            var data = list.Select(r =>
            {
                var nr = keep.Select(c => c < r.Length ? r[c] : "").ToList();
                var bg = r.Length > nc ? r[nc] : "";
                var ks = cols.Select(c => c.Key).ToHashSet();
                nr.Add(CellColors.Join(CellColors.Codes(bg).Where(kv => CellColors.IsNgam(kv.Key) || ks.Contains(CellColors.BaseKey(kv.Key))).ToDictionary(kv => kv.Key, kv => kv.Value)));
                return (IReadOnlyList<string>)nr;
            }).ToList();
            outp.Add(Save(np, cols, data));
        }
        _audit.Log(_session.Username, _ten + ": tách trang gộp", $"{merged.Name} → {string.Join(", ", outp.Select(p => $"{p.Name} ({p.Rows} dòng)"))}");
        return outp;
    }

    private static void WriteSheet(XLWorkbook wb, string title, IReadOnlyList<GridColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows, bool tuDo = false)
    {
        // 1.461 (Ghi chú, tuDo): xuất đúng như bảng đang thấy — không dòng tiêu đề A, B, C (trừ khi có cột tự đặt tên), không kẻ khung, chữ số thành số
        var head = !tuDo || Enumerable.Range(0, columns.Count).Any(c => !GhiChuCot.TenMacDinh(columns, c));
        var r0 = head ? 2 : 1;
        var sn = SafeSheetName(title); var k = 2;
        while (wb.Worksheets.Any(w => w.Name.Equals(sn, StringComparison.OrdinalIgnoreCase))) { var suf = $" ({k++})"; sn = SafeSheetName(title)[..Math.Min(SafeSheetName(title).Length, 31 - suf.Length)] + suf; }
        var ws = wb.Worksheets.Add(sn);
        for (var c = 0; c < columns.Count; c++)
        {
            if (head)
            {
                var h = ws.Cell(1, c + 1);
                h.Value = columns[c].Header;
                h.Style.Font.Bold = true;
                h.Style.Fill.BackgroundColor = XLColor.FromHtml("#DCE6F1");
            }
            ws.Column(c + 1).Width = Math.Max(6, columns[c].Width / 7.5);
            if (columns[c].Key == GopKey) ws.Column(c + 1).Hide();   // cột ẩn nguồn gộp
        }
        var n = rows.Count;
        while (n > 0 && rows[n - 1].Take(columns.Count).All(string.IsNullOrWhiteSpace)) n--;
        for (var r = 0; r < n; r++)
            for (var c = 0; c < columns.Count; c++)
            {
                var v = c < rows[r].Count ? rows[r][c] : "";
                if (v.Length == 0) continue;
                var cell = ws.Cell(r + r0, c + 1);
                if ((columns[c].Type == "number" || (tuDo && LaSo(v))) && TryNumber(v, out var d)) cell.Value = d;
                else if (columns[c].Type == "date" && DateTime.TryParseExact(v, new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                { cell.Value = dt; cell.Style.DateFormat.Format = "dd/MM/yyyy"; }
                else cell.Value = v;
            }
        for (var r = 0; r < n; r++)
            if (rows[r].Count > columns.Count)
                foreach (var (key, hex) in CellColors.Parse(rows[r][columns.Count]))
                {
                    var c = columns.ToList().FindIndex(x => x.Key == CellColors.BaseKey(key));
                    if (c < 0) continue;
                    if (CellColors.IsFg(key)) ws.Cell(r + r0, c + 1).Style.Font.FontColor = XLColor.FromHtml(hex);
                    else if (key.StartsWith(CellColors.Bold)) ws.Cell(r + r0, c + 1).Style.Font.Bold = true;
                    else if (key.StartsWith(CellColors.Italic)) ws.Cell(r + r0, c + 1).Style.Font.Italic = true;
                    else if (key.StartsWith(CellColors.Underline)) ws.Cell(r + r0, c + 1).Style.Font.Underline = XLFontUnderlineValues.Single;
                    else if (key.StartsWith(CellColors.Strike)) ws.Cell(r + r0, c + 1).Style.Font.Strikethrough = true;
                    else ws.Cell(r + r0, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml(hex);
                }
        if (tuDo) { if (head) ws.SheetView.FreezeRows(1); return; }
        var range = ws.Range(1, 1, Math.Max(1, n + 1), Math.Max(1, columns.Count));
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.SheetView.FreezeRows(1);
    }

    /// <summary>Chữ là số thuần (không có số 0 đứng đầu, không quá 15 chữ số — số điện thoại / mã lô giữ là chữ).</summary>
    private static bool LaSo(string v) => v.Length <= 15 && System.Text.RegularExpressions.Regex.IsMatch(v, @"^-?(0|[1-9]\d*)(\.\d+)?$");

    private static string SafeSheetName(string s)
    {
        var t = new string(s.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim();
        if (t.Length == 0) t = "Trang 1";
        return t.Length > 31 ? t[..31] : t;
    }

    /// <summary>Đọc số kiểu Việt Nam lẫn quốc tế: "1.234,5" / "1,234.5" / "1234.5".</summary>
    public static bool TryNumber(string s, out double d)
    {
        s = s.Trim().Replace(" ", "");
        if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^-?\d{1,3}(\.\d{3}){2,}$")) s = s.Replace(".", ""); // 1.234.567 (kiểu Việt)
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
        if (s.Contains(',') && s.Contains('.'))
        {
            var vn = s.LastIndexOf(',') > s.LastIndexOf('.');
            var t = vn ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }
        if (s.Contains(','))
        {
            var parts = s.Split(',');
            var t = parts.Length == 2 && parts[1].Length != 3 ? s.Replace(',', '.') : s.Replace(",", "");
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }
        return false;
    }
}
