using System.Globalization;
using Avalonia.Controls;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.SoKho;

namespace KhoLanh.App.Views;

/// <summary>1.504: mẫu cột phiếu NXT Bột/Sốt (sheet SoKhoMau, dùng chung với app cũ) — chuyển từ NXT Bột/Sốt › Cấu hình.
/// Đổi tên / ẩn / đổi chỗ cột của lưới phiếu nhập · xuất · chuyển, thêm cột phụ. Mã hàng luôn hiện.</summary>
public sealed partial class TrangMauView
{
    private const string SkChung = "chung";   // mã trong danh sách của mẫu chung (Loai = "")
    private const int CTen = 0, CKieu = 1, CRong = 2, CAn = 3, CKhoa = 4;
    private readonly GridModel _skModel = new();
    private SheetGrid _skGrid = null!;
    private ToolRow _skTools = null!;
    private readonly List<Button> _skEdit = new();
    private SkTemplate _skSrc = SkTemplate.Default();
    private readonly HashSet<string> _skRemoved = new();
    private static SoKhoService Sk => App.Services.SoKho;
    private string SkLoai => _id == SkChung ? "" : _id;

    private void BuildSk()
    {
        Button B(string t, Func<Task> click, string? tip = null) { var b = new Button { Content = t }; if (tip is not null) ToolTip.SetTip(b, tip); b.Click += async (_, _) => await click(); _skEdit.Add(b); return b; }
        Task Do(Action a) { a(); return Task.CompletedTask; }
        _skTools = new ToolRow();
        _skTools.Children.Add(B("+ Thêm cột phụ…", SkThem, "Cột phụ ghi vào sổ cái, xem ở tab Sổ cái"));
        _skTools.Children.Add(B("▲ Lên", () => Do(() => SkDoi(-1)))); _skTools.Children.Add(B("▼ Xuống", () => Do(() => SkDoi(1))));
        _skTools.Children.Add(B("Xóa cột đang chọn", SkXoa));
        _skTools.Children.Add(B("Về mẫu cơ bản", () => Do(() => { _skRemoved.Clear(); SkNap(SkTemplate.Default().Columns); Touched(); }), "Đưa bảng cột về như ban đầu (bấm Lưu mẫu mới ghi)"));
        _skTools.Children.Add(ToolRow.Gap());
        var save = B("Lưu mẫu", SkLuu); save.Classes.Add("primary"); _skTools.Children.Add(save);

        bool Khoa(int r, int c) => r < _skModel.RowCount && (c == CKieu && SkSan(r) || c == CAn && _skModel.Get(r, CKhoa) == "maHang");
        _skGrid = new SheetGrid(_skModel) { SpareRows = 0, ShowTotals = false, Filterable = false, CanEnlarge = false, RowChecks = false, AllowRowMove = true };
        _skModel.CellLocked = Khoa;
        _skGrid.CellBackground = (r, c) => Khoa(r, c) || r < _skModel.RowCount && SkAn(r) ? LockedBg : null;
        _skGrid.CellForeground = (r, c) => Khoa(r, c) || r < _skModel.RowCount && SkAn(r) ? LockedFg : null;
        _skGrid.SoftLockHit += () => Status("Cột dựng sẵn: chỉ đổi tên, độ rộng, ẩn / hiện. Muốn bỏ hẳn thì bấm «Xóa cột đang chọn».", warn: true);
        _skGrid.Suggest = (c, _) => (c == CKieu ? new[] { "Chữ", "Số", "Ngày" } : Array.Empty<string>()).Select(o => new SheetGrid.GridSuggestion(o, o, "")).ToList();
        _skModel.Changed += Touched;
    }

    private bool SkSan(int r) { var k = _skModel.Get(r, CKhoa); return SkTemplate.Builtin.Any(b => b.Key == k); }
    private bool SkAn(int r) => _skModel.Get(r, CKhoa) != "maHang" && _skModel.Get(r, CAn).Trim().Length > 0;

    private static List<(string, string, string)> SkDanhSach()
    {
        var all = Sk.DocMau();
        return SkLoais.Select(l =>
        {
            var rieng = SkTemplate.Rieng(all, l.Loai) is not null;
            return (l.Loai.Length == 0 ? SkChung : l.Loai, l.Ten, (l.Loai.Length == 0 ? "Có sẵn" : rieng ? "Mẫu riêng" : "Theo mẫu chung") + $" · {SkTemplate.For(all, l.Loai).Columns.Count(c => !c.Hidden)} cột");
        }).ToList();
    }

    private void SkHien(Nhom n, string id)
    {
        var all = Sk.DocMau(); var edit = Sk.CanEdit && App.Services.Session.CanViec("m3sk.cauhinh"); var loai = id == SkChung ? "" : id;
        var rieng = SkTemplate.Rieng(all, loai);
        _loading = true;
        try
        {
            _nhom = n; _mau = null; _skSrc = rieng ?? SkTemplate.For(all, loai);
            _skRemoved.Clear(); _skRemoved.UnionWith(_skSrc.Removed);
            _name.Text = SkLoais.First(l => l.Loai == loai).Ten; _name.IsReadOnly = true;
            SkNap(_skSrc.Columns);
            foreach (var b in _skEdit) b.IsVisible = edit;
            _kind.Text = (loai.Length == 0 ? "Dùng cho loại phiếu chưa có mẫu riêng" : rieng is not null ? "Mẫu riêng của loại phiếu này" : "Đang theo mẫu chung, lưu để tạo mẫu riêng") + (edit ? " · Ẩn: gõ x" : " · chỉ xem");
            DaHien(n, id, false, _skTools, _skGrid);
        }
        finally { _loading = false; }
    }

    private void SkNap(IEnumerable<SkCol> cols)
    {
        var edit = Sk.CanEdit && App.Services.Session.CanViec("m3sk.cauhinh"); var cu = _loading; _loading = true;
        try
        {
            _skModel.ReadOnly = false;
            _skModel.Load(new[] { new GridColumn("h", "Tên cột", 240), new GridColumn("t", "Kiểu", 90), new GridColumn("w", "Rộng", 70, "number"), new GridColumn("a", "Ẩn (gõ x)", 90), new GridColumn("k", "", 0) { ReadOnly = true } },
                cols.Select(c => new[] { c.Label, ColumnTable.TypeLabel(c.Type), Math.Round(c.W).ToString(CultureInfo.InvariantCulture), c.Hidden ? "x" : "", c.Key }));
            _skModel.ReadOnly = !edit; _skGrid.Refresh();
        }
        finally { _loading = cu; }
    }

    /// <summary>Đọc bảng thành danh sách cột: cột cũ giữ khóa + công thức, dòng tự chèn (chưa có khóa) = cột phụ mới.</summary>
    private List<SkCol> SkDoc()
    {
        var goc = _skSrc.Columns.Concat(SkTemplate.Builtin).GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        var dung = new HashSet<string>(goc.Keys.Concat(Sk.Templates.SelectMany(t => t.Columns).Select(c => c.Key)));
        for (var r = 0; r < _skModel.RowCount; r++) dung.Add(_skModel.Get(r, CKhoa));
        var o = new List<SkCol>();
        for (var r = 0; r < _skModel.RowCount; r++)
        {
            var k = _skModel.Get(r, CKhoa); var ten = _skModel.Get(r, CTen).Trim();
            if (o.Any(x => x.Key == k)) k = "";
            if (k.Length == 0) { if (ten.Length == 0) continue; k = SkTemplate.NewExtraKey(ten, dung); dung.Add(k); }
            var c = goc.TryGetValue(k, out var g) ? g.Clone() : new SkCol { Key = k, W = 140 };
            var san = SkTemplate.Builtin.Any(b => b.Key == k); c.Builtin = san;
            if (ten.Length > 0) c.Label = ten;
            if (!san) c.Type = ColumnTable.TypeKey(_skModel.Get(r, CKieu));
            c.Hidden = SkAn(r);
            if (SoKhoCore.ParseNum(_skModel.Get(r, CRong)) is { } w && w is >= 40 and <= 600) c.W = w;
            o.Add(c);
        }
        return o;
    }

    private void SkDoi(int d)
    {
        var r = _skGrid.Row; var n = r + d;
        if (r < 0 || r >= _skModel.RowCount || n < 0 || n >= _skModel.RowCount) return;
        var cols = SkDoc(); if (r >= cols.Count || n >= cols.Count) return;
        (cols[r], cols[n]) = (cols[n], cols[r]); SkNap(cols); _skGrid.Select(n, 0); Touched();
    }

    private async Task SkThem()
    {
        var name = await Ui.Prompt(this, "Tên cột phụ (VD: Số xe, Người giao):", "Thêm cột phụ");
        if (string.IsNullOrWhiteSpace(name)) return;
        var cols = SkDoc();
        cols.Add(new SkCol { Key = SkTemplate.NewExtraKey(name, cols.Select(c => c.Key).Concat(Sk.Templates.SelectMany(t => t.Columns).Select(c => c.Key))), Label = name.Trim(), Type = "text", W = 140 });
        SkNap(cols); _skGrid.Select(cols.Count - 1, 0); Touched();
    }

    private async Task SkXoa()
    {
        var cols = SkDoc(); var r = _skGrid.Row; if (r < 0 || r >= cols.Count) return; var c = cols[r];
        if (c.Key == "maHang") { await Ui.Message(this, "Không xóa được cột Mã hàng."); return; }
        if (!await Ui.Confirm(this, c.Builtin ? $"Xóa cột dựng sẵn \"{c.Label}\" khỏi mẫu? (Có thể thêm lại bằng \"Về mẫu cơ bản\".)" : $"Xóa cột phụ \"{c.Label}\"? Số liệu đã ghi trong sổ cái vẫn giữ.", yes: "Xóa cột")) return;
        cols.RemoveAt(r); if (c.Builtin) _skRemoved.Add(c.Key);
        SkNap(cols); Touched();
    }

    private async Task SkLuu()
    {
        var loai = SkLoai; var cols = SkDoc(); var bo = _skRemoved.ToList();
        if (!await Ui.Run(this, () => Sk.LuuMau(loai, cols, bo))) return;
        _dirty = false;
        Nap();
        SoKhoView.RaiseChanged();   // NXT Bột/Sốt đang mở (kể cả cửa sổ riêng) → lưới phiếu theo mẫu mới
        Status($"Đã lưu mẫu {DateTime.Now:HH:mm:ss}");
    }
}
