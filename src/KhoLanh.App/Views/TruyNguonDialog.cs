using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.TonKho;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.428 — cửa sổ «Chi tiết chênh lệch» dùng chung cho bảng Đối soát của Tồn kho An An và Tồn kho gửi (người dùng chọn: cửa sổ riêng).
/// Bấm đúp một dòng chênh lệch / nguyên nhân → mọi dòng Load Data gây lệch (không giới hạn số dòng), tìm theo chữ, xem từng dòng hoặc gộp theo
/// Tên hàng / theo bảng, và xuất Excel chi tiết (Tóm tắt + mỗi nguyên nhân một sheet).
/// </summary>
public static class TruyNguonDialog
{
    private static string Kg(double? v) => v is double x ? JsText.En(x, 2, 2) : "";
    private static string N(int v) => JsText.En(v, 0, 0);

    /// <param name="export">null = không có quyền xuất (nút ẩn).</param>
    public static async Task Show(Visual owner, TruyNguonLech.KetQua k, string key, string title, Func<Task>? export)
    {
        var rows = k.RowsOf(key);
        var n = k.Get(key);
        var head = new TextBlock { FontSize = 12.5, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        if (n is { ChuaRo: true })
            head.Text = Math.Abs(n.Kg) < 0.005 ? "Không có phần chênh lệch chưa rõ nguồn." : $"Còn {Kg(n.Kg)} kg chưa gắn được vào dòng nào (thường do làm tròn hoặc bảng có tồn quá nhỏ không được tính vào tổng).";
        else
            head.Text = rows.Count == 0 ? "Không có dòng nào gây lệch." : $"{N(rows.Count)} dòng · góp {(rows.Sum(r => r.Gop) is var s && s > 0 ? "+" : "")}{Kg(rows.Sum(r => r.Gop))} kg vào chênh lệch. Số «Dòng» là thứ tự dòng trong Load Data; kg có dấu + làm tổng các bảng lớn hơn, − làm nhỏ hơn.";
        var many = rows.Select(r => r.NguyenNhan).Distinct().Count() > 1;
        var q = new TextBox { Watermark = "Tìm mã, tên, " + k.LoHeader.ToLowerInvariant() + ", size, đặc tính…", Width = 260 };
        var mode = new ComboBox { ItemsSource = new[] { "Từng dòng", "Gộp theo Tên hàng", "Gộp theo bảng" }, SelectedIndex = 0, MinWidth = 170 };
        var m = new GridModel { ReadOnly = true };
        var g = new SheetGrid(m) { SpareRows = 0, Height = 440 };
        var info = new TextBlock { FontSize = 12, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };

        void Render()
        {
            var f = GridFilter.Fold(q.Text ?? "").Trim();
            var list = f.Length == 0 ? rows : rows.Where(r => GridFilter.Fold(string.Join(" ", r.Ma, r.Ten, r.Lo, r.Size, r.DacTinh, r.Thuoc, r.NguyenNhan)).Contains(f, StringComparison.Ordinal)).ToList();
            info.Text = $"{N(list.Count)} / {N(rows.Count)} dòng";
            if (mode.SelectedIndex is 1 or 2)
            {
                var by = TruyNguonLech.GopTheo(list, mode.SelectedIndex == 1 ? r => r.Ten : r => r.Thuoc);
                m.Load(new[] { new GridColumn("k", mode.SelectedIndex == 1 ? "Tên hàng" : "Thuộc bảng", 420), new GridColumn("n", "Số dòng", 90, "number"), new GridColumn("w", "Trọng lượng (kg)", 150, "number"), new GridColumn("g", "Góp vào chênh lệch (kg)", 180, "number") },
                    by.Select(x => new[] { x.Key, N(x.Count), Kg(x.TrongLuong), Kg(x.Kg) }));
            }
            else
            {
                var cols = new List<GridColumn>();
                if (many) cols.Add(new GridColumn("nn", "Nguyên nhân", 200));
                cols.AddRange(new[] { new GridColumn("so", "Dòng", 55), new GridColumn("ma", "Mã hàng", 150), new GridColumn("ten", "Tên hàng", 180), new GridColumn("lo", k.LoHeader, 105), new GridColumn("sz", "Size", 70),
                    new GridColumn("dt", "Đặc tính", 100), new GridColumn("th", "Thuộc bảng", 150), new GridColumn("g", "Góp vào lệch (kg)", 120, "number"), new GridColumn("w", "Trọng lượng (kg)", 115, "number") });
                m.Load(cols, list.Select(r => (many ? new[] { r.NguyenNhan } : Array.Empty<string>()).Concat(new[] { N(r.So), r.Ma, r.Ten, r.Lo, r.Size, r.DacTinh, r.Thuoc.Length == 0 ? "(không bảng nào)" : r.Thuoc, Kg(r.Gop), Kg(r.TrongLuong) }).ToArray()));
            }
            g.Refresh();
        }
        q.TextChanged += (_, _) => Render();
        mode.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, mode)) Render(); };
        Render();

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { q, mode, info } };
        var close = new Button { Content = "Đóng", IsCancel = true };
        var btns = new List<Button>();
        if (export is not null)
        {
            var x = new Button { Content = "⬇ Xuất chi tiết chênh lệch", Classes = { "ghost" } };
            ToolTip.SetTip(x, "Một file Excel: sheet Tóm tắt + mỗi nguyên nhân một sheet (mọi dòng gây lệch)");
            x.Click += async (_, _) => await export();
            btns.Add(x);
        }
        btns.Add(close);
        var body = new StackPanel { Spacing = 8, Children = { head, bar, new Border { BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1), Child = g }, Ui.Buttons(btns.ToArray()) } };
        var w = Ui.Dialog(title, body, 1320);
        close.Click += (_, _) => w.Close();
        await Ui.Show(owner, w);
    }
}
