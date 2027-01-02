using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.542: bảng nhập nhớ THEO TÀI KHOẢN (đi theo tài khoản sang mọi máy) — thứ tự cột riêng («Thứ tự cột của tôi…») và chiều cao dòng.
/// Thứ tự cột chỉ đổi cách hiện: lưu trang vẫn ghi theo thứ tự chung của trang (<see cref="TheoTrang"/>), người khác mở vẫn thấy như cũ.
/// </summary>
public partial class EntryView
{
    /// <summary>Khóa cột theo thứ tự CỦA TRANG (thứ tự lưu).</summary>
    private List<string> _khoaTrang = new();
    private string _mauThuTu = "";
    private static string User => App.Services.Session.Username;

    private string KhoaThuTu(string mau) => ThuTuCot.Khoa(Svc.TenModule, mau);
    private List<string> ThuTuDaLuu(string mau) { try { return ThuTuCot.Doc(App.Services.UserPrefs.Get(User, KhoaThuTu(mau))); } catch { return new(); } }

    /// <summary>Cột + dòng theo thứ tự trang → theo thứ tự tài khoản này muốn thấy.</summary>
    private (List<GridColumn> Cols, IEnumerable<string[]> Rows) TheoManHinh(IEnumerable<GridColumn> cols, IEnumerable<string[]> rows)
    {
        var list = cols.ToList();
        _mauThuTu = _page?.Template ?? (_draft ? DraftTpl().Id : "");
        _khoaTrang = list.Select(c => c.Key).ToList();
        var ord = ThuTuCot.ThuTu(list.Select(c => c.Header).ToList(), ThuTuDaLuu(_mauThuTu));
        if (ThuTuCot.GiuNguyen(ord)) return (list, rows);
        return (ord.Select(i => list[i]).ToList(), rows.Select(r => ThuTuCot.Xep(r, ord)));
    }

    /// <summary>Thứ tự đang hiện → chỉ số theo trang (null = đang hiện đúng thứ tự trang). Cột đổi khác (thêm / bớt) → lấy thứ tự đang hiện làm thứ tự trang.</summary>
    private int[]? ThuTuHien()
    {
        var keys = PageCols.Select(c => c.Key).ToList();
        if (keys.SequenceEqual(_khoaTrang)) return null;
        if (keys.Count != _khoaTrang.Count || !new HashSet<string>(keys).SetEquals(_khoaTrang)) { _khoaTrang = keys; return null; }
        return keys.Select(k => _khoaTrang.IndexOf(k)).ToArray();
    }

    /// <summary>Cột + dòng theo thứ tự CỦA TRANG (để lưu / lưu mẫu / sửa cột).</summary>
    private (List<GridColumn> Cols, List<string[]> Rows) TheoTrang(List<GridColumn> cols, List<string[]> rows)
    {
        if (ThuTuHien() is not { } ord) return (cols, rows);
        var c2 = new GridColumn[cols.Count];
        for (var i = 0; i < ord.Length; i++) c2[ord[i]] = cols[i];
        return (c2.ToList(), rows.Select(r => ThuTuCot.Tra(r, ord)).ToList());
    }
    private List<GridColumn> CotTheoTrang => TheoTrang(PageCols, new()).Cols;

    /// <summary>Hộp «Thứ tự cột của tôi…»: Lên / Xuống / Về thứ tự của trang. Chỉ đổi cách tài khoản này thấy, không đổi trang.</summary>
    private async Task ThuTuCotDialog()
    {
        if (_page is null && !_draft) { await Ui.Message(this, "Chưa mở trang nào. Chọn trang ở ô «Trang» trước."); return; }
        var names = PageCols.Select(c => c.Header).ToList();
        var list = new ListBox { Height = 360, ItemsSource = names.ToList() };
        void Load(List<string> l, int sel) { list.ItemsSource = l; list.SelectedIndex = sel; }
        Load(names.ToList(), 0);
        List<string> Cur() => ((IEnumerable<string>)list.ItemsSource!).ToList();
        void Move(int d)
        {
            var l = Cur(); var i = list.SelectedIndex; var j = i + d;
            if (i < 0 || j < 0 || j >= l.Count) return;
            (l[i], l[j]) = (l[j], l[i]); Load(l, j);
        }
        var up = new Button { Content = "▲ Lên" }; up.Click += (_, _) => Move(-1);
        var down = new Button { Content = "▼ Xuống" }; down.Click += (_, _) => Move(1);
        var first = new Button { Content = "Lên đầu" }; first.Click += (_, _) => { var l = Cur(); var i = list.SelectedIndex; if (i <= 0) return; var x = l[i]; l.RemoveAt(i); l.Insert(0, x); Load(l, 0); };
        var last = new Button { Content = "Xuống cuối" }; last.Click += (_, _) => { var l = Cur(); var i = list.SelectedIndex; if (i < 0 || i >= l.Count - 1) return; var x = l[i]; l.RemoveAt(i); l.Add(x); Load(l, l.Count - 1); };
        var goc = new Button { Content = "Về thứ tự của trang", Classes = { "ghost" } };
        goc.Click += (_, _) => Load(CotTheoTrang.Select(c => c.Header).ToList(), 0);
        var side = new StackPanel { Spacing = 6, Margin = new Thickness(10, 0, 0, 0), Children = { up, down, first, last, goc } };
        foreach (var b in side.Children.OfType<Button>()) b.HorizontalAlignment = HorizontalAlignment.Stretch;
        var row = new DockPanel();
        DockPanel.SetDock(side, Dock.Right); row.Children.Add(side); row.Children.Add(list);
        var luu = new Button { Content = "Lưu", Classes = { "primary" }, IsDefault = true };
        var dong = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel { Spacing = 10, Children =
        {
            new TextBlock { Text = "Chọn cột rồi bấm Lên / Xuống. Thứ tự này chỉ đổi cách bạn thấy bảng (theo tài khoản, máy nào cũng vậy) cho mọi trang cùng mẫu; trang lưu vẫn giữ thứ tự chung, người khác mở vẫn thấy như cũ.", TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 480 },
            row,
            Ui.Buttons(dong, luu),
        } };
        var w = Ui.Dialog("Thứ tự cột của tôi", body, 520);
        var ok = false;
        luu.Click += (_, _) => { ok = true; w.Close(); };
        dong.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!ok) return;
        var moi = Cur();
        var laGoc = moi.SequenceEqual(CotTheoTrang.Select(c => c.Header));
        try { App.Services.UserPrefs.Set(User, KhoaThuTu(_mauThuTu), laGoc ? "" : ThuTuCot.Ghi(moi)); }
        catch (Exception ex) { await Ui.Message(this, Ui.Describe(ex)); return; }
        ApDungThuTu();
    }

    /// <summary>Nạp lại bảng theo thứ tự cột mới (giữ dữ liệu đang có, giữ trạng thái «chưa lưu»).</summary>
    private void ApDungThuTu()
    {
        var (cols, rows) = TheoTrang(PageCols, _model.Snapshot());
        var ro = _model.ReadOnly; var dirty = _dirty; var r = _grid.Row;
        _loading = true;
        try { LoadModel(cols, rows); }
        finally { _loading = false; }
        _model.ReadOnly = ro; _dirty = dirty;
        _grid.Refresh();
        _grid.Select(Math.Max(0, r), 0);
        SaveState.Text = dirty ? "Chưa lưu…" : SaveState.Text;
    }

    // ---------------------------------------------------------------- chiều cao dòng theo tài khoản

    private string KhoaCaoDong => ThuTuCot.KhoaCaoDong(Svc.TenModule);
    /// <summary>Lấy chiều cao dòng đã lưu của tài khoản + lưu khi người dùng đổi (menu «Chiều cao dòng…», thả chuột sau khi kéo viền, bấm đúp viền).</summary>
    private void InitCaoDong()
    {
        try { if (ThuTuCot.DocCao(App.Services.UserPrefs.Get(User, KhoaCaoDong)) is { } h) _grid.RowHeightOverride = h; } catch { }
        _grid.RowHeightChanged += () => { try { App.Services.UserPrefs.Set(User, KhoaCaoDong, ThuTuCot.GhiCao(_grid.RowHeightOverride)); } catch { } };
    }
}
