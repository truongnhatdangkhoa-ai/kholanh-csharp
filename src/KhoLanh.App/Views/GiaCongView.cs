using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.GiaCong;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoKho;
using static KhoLanh.Core.GiaCong.GiaCongCore;
using static KhoLanh.App.Views.SoKhoView;

namespace KhoLanh.App.Views;

/// <summary>
/// GIA CÔNG LÀM THEO KIỂM KÊ (1.423, người dùng duyệt đề xuất 13/12/2026) — 3 tab Nhập · Xuất · Tồn, tồn riêng của Gia công nhập trên trang kiểu Excel
/// (database «gia-cong-nxt», mẫu Gia công: cột Kiểm kê + Loại + LSX + Hợp đồng), không đọc sống Tồn kho An An nữa:
/// Nhập = bảng nhập như «Nhập kiểm kê» (+ nút «Lấy từ Tồn kho An An…» điền sẵn dòng); Xuất = chỉ các dòng đã xuất, «Chọn dòng xuất…» ghi SL + Ngày + LSX vào trang
/// và sổ xuất, «Hoàn xuất», «Cho phép sửa»; Tồn = tồn theo ngày (số nhập − sổ xuất đến ngày đó), Sổ xuất, Định mức theo LSX. Dữ liệu 1.403 (database «gia-cong») giữ nguyên, không hiện.
/// </summary>
public sealed class GiaCongView : UserControl, IPage, IReloadOnShow, IUnsaved
{
    public string Title => "Gia công";
    public string Subtitle => "Nhập · xuất · tồn hàng gia công trên bảng kiểu Excel, xuất nguyên liệu theo LSX, theo dõi định mức.";

    internal static EntryService Gc => App.Services.GiaCongNhap;
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
    internal static event Action? Changed;
    internal static void RaiseChanged() => Changed?.Invoke();
    private readonly TabControl _tabs = new();
    private readonly EntryView _entry;
    private readonly XuatPanel _xuat;
    private readonly TonPanel _ton;
    private Snap _snap = Snap.Empty;
    private bool _loaded;
    private int _seq;
    public const int TNhap = 0, TXuat = 1, TTon = 2;
    public bool HasUnsaved => _entry.IsDirty || _xuat.HasEdits;
    public Task TuLuuAsync() => _entry.IsDirty ? _entry.FlushAsync() : Task.CompletedTask;
    /// <summary>Bảng nhập (tab Nhập) — ảnh chụp / kiểm thử.</summary>
    internal EntryView Entry => _entry;

    public GiaCongView()
    {
        _entry = EntryView.GiaCong();
        if (Gc.CanEdit) _entry.AddListButton(Btn("Lấy từ Tồn kho An An…", () => NapDialog.Show(this, _snap, _entry),
            "Tạo trang Gia công mới điền sẵn dòng nguyên liệu / thành phẩm đang có trong Tồn kho An An (cả bảng «Tôm Gia Công», theo LSX đã xuất, tích từng dòng hoặc dán danh sách mã)"));
        if (Gc.CanExport) _entry.AddBarButton(Btn("Báo cáo tồn…", async () =>
            {
                if (_entry.IsDirty) await _entry.FlushAsync();
                Snap? s = null;
                if (!await Ui.RunAsync(this, () => Task.Run(() => { s = ReadSnap(true); })) || s is null) return;
                await XuatBaoCao(this, GcNxt.TonAsOf(s.Pages, s.So, DateTime.Today), Nl, DateTime.Today);
            }, "Báo cáo tồn kho tôm gia công theo mẫu (sheet Tổng + Chi tiết + Xuất): nguyên liệu của MỌI trang Gia công, tồn đến hôm nay. Chọn ngày khác / lọc: tab Tồn"));
        if (Gc.CanEdit) _entry.AddBarButton(ToolRow.More(Btn("Điền INV còn trống", _entry.DienHopDong,
            "Điền ô INV còn trống của trang đang mở theo cột Hợp đồng ở Tồn theo vị trí (cùng Vị trí + Mã hàng). Không sửa ô đã có chữ, không đụng dòng đã xuất")));
        _xuat = new XuatPanel(this); _ton = new TonPanel();
        _tabs.Items.Add(new TabItem { Header = "Nhập", Content = _entry });
        _tabs.Items.Add(new TabItem { Header = "Xuất", Content = _xuat });
        _tabs.Items.Add(new TabItem { Header = "Tồn", Content = _ton });
        _tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, _tabs) || !_loaded) return;
            if (_tabs.SelectedIndex is TXuat or TTon) _ = Reload();
        };
        Content = _tabs;
        AttachedToVisualTree += async (_, _) =>
        {
            Changed -= OnChanged; Changed += OnChanged;
            LoadSrc();
            if (Ui.SkipReload(this) && _loaded) return;
            await Reload();
        };
        DetachedFromVisualTree += (_, _) => Changed -= OnChanged;
    }
    private void OnChanged() { _entry.ReopenCurrent(); _ = Reload(); }

    /// <summary>Đọc lại các trang + sổ xuất (luồng nền) rồi vẽ tab Xuất / Tồn. Trang đang sửa dở được lưu trước.</summary>
    internal async Task Reload()
    {
        var seq = ++_seq;
        if (_entry.IsDirty) await _entry.FlushAsync();
        Snap s;
        try { s = await Task.Run(() => ReadSnap(true)); }
        catch (Exception ex) { if (seq == _seq) _xuat.ShowError(ex.Message); return; }
        if (seq != _seq) return;
        _snap = s; _loaded = true;
        _xuat.Paint(s); _ton.Paint(s);
    }

    // ------------------------------------------------------------------ số liệu: các trang Gia công + sổ xuất

    internal sealed record Snap(List<(string Id, string Name, IReadOnlyList<GridColumn> Cols, List<string[]> Data)> Pages, List<GcRow> Rows, List<EntryService.SoItem> So)
    {
        public static readonly Snap Empty = new(new(), new(), new());
        /// <summary>Ô gốc (chữ đúng như trên trang) của dòng theo tên cột bỏ dấu.</summary>
        public string Cell(GcRow r, string folded)
        {
            var p = Pages.FirstOrDefault(x => x.Id == r.PageId); if (p.Data is null || r.Row >= p.Data.Count) return "";
            var c = -1; for (var i = 0; i < p.Cols.Count; i++) if (GridFilter.Fold(p.Cols[i].Header).Trim() == folded) { c = i; break; }
            return c >= 0 && c < p.Data[r.Row].Length ? (p.Data[r.Row][c] ?? "").Trim() : "";
        }
    }
    /// <summary>
    /// <paramref name="sync"/>: ghi vào sổ phần «Số lượng xuất» gõ thẳng trên trang ở tab Nhập (nguồn «Xác nhận xuất») trước khi đọc, để tồn theo ngày khớp trang.
    /// </summary>
    internal static Snap ReadSnap(bool sync)
    {
        var gc = Gc;
        if (sync && gc.CanEdit) { try { gc.SoDongBo(null, nguonTang: EntryService.NguonXacNhan); } catch (BusinessException) { } }
        var pages = gc.Pages(false).Where(KiemKeService.IsKkPage).OrderBy(p => p.Name, StringComparer.CurrentCulture)
            .Select(p => (p.Id, p.Name, (IReadOnlyList<GridColumn>)p.Columns, gc.Load(p))).ToList();
        var rows = pages.SelectMany(p => GcNxt.Rows(p.Id, p.Name, p.Item3, p.Item4)).ToList();
        return new Snap(pages, rows, gc.SoList());
    }

    // ------------------------------------------------------------------ nguồn «Lấy từ Tồn kho An An»: Tồn vị trí + Load Data — đọc ngầm, giữ 2 phút

    internal static Dictionary<string, GcLive> Live = new();
    /// <summary>Khóa (mã · đặc tính · hợp đồng) của các dòng Tồn kho An An › Phân loại › «Tôm Gia Công».</summary>
    internal static HashSet<string> TomGcKeys = new();
    internal static bool SrcLoaded;
    private static DateTime _srcAt;
    internal static void LoadSrc(bool force = false)
    {
        if (!force && SrcLoaded && (DateTime.Now - _srcAt).TotalMinutes < 2) return;
        _srcAt = DateTime.Now;
        var s = App.Services;
        Task.Run(() =>
        {
            try
            {
                var data = new Core.TimNhanh.GsService(s).Build();
                var live = GiaCongCore.Live(GcNguon.Build(data.Rows));
                var tgc = new HashSet<string>(StringComparer.Ordinal);
                if (s.Session.Can("m1", Core.Models.Perm.View))
                {
                    var an = s.AnAn; if (!an.Loaded) an.Load(); var D = an.D;
                    int cMa = D.Col("Mã hàng"), cDt = D.Col("Đặc tính"), cHd = D.Col("Hợp đồng");
                    if (cMa >= 0) foreach (var i in D.BaseRows("tomgc")) tgc.Add(KeyOf(Core.ViTri.ViTriService.ShortCode(D.Cell(i, cMa)), D.Cell(i, cDt), D.Cell(i, cHd)));
                }
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { Live = live; TomGcKeys = tgc; SrcLoaded = true; });
            }
            catch { Avalonia.Threading.Dispatcher.UIThread.Post(() => SrcLoaded = true); }
        });
    }
    private static string VtShort(string? vt)
    {
        var p = (vt ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries);
        return p.Length <= 2 ? string.Join(", ", p) : string.Join(", ", p.Take(2)) + $" +{p.Length - 2}";
    }

    private static string N(double v) => F(v, 2);
    private static TextBlock Muted(string t) => new() { Text = t, FontSize = 12, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };
    private static TextBlock SumText() => new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    private static bool Hit(string q, params string[] parts) => q.Length == 0 || Core.ChungTu.ChungTuService.StripAccents(string.Join(" ", parts)).Contains(q);
    private static string Q(TextBox t) => Core.ChungTu.ChungTuService.StripAccents((t.Text ?? "").Trim());
    private static ComboBox LoaiBox(bool all = true)
    {
        var b = new ComboBox { Width = 135, VerticalAlignment = VerticalAlignment.Center };
        b.ItemsSource = all ? new[] { "Mọi loại", GcNxt.LoaiNl, GcNxt.LoaiTp } : new[] { GcNxt.LoaiNl, GcNxt.LoaiTp };
        b.SelectedIndex = 0; return b;
    }
    /// <summary>Loại đang chọn: null = mọi loại.</summary>
    private static string? LoaiOf(ComboBox b) => (b.SelectedItem as string) switch { GcNxt.LoaiNl => Nl, GcNxt.LoaiTp => Tp, _ => null };
    private static string Dm(DateTime d) => d.ToString("dd/MM/yyyy", Ic);
    private static bool InDay(string ngay, CalendarDatePicker from, CalendarDatePicker to) =>
        !GcNxt.ParseDay(ngay, out var d) || (d.Date >= (from.SelectedDate ?? DateTime.MinValue).Date && d.Date <= (to.SelectedDate ?? DateTime.MaxValue).Date);

    private static DockPanel Page(Control bar, Control? note, Control body)
    {
        var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        if (note is not null) { DockPanel.SetDock(note, Dock.Bottom); note.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(note); }
        root.Children.Add(body); return root;
    }

    private static async Task Export(Control top, GridModel m, string name)
    {
        var p = await SaveXlsx(top, name + "_" + DateTime.Today.ToString("yyyy-MM-dd", Ic)); if (p is null) return;
        var head = m.Columns.Where(c => c.Width > 0).Select(c => c.Header).ToList();
        var idx = m.Columns.Select((c, i) => (c, i)).Where(x => x.c.Width > 0).Select(x => x.i).ToList();
        var rows = Enumerable.Range(0, m.RowCount).Select(r => idx.Select(i => (object?)(m.Columns[i].Type == "number" && ParseNum(m.Get(r, i)) is { } d ? d : m.Get(r, i))).ToArray()).ToList();
        if (await Ui.RunNen(top, () => SoKhoService.ExportTable("Gia cong", head, rows, p))) Ui.Exported(top, p);
    }

    /// <summary>1.475: file «Báo cáo tồn kho tôm gia công» theo mẫu người dùng gửi (<see cref="GcBaoCaoXlsx"/>).</summary>
    private static async Task XuatBaoCao(Control top, List<GcRow> rows, string loai, DateTime day)
    {
        rows = rows.Where(r => r.Loai == loai).ToList();
        if (rows.Count == 0) { await Ui.Message(top, $"Không có dòng {GcNxt.LoaiText(loai).ToLowerInvariant()} nào đến ngày {Dm(day)} để xuất báo cáo."); return; }
        var p = await SaveXlsx(top, "BaoCao_TonGiaCong_" + day.ToString("yyyy-MM-dd", Ic)); if (p is null) return;
        if (!await Ui.RunNen(top, () => GcBaoCaoXlsx.Save(p, rows, loai, day))) return;
        Ui.Exported(top, p);
        var n = rows.Count(r => r.Hd.Trim().Length == 0);
        if (n > 0) Ui.Notify(top, "Báo cáo Gia công", $"{n} dòng chưa có INV: tab Nhập › ⋯ Thêm › «Điền INV còn trống».", Avalonia.Controls.Notifications.NotificationType.Warning, seconds: 8);
    }

    // ================================================================== NHẬP: «Lấy từ Tồn kho An An…» → trang mới điền sẵn

    private static class NapDialog
    {
        public static async Task Show(Control owner, Snap snap, EntryView entry)
        {
            LoadSrc();
            if (!SrcLoaded) { await Ui.Message(owner, "Đang đọc Tồn kho An An, thử lại sau vài giây."); return; }
            if (Live.Count == 0) { await Ui.Message(owner, "Tồn kho An An chưa có dòng nào còn tồn (hoặc tài khoản không có quyền xem Tồn kho An An / Tồn vị trí)."); return; }
            var all = Live.Values.OrderBy(l => l.Ma, StringComparer.Ordinal).ThenBy(l => l.Hd, StringComparer.Ordinal).ToList();
            var loaiBox = LoaiBox(all: false);
            string Loai() => LoaiOf(loaiBox) ?? Nl;
            HashSet<string> Have() => snap.Rows.Where(r => r.Loai == Loai()).Select(r => KeyOf(r.Ma, r.Dt, r.Hd)).ToHashSet(StringComparer.Ordinal);

            // 1) nhanh: cả bảng «Tôm Gia Công» (NL) / theo LSX đã xuất (TP)
            var quickTxt = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
            var quickCount = new TextBlock { FontWeight = FontWeight.SemiBold };
            var qm = new GridModel { ReadOnly = true }; var qg = new SheetGrid(qm) { SpareRows = 0, Height = 220, EmptyText = "Không có dòng mới (dòng đã có trên trang Gia công cùng loại được bỏ qua)." };
            List<GcLive> quick = new();
            var p1 = new StackPanel { Spacing = 8 }; p1.Children.Add(quickTxt); p1.Children.Add(quickCount); p1.Children.Add(Framed(qg));

            // 2) tích từng dòng
            var q = new TextBox { Watermark = "Tìm mã / tên / size / đặc tính / INV / vị trí…" };
            var tm = new GridModel { ReadOnly = true }; var tg = new SheetGrid(tm) { SpareRows = 0, Height = 260, RowChecks = true, EmptyText = "Không có dòng nào khớp." };
            List<GcLive> tShown = new();
            void PaintT() { var s = Q(q); tShown = all.Where(l => Hit(s, l.Ma, l.Ten, l.Size, l.Dt, l.Hd, l.Vt)).Take(800).ToList(); LoadRows(tm, tShown, Have()); tg.Refresh(); }
            q.TextChanged += (_, _) => PaintT();
            var p2 = new StackPanel { Spacing = 8 }; p2.Children.Add(q); p2.Children.Add(Framed(tg));
            p2.Children.Add(Muted("Tích ô đầu dòng (hoặc bôi đen nhiều dòng) rồi bấm «Tạo trang». Dòng ghi «đã có» được bỏ qua."));

            // 3) dán danh sách mã
            var paste = new TextBox { AcceptsReturn = true, Height = 150, FontFamily = new FontFamily("Consolas, monospace"), Watermark = "1100235\tGC-118\n1100236" };
            var pmsg = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
            List<GcLive> pFound = new();
            void PaintP()
            {
                var (f, miss) = ParsePaste(paste.Text, Live); pFound = f; var have = Have();
                var neu = f.Count(l => !have.Contains(l.Key));
                pmsg.Text = (paste.Text ?? "").Trim().Length == 0 ? "" : $"Nhận {f.Count} dòng tồn An An ({neu} dòng mới)" + (miss.Count > 0 ? $" · không thấy trong tồn An An: {string.Join(", ", miss.Take(10))}{(miss.Count > 10 ? "…" : "")}" : "");
                pmsg.Foreground = miss.Count > 0 ? AppTheme.Brush("#9A5B00") : AppTheme.Brush("#5D6B78");
            }
            paste.TextChanged += (_, _) => PaintP();
            var p3 = new StackPanel { Spacing = 8 };
            p3.Children.Add(Muted("Dán cột Mã hàng chép từ Excel; thêm cột INV = Hợp đồng (và cột Đặc tính) nếu cùng mã có nhiều dòng. Mã không có trong tồn An An báo riêng, không tự đoán."));
            p3.Children.Add(paste); p3.Children.Add(pmsg);

            var modes = new TabControl();
            var quickTab = new TabItem { Content = p1 };
            modes.Items.Add(quickTab);
            modes.Items.Add(new TabItem { Header = "Tích từng dòng", Content = p2 });
            modes.Items.Add(new TabItem { Header = "Dán danh sách mã", Content = p3 });
            void PaintQ()
            {
                var isTp = Loai() == Tp; var have = Have();
                quick = (isTp ? GcNxt.GoiYTp(Live, snap.Rows) : all.Where(l => TomGcKeys.Contains(l.Key)).ToList()).Where(l => !have.Contains(l.Key)).ToList();
                var lsxs = snap.Rows.Where(r => r.Loai == Nl && r.DaXuat && r.Lsx.Length > 0).Select(r => r.Lsx).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
                quickTab.Header = isTp ? "Theo LSX đã xuất" : "Cả bảng «Tôm Gia Công»";
                quickTxt.Text = isTp
                    ? $"Lấy mọi dòng Tồn kho An An có Hợp đồng trùng 1 LSX đã xuất nguyên liệu ({(lsxs.Count > 0 ? string.Join(", ", lsxs.Take(12)) : "chưa xuất LSX nào")}). Dòng không phải thành phẩm thì xóa trên trang sau khi tạo."
                    : $"Lấy mọi dòng mà Tồn kho An An › Phân loại đang xếp vào bảng «Tôm Gia Công» (bảng đó hiện có {TomGcKeys.Count} dòng). Nhanh nhất khi Phân loại đã đúng.";
                quickCount.Text = $"Sẽ điền {quick.Count} dòng:";
                LoadRows(qm, quick, have); qg.Refresh();
                PaintT(); PaintP();
            }
            loaiBox.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, loaiBox)) PaintQ(); };
            PaintQ();
            if (quick.Count == 0) modes.SelectedIndex = 1;

            var ok = new Button { Content = "Tạo trang", Classes = { "primary" }, IsDefault = true };
            var close = new Button { Content = "Đóng", IsCancel = true };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            top.Children.Add(Lb("Điền vào cột Loại:")); top.Children.Add(loaiBox);
            top.Children.Add(Muted("Số lượng = kiện đang tồn, Trọng lượng = kg / kiện, Ngày nhập = hôm nay; sửa lại trên trang nếu cần."));
            var body = new StackPanel { Spacing = 6 }; body.Children.Add(top); body.Children.Add(modes); body.Children.Add(Ui.Buttons(close, ok));
            var w = Ui.Dialog("Lấy từ Tồn kho An An vào trang Gia công", body, 880);
            close.Click += (_, _) => w.Close();
            ok.Click += async (_, _) =>
            {
                var pick = modes.SelectedIndex switch
                {
                    0 => quick,
                    1 => tg.PickedRows.Where(r => r >= 0 && r < tShown.Count).Select(r => tShown[r]).ToList(),
                    _ => pFound,
                };
                var have = Have(); var loai = Loai();
                var add = pick.Where(l => !have.Contains(l.Key)).ToList();
                if (add.Count == 0) { await Ui.Message(w, modes.SelectedIndex == 1 ? "Chưa chọn dòng mới nào." : "Không có dòng mới (dòng đã có trên trang Gia công cùng loại được bỏ qua)."); return; }
                EntryService.PageInfo? page = null; var n = 0;
                var ten = $"Gia công {(loai == Tp ? "thành phẩm" : "nguyên liệu")} {DateTime.Now:dd/MM/yyyy HH:mm}";
                if (!await Ui.RunAsync(w, () => Task.Run(() =>
                {
                    var tpl = Gc.Templates().FirstOrDefault(t => t.Id == "gia-cong") ?? EntryService.GiaCongTpl;
                    var p = Gc.Create(ten, tpl);
                    var rows = GcNxt.RowsFromSrc(add, loai, p.Columns, DateTime.Today);
                    n = rows.Count;
                    page = Gc.Save(p, p.Columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());
                }))) return;
                w.Close();
                if (page is not null) await entry.OpenPageById(page.Id);
                Ui.Notify(owner, "Gia công", $"Đã tạo trang «{ten}» với {n} dòng từ Tồn kho An An.", Avalonia.Controls.Notifications.NotificationType.Success, seconds: 5);
            };
            await Ui.Show(owner, w);
        }

        private static void LoadRows(GridModel m, IReadOnlyList<GcLive> rows, HashSet<string> have) =>
            m.Load(new[]
            {
                new GridColumn("ma", "Mã hàng", 115), new GridColumn("ten", "Tên hàng", 190), new GridColumn("size", "Size", 65), new GridColumn("dt", "Đặc tính", 95),
                new GridColumn("hd", EntryService.GcInv, 90), new GridColumn("vt", "Vị trí", 100), new GridColumn("tk", "Tồn (kiện)", 75, "number"), new GridColumn("tg", "Tồn (kg)", 90, "number"),
                new GridColumn("x", "", 60),
            }, rows.Select(l => new[] { l.Ma, l.Ten, l.Size, l.Dt, l.Hd, VtShort(l.Vt), F(l.Kien, 2), F(l.Kg, 2), have.Contains(l.Key) ? "đã có" : "" }));
    }

    // ================================================================== XUẤT: chỉ các dòng đã xuất

    private sealed class XuatPanel : UserControl
    {
        private readonly GiaCongView _host;
        private readonly ComboBox _loai = LoaiBox(), _lsx = new() { Width = 160, VerticalAlignment = VerticalAlignment.Center };
        private readonly CalendarDatePicker _from = Date(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-2)), _to = Date();
        private readonly TextBox _q = new() { Width = 200, Watermark = "Tìm mã / vị trí / INV / trang…" };
        private readonly GridModel _m = new() { ReadOnly = true }; private readonly SheetGrid _g;
        private readonly TextBlock _sum = SumText();
        private readonly TextBlock _msg = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        private readonly CheckBox _edit = new() { Content = "Cho phép sửa", VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _luu;
        private Snap _s = Snap.Empty;
        private List<GcRow> _shown = new();
        private List<string[]> _base = new();
        private List<string> _lsxs = new();
        private bool _busy;
        private const int CNgay = 0, CLsx = 1, CSl = 7;
        internal bool HasEdits => _edit.IsChecked == true && Diffs().Count > 0;

        public XuatPanel(GiaCongView host)
        {
            _host = host;
            _g = new SheetGrid(_m) { SpareRows = 0, RowChecks = true, MinRows = 8, EmptyText = "Chưa có dòng nào đã xuất trong khoảng ngày này. Bấm «Chọn dòng xuất…»." };
            _g.CellBackground = (r, c) => Dirty(r, c) ? AppTheme.Brush("#DCEAFB") : null;
            _g.RowMarkTip = r => r >= 0 && r < _shown.Count ? $"Đã xuất từ trang «{_shown[r].PageName}» dòng {_shown[r].Row + 1} — chọn dòng › «Hoàn xuất» để mở" : null;
            _g.DoubleTapped += async (_, _) => { if (_edit.IsChecked == true || _g.Row < 0 || _g.Row >= _shown.Count) return; Ui.MoTab(_host._tabs, TNhap); await _host._entry.OpenPageById(_shown[_g.Row].PageId); };
            foreach (var b in new[] { _loai, _lsx }) b.SelectionChanged += (_, e) => { if (!_busy && ReferenceEquals(e.Source, b)) PaintRows(); };
            _from.SelectedDateChanged += (_, _) => PaintRows(); _to.SelectedDateChanged += (_, _) => PaintRows(); _q.TextChanged += (_, _) => PaintRows();
            _m.Changed += () => { if (!_busy) EditState(); };
            _edit.IsCheckedChanged += (_, _) => { if (!_busy) PaintRows(); };
            ToolTip.SetTip(_edit, "Tích để sửa thẳng Ngày xuất · LSX · Số lượng xuất của dòng đã xuất (không cần Hoàn xuất rồi xuất lại). Ô đã sửa tô xanh; bấm «Lưu» và nhập lý do.");
            _luu = Btn("Lưu", Luu, "Ghi các ô đã sửa về trang Gia công (bắt buộc lý do, ghi nhật ký + sổ xuất)", primary: true); _luu.IsVisible = false;
            var bar = new ToolRow();
            bar.Children.Add(_loai); bar.Children.Add(_lsx); bar.Children.Add(Lb("Ngày xuất từ")); bar.Children.Add(_from); bar.Children.Add(Lb("đến")); bar.Children.Add(_to); bar.Children.Add(_q);
            bar.Children.Add(_sum); bar.Children.Add(ToolRow.Gap());
            if (Gc.CanEdit)
            {
                bar.Children.Add(_edit); bar.Children.Add(_luu);
                bar.Children.Add(ToolRow.More(Btn("↩ Hoàn xuất…", Hoan, "Chọn (tích hoặc bôi đen) các dòng rồi bấm — xóa SL xuất + Ngày xuất trên trang, bắt buộc nhập lý do")));
            }
            if (Gc.CanExport) bar.Children.Add(ToolRow.More(Btn("Xuất Excel", () => Export(this, _m, "Xuat_GiaCong"))));
            if (Gc.CanEdit) bar.Children.Add(Btn("➕ Chọn dòng xuất…", Pick, "Tích dòng đang tồn, gõ SL xuất, chọn Ngày xuất và LSX → ghi vào trang Gia công và sổ xuất", primary: true));
            var note = new StackPanel { Spacing = 4 };
            note.Children.Add(Muted("Chỉ hiện dòng đã xuất (Số lượng xuất > 0) của các trang Gia công. Xuất một phần thì trang tự tách dòng còn lại. Nguyên liệu xuất ghi LSX để tính định mức ở tab Tồn. Bấm đúp dòng để mở trang."));
            note.Children.Add(_msg);
            Content = Page(bar, note, Framed(_g));
        }

        public void ShowError(string m) { _msg.Foreground = AppTheme.Danger; _msg.Text = m; }

        public void Paint(Snap s)
        {
            if (HasEdits) { _s = s; return; }   // giữ ô đang sửa dở
            _s = s;
            var cur = _lsx.SelectedIndex > 0 && _lsx.SelectedIndex <= _lsxs.Count ? _lsxs[_lsx.SelectedIndex - 1] : null;
            _busy = true;
            try
            {
                _lsxs = s.Rows.Where(r => r.DaXuat).Select(r => r.LsxDm).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
                _lsx.ItemsSource = new[] { "Mọi LSX" }.Concat(_lsxs).ToList();
                _lsx.SelectedIndex = cur is not null && _lsxs.FindIndex(x => string.Equals(x, cur, StringComparison.OrdinalIgnoreCase)) is var i && i >= 0 ? i + 1 : 0;
            }
            finally { _busy = false; }
            PaintRows();
        }

        private void PaintRows()
        {
            if (_busy) return;
            var loai = LoaiOf(_loai); var q = Q(_q);
            var lsx = _lsx.SelectedIndex > 0 && _lsx.SelectedIndex <= _lsxs.Count ? _lsxs[_lsx.SelectedIndex - 1] : null;
            _shown = _s.Rows.Where(r => r.DaXuat && (loai is null || r.Loai == loai) && (lsx is null || string.Equals(r.LsxDm, lsx, StringComparison.OrdinalIgnoreCase))
                    && InDay(r.NgayXuat, _from, _to) && Hit(q, r.Ma, r.Vt, r.Hd, r.Lsx, r.Lo, r.Dt, r.Ghi, r.PageName))
                .OrderByDescending(r => GcNxt.ParseDay(r.NgayXuat, out var d) ? d : DateTime.MinValue).ThenBy(r => r.PageName, StringComparer.CurrentCulture).ThenBy(r => r.Row).ToList();
            var ed = _edit.IsChecked == true;
            var cols = new List<GridColumn>
            {
                new("nx", "Ngày xuất", 95, "date") { ReadOnly = !ed }, new("lsx", "LSX", 105) { ReadOnly = !ed }, new("loai", "Loại", 95) { ReadOnly = true },
                new("vt", "Vị trí", 90) { ReadOnly = true }, new("ma", "Mã hàng", 150) { ReadOnly = true }, new("size", "Size", 70) { ReadOnly = true },
                new("tl", "Trọng lượng", 90, "number") { ReadOnly = true }, new("sl", "SL xuất", 85, "number") { ReadOnly = !ed }, new("kg", "Net xuất (kg)", 105, "number") { ReadOnly = true },
                new("hd", EntryService.GcInv, 95) { ReadOnly = true }, new("lo", "Lô", 80) { ReadOnly = true }, new("dt", "Đặc tính", 95) { ReadOnly = true },
                new("gc", "Ghi chú", 150) { ReadOnly = true }, new("tr", "Trang", 170) { ReadOnly = true },
            };
            _busy = true;
            try
            {
                _base = _shown.Select(r => new[] { _s.Cell(r, "ngay xuat"), _s.Cell(r, "lsx"), GcNxt.LoaiText(r.Loai), r.Vt, r.Ma, r.Size, GcNxt.F(r.Tl), _s.Cell(r, "so luong xuat"), GcNxt.F(r.KgXuat),
                    r.Hd, r.Lo, r.Dt, r.Ghi, r.PageName }).ToList();
                _m.Load(cols, _base.Select(x => (string[])x.Clone()));
                _m.ReadOnly = !ed;
            }
            finally { _busy = false; }
            _g.Refresh();
            _sum.Text = $"  {_shown.Count} dòng · {F(_shown.Sum(r => r.Xuat), 2)} kiện · {N(_shown.Sum(r => r.KgXuat))} kg";
            EditState();
        }

        private bool Dirty(int r, int c) => _edit.IsChecked == true && c is CNgay or CLsx or CSl && r >= 0 && r < _base.Count && r < _m.RowCount && _m.Get(r, c).Trim() != _base[r][c].Trim();
        private List<int> Diffs() => Enumerable.Range(0, Math.Min(_base.Count, _m.RowCount)).Where(r => Dirty(r, CNgay) || Dirty(r, CLsx) || Dirty(r, CSl)).ToList();
        private void EditState() { var n = _edit.IsChecked == true ? Diffs().Count : 0; _luu.IsVisible = _edit.IsChecked == true; _luu.IsEnabled = n > 0; _luu.Content = n > 0 ? $"Lưu ({n} dòng)" : "Lưu"; }

        private async Task Luu()
        {
            var rows = Diffs(); if (rows.Count == 0) return;
            var why = await Ui.Prompt(this, $"Sửa {rows.Count} dòng đã xuất. Nhập lý do (ghi vào nhật ký):", "Sửa dòng đã xuất");
            if (why is null) return;
            if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do."); return; }
            var lsx = rows.Where(r => Dirty(r, CLsx)).Select(r => new EntryService.OEdit(_shown[r].PageId, _shown[r].Row, "LSX", _base[r][CLsx], _m.Get(r, CLsx))).ToList();
            var xs = rows.Where(r => Dirty(r, CNgay) || Dirty(r, CSl)).Select(r => new EntryService.XuatEdit(_shown[r].PageId, _shown[r].Row, _base[r][CSl], _base[r][CNgay], _m.Get(r, CSl), _m.Get(r, CNgay))).ToList();
            var conflicts = new List<string>(); var n = 0;
            if (!await Ui.RunAsync(this, () => Task.Run(() =>
            {
                if (lsx.Count > 0) { var a = Gc.SuaO(lsx, why); n += a.Cells; conflicts.AddRange(a.Conflicts); }   // trước: sửa SL có thể tách dòng
                if (xs.Count > 0) { var b = Gc.SuaXuat(xs, why); n += b.Rows; conflicts.AddRange(b.Conflicts); }
            }))) return;
            _busy = true; _edit.IsChecked = false; _busy = false;
            _msg.Foreground = conflicts.Count > 0 ? AppTheme.Brush("#9A5B00") : AppTheme.Brush("#1E7B4A");
            _msg.Text = $"✓ Đã sửa {n} chỗ." + (conflicts.Count > 0 ? " Bỏ qua: " + string.Join("; ", conflicts.Take(6)) + (conflicts.Count > 6 ? "…" : "") : "");
            RaiseChanged();
        }

        private async Task Hoan()
        {
            var p = _g.PickedRows.Where(r => r >= 0 && r < _shown.Count).Select(r => _shown[r]).ToList();
            if (p.Count == 0) { await Ui.Message(this, "Chọn (tích hoặc bôi đen) các dòng đã xuất rồi bấm «Hoàn xuất».", "Hoàn xuất"); return; }
            var why = await Ui.Prompt(this, $"Hoàn xuất {p.Count} dòng: xóa Số lượng xuất và Ngày xuất trên trang Gia công, sổ xuất ghi dòng trừ lại.\nNhập lý do (ghi vào nhật ký):", "Hoàn xuất");
            if (why is null) return;
            if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do hoàn xuất.", "Hoàn xuất"); return; }
            if (_host._entry.IsDirty) await _host._entry.FlushAsync();
            var n = 0;
            if (!await Ui.RunAsync(this, () => Task.Run(() => { n = Gc.HoanXuat(p.Select(r => (r.PageId, r.Row)), why); }))) return;
            _msg.Foreground = AppTheme.Brush("#1E7B4A"); _msg.Text = $"✓ Đã hoàn xuất {n} dòng.";
            RaiseChanged();
        }

        // ------------------------------------------------------------ «Chọn dòng xuất…»
        private async Task Pick()
        {
            if (_host._entry.IsDirty) await _host._entry.FlushAsync();
            Snap s;
            try { s = await Task.Run(() => ReadSnap(true)); } catch (Exception ex) { await Ui.Message(this, ex.Message); return; }
            var ton = s.Rows.Where(r => !r.DaXuat && r.Sl > 1e-9).ToList();
            if (ton.Count == 0) { await Ui.Message(this, "Chưa có dòng nào đang tồn trên các trang Gia công. Nhập ở tab «Nhập» trước."); return; }
            var loai = LoaiBox(); loai.SelectedIndex = 1;
            var q = new TextBox { Width = 240, Watermark = "Tìm mã / vị trí / INV / LSX / trang…" };
            var ngay = Date();
            var lsxs = s.Rows.Select(r => r.LsxDm).Concat(s.Rows.Select(r => r.Hd)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var lsx = new AutoCompleteBox { Width = 160, Watermark = "vd LSX 25-118", FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0, ItemsSource = lsxs };
            var m = new GridModel(); var g = new SheetGrid(m) { SpareRows = 0, Height = 380, RowChecks = true, EmptyText = "Không có dòng nào khớp." };
            var sum = SumText(); var msg = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            List<GcRow> shown = new(); const int cSl = 9;
            var typed = new Dictionary<(string, int), string>();
            var filling = false;
            void Keep() { if (filling) return; for (var r = 0; r < shown.Count && r < m.RowCount; r++) { var v = m.Get(r, cSl).Trim(); var k = (shown[r].PageId, shown[r].Row); if (v.Length > 0) typed[k] = v; else typed.Remove(k); } }
            void Total()
            {
                var d = Draft(out _);
                sum.Text = d.Count == 0 ? "" : $"  Đang chọn {d.Count} dòng · {F(d.Sum(x => x.Q), 2)} kiện · {N(d.Sum(x => x.Q * x.R.Tl))} kg";
            }
            void Paint()
            {
                Keep();
                var lo = LoaiOf(loai); var qq = Q(q);
                shown = ton.Where(r => (lo is null || r.Loai == lo) && Hit(qq, r.Ma, r.Vt, r.Hd, r.Lsx, r.Lo, r.Dt, r.Ghi, r.PageName))
                    .OrderBy(r => r.PageName, StringComparer.CurrentCulture).ThenBy(r => r.Row).ToList();
                filling = true;
                try
                {
                    m.Load(new List<GridColumn>
                    {
                        new("loai", "Loại", 95) { ReadOnly = true }, new("vt", "Vị trí", 85) { ReadOnly = true }, new("ma", "Mã hàng", 150) { ReadOnly = true },
                        new("size", "Size", 65) { ReadOnly = true }, new("tl", "Trọng lượng", 85, "number") { ReadOnly = true }, new("sl", "Số lượng", 80, "number") { ReadOnly = true },
                        new("hd", EntryService.GcInv, 90) { ReadOnly = true }, new("lsx", "LSX", 95) { ReadOnly = true }, new("tr", "Trang", 160) { ReadOnly = true },
                        new("x", "SL xuất", 80, "number"), new("kg", "Net xuất (kg)", 100, "number") { ReadOnly = true },
                    }, shown.Select(r => new[] { GcNxt.LoaiText(r.Loai), r.Vt, r.Ma, r.Size, GcNxt.F(r.Tl), GcNxt.F(r.Sl), r.Hd, r.Lsx, r.PageName, typed.GetValueOrDefault((r.PageId, r.Row), ""), "" }));
                }
                finally { filling = false; }
                g.CheckCol = cSl; g.Refresh(); Total();
            }
            List<(GcRow R, double Q, string Text)> Draft(out List<string> errs)
            {
                Keep(); errs = new();
                var o = new List<(GcRow, double, string)>();
                foreach (var r in ton)
                {
                    if (!typed.TryGetValue((r.PageId, r.Row), out var v)) continue;
                    if (ParseNum(v) is not { } k || k < 0) { errs.Add($"{r.PageName} dòng {r.Row + 1}: SL xuất «{v}» không đọc được."); continue; }
                    if (k <= 0) continue;
                    if (k > r.Sl + 1e-9) { errs.Add($"{r.PageName} dòng {r.Row + 1} ({r.Ma}): SL xuất {GcNxt.F(k)} lớn hơn Số lượng {GcNxt.F(r.Sl)}."); continue; }
                    o.Add((r, k, GcNxt.F(k)));
                }
                return o;
            }
            g.Display = (r, c, v) => c == cSl + 1 && r >= 0 && r < shown.Count && ParseNum(m.Get(r, cSl)) is { } k && k > 0 ? N(k * shown[r].Tl) : v;
            g.CheckFill = r => r >= 0 && r < shown.Count ? GcNxt.F(shown[r].Sl) : "";
            m.Changed += () => { if (!filling) Total(); };
            loai.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, loai)) Paint(); };
            q.TextChanged += (_, _) => Paint();
            Paint();

            var top = new ToolRow();
            top.Children.Add(loai); top.Children.Add(q); top.Children.Add(Lb("Ngày xuất")); top.Children.Add(ngay); top.Children.Add(Lb("LSX")); top.Children.Add(lsx); top.Children.Add(sum);
            var ok = new Button { Content = "Ghi xuất", Classes = { "primary" }, IsDefault = true };
            var close = new Button { Content = "Đóng", IsCancel = true };
            var body = new StackPanel { Spacing = 6 };
            body.Children.Add(top); body.Children.Add(Framed(g));
            body.Children.Add(Muted("Gõ SL xuất (kiện) hoặc tích ô đầu dòng = xuất hết dòng đó. Xuất một phần: trang giữ dòng đã xuất và tách dòng còn lại ngay dưới. LSX ghi vào dòng đã xuất (nguyên liệu bắt buộc có LSX để tính định mức)."));
            body.Children.Add(msg); body.Children.Add(Ui.Buttons(close, ok));
            var w = Ui.Dialog("Chọn dòng xuất Gia công", body, 1080);
            close.Click += (_, _) => w.Close();
            ok.Click += async (_, _) =>
            {
                var d = Draft(out var errs); var l = (lsx.Text ?? "").Trim();
                if (d.Count == 0 && errs.Count == 0) errs.Add("Chưa gõ SL xuất / tích dòng nào.");
                if (l.Length == 0 && d.Any(x => x.R.Loai == Nl)) errs.Add("Nhập LSX cho nguyên liệu xuất (dùng để tính định mức).");
                if (ngay.SelectedDate is not { } nd || nd.Date > DateTime.Today) errs.Add("Ngày xuất không được để trống hoặc ở tương lai.");
                if (errs.Count > 0) { msg.Foreground = AppTheme.Danger; msg.Text = string.Join("\n", errs.Distinct().Take(8)); return; }
                var day = Dm(ngay.SelectedDate!.Value);
                var items = d.Select(x => new EntryService.XuatItem(x.R.PageId, x.R.Row, x.Text,
                    l.Length > 0 ? new Dictionary<string, string> { ["lsx"] = l } : null)).ToList();
                EntryService.XuatResult? res = null;
                if (!await Ui.RunAsync(w, () => Task.Run(() =>
                {
                    res = Gc.XuatDong(items, day);
                    Gc.SoDongBo(items.Select(i => i.PageId).Distinct().ToList(), nguonTang: EntryService.NguonXacNhan);
                }))) return;
                w.Close();
                _msg.Foreground = res!.Skipped.Count > 0 ? AppTheme.Brush("#9A5B00") : AppTheme.Brush("#1E7B4A");
                _msg.Text = $"✓ Đã xuất {res.Rows} dòng ngày {day}" + (l.Length > 0 ? $" cho LSX {l}" : "") + "." + (res.Skipped.Count > 0 ? " Bỏ qua: " + string.Join("; ", res.Skipped.Take(6)) + (res.Skipped.Count > 6 ? "…" : "") : "");
                RaiseChanged();
            };
            await Ui.Show(this, w);
        }
    }

    // ================================================================== TỒN: tồn theo ngày · sổ xuất · định mức theo LSX

    private sealed class TonPanel : UserControl
    {
        private Snap _s = Snap.Empty;
        // tồn theo ngày
        private readonly CalendarDatePicker _day = Date();
        private readonly ComboBox _loai = LoaiBox();
        private readonly CheckBox _gop = new() { Content = "Gộp theo mã", VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBox _q = new() { Width = 200, Watermark = "Tìm mã / vị trí / INV / LSX…" };
        private readonly GridModel _tm = new() { ReadOnly = true }; private readonly SheetGrid _tg;
        private readonly TextBlock _tsum = SumText();
        // sổ xuất
        private readonly CalendarDatePicker _sFrom = Date(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-2)), _sTo = Date();
        private readonly ComboBox _sLoai = LoaiBox();
        private readonly TextBox _sq = new() { Width = 200, Watermark = "Tìm mã / vị trí / LSX / trang…" };
        private readonly GridModel _sm = new() { ReadOnly = true }; private readonly SheetGrid _sg;
        private readonly TextBlock _ssum = SumText();
        // định mức
        private readonly GridModel _dm = new() { ReadOnly = true }; private readonly SheetGrid _dg;
        private readonly TextBlock _dsum = SumText();

        public TonPanel()
        {
            _tg = new SheetGrid(_tm) { SpareRows = 0, MinRows = 8, EmptyText = "Không còn tồn ở ngày này." };
            _sg = new SheetGrid(_sm) { SpareRows = 0, MinRows = 8, EmptyText = "Sổ xuất chưa có dòng nào trong khoảng ngày này." };
            _dg = new SheetGrid(_dm) { SpareRows = 0, MinRows = 6, EmptyText = "Chưa có LSX nào: xuất nguyên liệu có LSX ở tab Xuất, thành phẩm ghi LSX (hoặc INV) ở trang nhập." };
            _day.SelectedDateChanged += (_, _) => PaintTon(); _gop.IsCheckedChanged += (_, _) => PaintTon(); _q.TextChanged += (_, _) => PaintTon();
            _loai.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, _loai)) PaintTon(); };
            _sFrom.SelectedDateChanged += (_, _) => PaintSo(); _sTo.SelectedDateChanged += (_, _) => PaintSo(); _sq.TextChanged += (_, _) => PaintSo();
            _sLoai.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, _sLoai)) PaintSo(); };

            var tb = new ToolRow(); tb.Children.Add(Lb("Tồn đến hết ngày")); tb.Children.Add(_day); tb.Children.Add(_loai); tb.Children.Add(_gop); tb.Children.Add(_q); tb.Children.Add(_tsum); tb.Children.Add(ToolRow.Gap());
            if (Gc.CanExport) tb.Children.Add(ToolRow.More(Btn("Xuất bảng đang xem", () => Export(this, _tm, "Ton_GiaCong_" + (_day.SelectedDate ?? DateTime.Today).ToString("yyyyMMdd", Ic)))));
            if (Gc.CanExport) tb.Children.Add(Btn("Xuất báo cáo", () => XuatBaoCao(this, Loc(), LoaiOf(_loai) ?? Nl, _day.SelectedDate ?? DateTime.Today),
                "Báo cáo tồn kho tôm gia công theo mẫu (sheet Tổng + Chi tiết + Xuất), đến hết ngày đang chọn, theo ô tìm đang gõ. «Mọi loại» = nguyên liệu; muốn báo cáo thành phẩm thì chọn Loại «Thành phẩm»", primary: true));
            var ton = Page(tb, Muted("Tồn theo ngày = Số lượng các dòng nhập đến ngày đó − số đã xuất theo sổ xuất đến hết ngày đó. Dòng nhập sau ngày chọn không tính."), Framed(_tg));

            var sb = new ToolRow(); sb.Children.Add(Lb("Từ")); sb.Children.Add(_sFrom); sb.Children.Add(Lb("đến")); sb.Children.Add(_sTo); sb.Children.Add(_sLoai); sb.Children.Add(_sq); sb.Children.Add(_ssum); sb.Children.Add(ToolRow.Gap());
            if (Gc.CanExport) sb.Children.Add(Btn("Xuất Excel", () => Export(this, _sm, "SoXuat_GiaCong")));
            var so = Page(sb, Muted("Mỗi lần xuất / hoàn xuất / sửa số xuất ghi 1 dòng (số âm = trừ lại). Tồn theo ngày tính từ sổ này."), Framed(_sg));

            var db = new ToolRow(); db.Children.Add(_dsum); db.Children.Add(ToolRow.Gap());
            if (Gc.CanExport) db.Children.Add(Btn("Xuất Excel", () => Export(this, _dm, "DinhMuc_GiaCong")));
            var dm = Page(db, Muted("Định mức = kg nguyên liệu đã xuất cho LSX ÷ kg thành phẩm nhập có LSX đó (thành phẩm chưa ghi LSX thì lấy INV). LSX ghi kèm date sản phẩm (26.12.097-03/12) tính chung vào LSX gốc 26.12.097. Thu hồi = TP ÷ NL, hao hụt = 1 − TP ÷ NL. Chỉ để theo dõi."), Framed(_dg));

            Content = Ui.SubTabs(("Tồn theo ngày", ton), ("Sổ xuất", so), ("Định mức theo LSX", dm));
        }

        public void Paint(Snap s) { _s = s; PaintTon(); PaintSo(); PaintDm(); }

        /// <summary>Dòng tồn đến ngày đang chọn theo Loại + ô tìm (gồm cả dòng đã xuất hết — báo cáo cần Tổng nhập / Tổng xuất).</summary>
        private List<GcRow> Loc()
        {
            var loai = LoaiOf(_loai); var q = Q(_q);
            return GcNxt.TonAsOf(_s.Pages, _s.So, _day.SelectedDate ?? DateTime.Today).Where(r => (loai is null || r.Loai == loai) && Hit(q, r.Ma, r.Vt, r.Hd, r.Lsx, r.Lo, r.Dt, r.Ghi, r.PageName)).ToList();
        }

        private void PaintTon()
        {
            var loai = LoaiOf(_loai);
            var rows = Loc().Where(r => r.ConLai > 1e-9).ToList();
            if (_gop.IsChecked == true)
            {
                var g = GcNxt.GopTheoMa(rows);
                _tm.Load(new[]
                {
                    new GridColumn("loai", "Loại", 95), new GridColumn("ma", "Mã hàng", 160), new GridColumn("size", "Size", 70), new GridColumn("lsx", "LSX", 105), new GridColumn("hd", EntryService.GcInv, 95),
                    new GridColumn("cl", "Còn lại (kiện)", 100, "number"), new GridColumn("kg", "Net còn lại (kg)", 120, "number"), new GridColumn("n", "Số dòng", 70, "number"),
                }, g.Select(t => new[] { GcNxt.LoaiText(t.Loai), t.Ma, t.Size, t.Lsx, t.Hd, GcNxt.F(t.Sl), N(t.Kg), t.Dong.ToString(Ic) }));
            }
            else
            {
                _tm.Load(new[]
                {
                    new GridColumn("loai", "Loại", 95), new GridColumn("vt", "Vị trí", 85), new GridColumn("ma", "Mã hàng", 150), new GridColumn("size", "Size", 65),
                    new GridColumn("tl", "Trọng lượng", 85, "number"), new GridColumn("sl", "Số lượng", 80, "number"), new GridColumn("x", "Đã xuất (kiện)", 100, "number"),
                    new GridColumn("cl", "Còn lại (kiện)", 100, "number"), new GridColumn("kg", "Net còn lại (kg)", 115, "number"), new GridColumn("lsx", "LSX", 100), new GridColumn("hd", EntryService.GcInv, 90),
                    new GridColumn("lo", "Lô", 75), new GridColumn("dt", "Đặc tính", 90), new GridColumn("nn", "Ngày nhập", 90), new GridColumn("tr", "Trang", 160),
                }, rows.Select(r => new[] { GcNxt.LoaiText(r.Loai), r.Vt, r.Ma, r.Size, GcNxt.F(r.Tl), GcNxt.F(r.Sl), r.Xuat > 0 ? GcNxt.F(r.Xuat) : "", GcNxt.F(r.ConLai), N(r.KgConLai),
                    r.Lsx, r.Hd, r.Lo, r.Dt, r.NgayNhap, r.PageName }));
            }
            _tg.Refresh();
            string Part(string l) { var x = rows.Where(r => r.Loai == l).ToList(); return $"{GcNxt.LoaiText(l)} {F(x.Sum(r => r.ConLai), 2)} kiện / {N(x.Sum(r => r.KgConLai))} kg"; }
            _tsum.Text = $"  {rows.Count} dòng · " + (loai is null ? Part(Nl) + " · " + Part(Tp) : Part(loai));
        }

        private void PaintSo()
        {
            var loai = LoaiOf(_sLoai); var q = Q(_sq);
            var names = _s.Pages.ToDictionary(p => p.Id, p => p.Name);
            GcRow? Of(EntryService.SoItem x) =>
                _s.Rows.Where(r => r.PageId == x.PageId && string.Equals(r.Ma, x.Ma, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Vt, x.Vt, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(r => r.DaXuat && r.NgayXuat == x.Ngay).ThenByDescending(r => r.DaXuat).FirstOrDefault();
            var rows = _s.So.Select(x => (S: x, R: Of(x))).Where(t => InDay(t.S.Ngay, _sFrom, _sTo) && (loai is null || (t.R?.Loai ?? Nl) == loai)
                    && Hit(q, t.S.Ma, t.S.Vt, t.R?.Lsx ?? "", t.R?.Hd ?? "", names.GetValueOrDefault(t.S.PageId, "")))
                .OrderByDescending(t => GcNxt.ParseDay(t.S.Ngay, out var d) ? d : DateTime.MinValue).ThenByDescending(t => t.S.At, StringComparer.Ordinal).ToList();
            _sm.Load(new[]
            {
                new GridColumn("d", "Ngày xuất", 90), new GridColumn("loai", "Loại", 95), new GridColumn("lsx", "LSX", 100), new GridColumn("vt", "Vị trí", 85), new GridColumn("ma", "Mã hàng", 150),
                new GridColumn("sl", "SL", 70, "number"), new GridColumn("kg", "Net (kg)", 95, "number"), new GridColumn("ng", "Nguồn", 120), new GridColumn("by", "Người ghi", 95),
                new GridColumn("at", "Lúc ghi", 130), new GridColumn("gc", "Ghi chú", 200), new GridColumn("tr", "Trang", 160),
            }, rows.Select(t => new[] { t.S.Ngay, t.R is null ? "" : GcNxt.LoaiText(t.R.Loai), t.R?.LsxDm ?? "", t.S.Vt, t.S.Ma, GcNxt.F(t.S.Sl), t.R is null ? "" : N(t.S.Sl * t.R.Tl),
                EntryService.SoNguonText(t.S.Nguon), t.S.By, t.S.At, t.S.Ghi, names.GetValueOrDefault(t.S.PageId, "(trang đã xóa)") }));
            _sg.Refresh();
            _ssum.Text = $"  {rows.Count} dòng · tổng {F(rows.Sum(t => t.S.Sl), 2)} kiện · {N(rows.Sum(t => t.S.Sl * (t.R?.Tl ?? 0)))} kg";
        }

        private void PaintDm()
        {
            var rows = GcNxt.DinhMuc(_s.Rows);
            _dm.Load(new[]
            {
                new GridColumn("lsx", "LSX", 110), new GridColumn("d", "Ngày xuất NL", 170), new GridColumn("n", "Lần xuất", 70, "number"),
                new GridColumn("nl", "NL đã xuất (kg)", 120, "number"), new GridColumn("tp", "TP nhập (kg)", 120, "number"),
                new GridColumn("dm", "Định mức (NL ÷ TP)", 130, "number"), new GridColumn("th", "Thu hồi", 90), new GridColumn("hh", "Hao hụt", 90),
            }, rows.Select(d => new[]
            {
                d.Lsx, d.NgayTu.Length == 0 ? "" : d.NgayTu == d.NgayDen ? Dmy(d.NgayTu) : Dmy(d.NgayTu) + " – " + Dmy(d.NgayDen), d.LanXuat > 0 ? d.LanXuat.ToString(Ic) : "",
                d.NlKg > 0 ? F(d.NlKg, 2) : "chưa xuất", d.TpKg > 0 ? F(d.TpKg, 2) : "chưa nhập", F(d.DinhMuc, 4), Pct(d.ThuHoi), Pct(d.HaoHut),
            }));
            _dg.Refresh();
            var ok = rows.Where(d => d.DinhMuc is not null).ToList();
            double nl = ok.Sum(d => d.NlKg), tp = ok.Sum(d => d.TpKg);
            _dsum.Text = $"  {rows.Count} LSX" + (tp > 0 ? $" · chung {ok.Count} LSX đủ số: NL {N(nl)} kg ÷ TP {N(tp)} kg = {F(nl / tp, 4)}, hao hụt {Pct(Math.Round((1 - tp / nl) * 100, 2))}" : "");
        }
    }
}
