using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.GiaCong;
using KhoLanh.Core.Grid;
using KhoLanh.Core.SoKho;
using static KhoLanh.Core.GiaCong.GiaCongCore;
using static KhoLanh.App.Views.SoKhoView;

namespace KhoLanh.App.Views;

/// <summary>
/// GIA CÔNG RÚT GỌN (1.403, theo mẫu người dùng duyệt 10/12/2026) — sổ theo dõi riêng trên Tồn kho An An, không giữ tồn riêng, không trừ tồn An An:
/// Tồn kho (Nguyên liệu / Thành phẩm = dòng người dùng chọn từ tồn An An, số tồn đọc sống) · Xuất nguyên liệu (bảng chọn để xuất: ngày + LSX + kiện) ·
/// Nhật ký xuất · Định mức theo LSX (kg NL đã xuất ÷ kg TP lên lại, chỉ hiện %).
/// </summary>
public sealed class GiaCongView : UserControl, IPage, IReloadOnShow, IUnsaved
{
    public string Title => "Gia công";
    public string Subtitle => "Chọn nguyên liệu / thành phẩm từ Tồn kho An An, ghi ngày xuất nguyên liệu theo LSX, theo dõi định mức.";

    internal static GiaCongService Svc => App.Services.GiaCong;
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
    internal static event Action? Changed;
    internal static void RaiseChanged() => Changed?.Invoke();
    private readonly List<Action> _refresh = new();
    private readonly TabControl _tabs = new();
    private readonly XuatPanel _xuat;
    private bool _loaded;
    public const int TTon = 0, TXuat = 1, TLog = 2, TDinhMuc = 3;
    public bool HasUnsaved => _xuat.HasDraft;

    public GiaCongView()
    {
        void Tab(string h, Control c, Action refresh) { _tabs.Items.Add(new TabItem { Header = h, Content = c }); _refresh.Add(refresh); }
        var nl = new ListPanel(Nl); var tp = new ListPanel(Tp);
        Tab("Tồn kho", Ui.SubTabs(("Nguyên liệu", nl), ("Thành phẩm", tp)), () => { nl.Paint(); tp.Paint(); });
        _xuat = new XuatPanel(); Tab("Xuất nguyên liệu", _xuat, _xuat.Paint);
        var log = new LogPanel(); Tab("Nhật ký xuất", log, log.Paint);
        var dm = new DinhMucPanel(); Tab("Định mức", dm, dm.Paint);
        SrcReady += () => { if (_loaded) foreach (var r in _refresh) r(); };
        _tabs.SelectionChanged += (_, e) => { if (!ReferenceEquals(e.Source, _tabs)) return; if (_loaded && _tabs.SelectedIndex >= 0 && _tabs.SelectedIndex < _refresh.Count) _refresh[_tabs.SelectedIndex](); };
        Content = _tabs;
        AttachedToVisualTree += async (_, _) =>
        {
            Changed -= OnChanged; Changed += OnChanged;
            LoadSrc();
            if (Ui.SkipReload(this) && _loaded) return;
            if (!await Ui.RunAsync(this, () => Task.Run(Svc.Load))) return;
            _loaded = true; foreach (var r in _refresh) r();
        };
        DetachedFromVisualTree += (_, _) => Changed -= OnChanged;
    }
    private void OnChanged() { foreach (var r in _refresh) r(); }

    // ------------------------------------------------------------------ nguồn: Tồn kho An An (Tồn vị trí + Load Data) — đọc ngầm, giữ 2 phút

    internal static Dictionary<string, GcLive> Live = new();
    /// <summary>Khóa (mã · đặc tính · hợp đồng) của các dòng Tồn kho An An › Phân loại › «Tôm Gia Công».</summary>
    internal static HashSet<string> TomGcKeys = new();
    internal static string SrcNote = "";
    internal static bool SrcLoaded;
    private static DateTime _srcAt;
    internal static event Action? SrcReady;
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
                var tgc = new HashSet<string>(StringComparer.Ordinal); var note = "";
                if (s.Session.Can("m1", Core.Models.Perm.View))
                {
                    var an = s.AnAn; if (!an.Loaded) an.Load(); var D = an.D;
                    int cMa = D.Col("Mã hàng"), cDt = D.Col("Đặc tính"), cHd = D.Col("Hợp đồng");
                    if (cMa >= 0) foreach (var i in D.BaseRows("tomgc")) tgc.Add(KeyOf(Core.ViTri.ViTriService.ShortCode(D.Cell(i, cMa)), D.Cell(i, cDt), D.Cell(i, cHd)));
                    note = string.Join(" · ", new[] { D.FileName, D.DataDate.Length > 0 ? "dữ liệu ngày " + D.DataDate : "" }.Where(x => x.Length > 0));
                }
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { Live = live; TomGcKeys = tgc; SrcNote = note; SrcLoaded = true; SrcReady?.Invoke(); });
            }
            catch { Avalonia.Threading.Dispatcher.UIThread.Post(() => { SrcLoaded = true; SrcReady?.Invoke(); }); }
        });
    }
    private static GcLive? LiveOf(string key) => Live.GetValueOrDefault(key);
    /// <summary>Vị trí gọn cho bảng: 2 vị trí đầu + «+n» (hàng gia công thường nằm rải nhiều ô).</summary>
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
        if (await Ui.Run(top, () => SoKhoService.ExportTable("Gia cong", head, rows, p))) Ui.Exported(top, p);
    }

    // ================================================================== TỒN KHO: danh sách nguyên liệu / thành phẩm

    private sealed class ListPanel : UserControl
    {
        private readonly string _loai;
        private bool IsTp => _loai == Tp;
        private readonly TextBox _q = new() { Width = 240, Watermark = "Tìm mã / tên / hợp đồng / vị trí / LSX…" };
        private readonly TextBlock _sum = SumText();
        private readonly GridModel _m = new(); private readonly SheetGrid _g;
        private List<GcItem> _shown = new();
        private bool _filling;

        public ListPanel(string loai)
        {
            _loai = loai;
            _g = new SheetGrid(_m) { SpareRows = 0, RowChecks = true, MinRows = 8,
                EmptyText = IsTp ? "Chưa có thành phẩm. Bấm «Nạp thành phẩm từ Tồn kho An An…»." : "Chưa có nguyên liệu gia công. Bấm «Nạp nguyên liệu từ Tồn kho An An…»." };
            _q.TextChanged += (_, _) => Paint();
            _m.Changed += OnEdit;
            var bar = new ToolRow(); bar.Children.Add(_q); bar.Children.Add(_sum); bar.Children.Add(ToolRow.Gap());
            if (Svc.CanExport) bar.Children.Add(ToolRow.More(Btn("Xuất Excel", () => Export(this, _m, IsTp ? "ThanhPham_GiaCong" : "NguyenLieu_GiaCong"))));
            if (Svc.CanEdit)
            {
                if (IsTp) bar.Children.Add(ToolRow.More(Btn("Lấy lại số tồn (dòng đã chọn)", Refresh, "Chụp lại kiện / kg theo tồn An An hiện tại (TP còn đang lên)")));
                bar.Children.Add(ToolRow.More(Btn("Bỏ dòng đã chọn khỏi danh sách", Remove)));
                bar.Children.Add(Btn(IsTp ? "Nạp thành phẩm từ Tồn kho An An…" : "Nạp nguyên liệu từ Tồn kho An An…", () => NapDialog.Show(this, _loai), primary: true));
            }
            var note = Muted(IsTp
                ? "Thành phẩm lên lại = dòng Tồn kho An An bạn chọn. LSX mặc định = Hợp đồng (sửa được ở cột LSX). «Kg tính định mức» = tồn lúc gắn; bỏ tích dòng không thuộc LSX ở tab Định mức."
                : "Nguyên liệu gia công = dòng Tồn kho An An bạn chọn (mã · đặc tính · hợp đồng). Số tồn đọc từ Tồn kho An An hiện tại, Gia công không trừ tồn An An. Xuất ở tab «Xuất nguyên liệu».");
            Content = Page(bar, note, Framed(_g));
        }

        public void Paint()
        {
            var q = Q(_q);
            _shown = Svc.Items.Where(i => i.Loai == _loai).Where(i =>
            {
                var l = LiveOf(i.Key);
                return Hit(q, i.Ma, i.Ten, i.Size, i.Dt, i.Hd, i.Lsx, l?.Vt ?? "");
            }).OrderBy(i => IsTp ? i.Lsx : "", StringComparer.Ordinal).ThenBy(i => i.Ma, StringComparer.Ordinal).ToList();
            var da = DaXuat(Svc.Xuats);
            var cols = new List<GridColumn>
            {
                new("ma", "Mã hàng", 120) { ReadOnly = true }, new("ten", "Tên hàng", 200) { ReadOnly = true }, new("size", "Size", 70) { ReadOnly = true },
                new("dt", "Đặc tính", 100) { ReadOnly = true }, new("hd", "Hợp đồng", 95) { ReadOnly = true }, new("vt", "Vị trí", 120) { ReadOnly = true },
                new("tk", "Tồn (kiện)", 80, "number") { ReadOnly = true }, new("tg", "Tồn (kg)", 100, "number") { ReadOnly = true },
            };
            if (IsTp) { cols.Add(new GridColumn("lsx", "LSX", 100) { ReadOnly = !Svc.CanEdit }); cols.Add(new GridColumn("kg", "Kg tính định mức", 120, "number") { ReadOnly = true }); }
            else cols.Add(new GridColumn("dx", "Đã xuất GC (kg)", 115, "number") { ReadOnly = true });
            _filling = true;
            try
            {
                _m.Load(cols, _shown.Select(i =>
                {
                    var l = LiveOf(i.Key);
                    var r = new List<string> { i.Ma, l?.Ten is { Length: > 0 } t ? t : i.Ten, l?.Size is { Length: > 0 } z ? z : i.Size, i.Dt, i.Hd, VtShort(l?.Vt), l is null ? "0" : F(l.Kien, 2), l is null ? "0" : F(l.Kg, 2) };
                    if (IsTp) { r.Add(i.Lsx); r.Add(i.Tinh ? F(i.Kg, 2) : ""); }
                    else r.Add(da.TryGetValue(i.Key, out var d) ? F(d.Kg, 2) : "");
                    return r;
                }));
                _m.ReadOnly = !Svc.CanEdit || !IsTp;
            }
            finally { _filling = false; }
            _g.Refresh();
            double k = _shown.Sum(i => LiveOf(i.Key)?.Kien ?? 0), g = _shown.Sum(i => LiveOf(i.Key)?.Kg ?? 0);
            var het = _shown.Count(i => LiveOf(i.Key) is null);
            _sum.Text = $"  {_shown.Count} dòng · tồn {F(k, 2)} kiện / {N(g)} kg" + (het > 0 ? $" · {het} dòng đã hết tồn An An" : "")
                + (SrcLoaded ? "" : " · đang đọc Tồn kho An An…");
        }

        /// <summary>Sửa ô LSX (thành phẩm) → lưu ngay.</summary>
        private void OnEdit()
        {
            if (_filling || !IsTp || !Svc.CanEdit) return;
            var c = _m.Columns.ToList().FindIndex(x => x.Key == "lsx"); if (c < 0) return;
            var ch = new Dictionary<string, (string?, bool?, double?, double?)>();
            for (var r = 0; r < _shown.Count && r < _m.RowCount; r++) { var v = _m.Get(r, c).Trim(); if (v != _shown[r].Lsx) ch[_shown[r].Id] = (v, null, null, null); }
            if (ch.Count == 0) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(async () => { if (await Ui.RunAsync(this, () => Task.Run(() => Svc.UpdateTp(ch, "Đổi LSX")))) RaiseChanged(); });
        }

        private List<GcItem> Picked() => _g.PickedRows.Where(r => r >= 0 && r < _shown.Count).Select(r => _shown[r]).ToList();
        private async Task Remove()
        {
            var p = Picked(); if (p.Count == 0) { await Ui.Message(this, "Chọn (tích hoặc bôi đen) dòng cần bỏ."); return; }
            if (!await Ui.Confirm(this, $"Bỏ {p.Count} dòng khỏi danh sách {(IsTp ? "thành phẩm" : "nguyên liệu")} Gia công?\nTồn kho An An không đổi; nhật ký xuất đã ghi vẫn giữ.", "Bỏ dòng", "Bỏ")) return;
            var ids = p.Select(i => i.Id).ToList();
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.RemoveItems(ids)))) RaiseChanged();
        }
        private async Task Refresh()
        {
            var p = Picked(); if (p.Count == 0) { await Ui.Message(this, "Chọn (tích hoặc bôi đen) dòng thành phẩm cần lấy lại số tồn."); return; }
            var ch = new Dictionary<string, (string?, bool?, double?, double?)>();
            foreach (var i in p) if (LiveOf(i.Key) is { } l) ch[i.Id] = (null, null, l.Kien, l.Kg);
            if (ch.Count == 0) { await Ui.Message(this, "Các dòng đã chọn không còn tồn trong Tồn kho An An — giữ số đã gắn."); return; }
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.UpdateTp(ch, "Lấy lại số tồn")))) RaiseChanged();
        }
    }

    // ================================================================== HỘP NẠP TỪ TỒN KHO AN AN

    private static class NapDialog
    {
        public static async Task Show(Control owner, string loai)
        {
            var isTp = loai == Tp;
            if (!SrcLoaded) { await Ui.Message(owner, "Đang đọc Tồn kho An An, thử lại sau vài giây."); return; }
            if (Live.Count == 0) { await Ui.Message(owner, "Tồn kho An An chưa có dòng nào còn tồn (hoặc tài khoản không có quyền xem Tồn kho An An / Tồn vị trí)."); return; }
            var have = Svc.Items.Where(i => i.Loai == loai).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
            var all = Live.Values.OrderBy(l => l.Ma, StringComparer.Ordinal).ThenBy(l => l.Hd, StringComparer.Ordinal).ToList();

            // 1) nhanh
            var quick = isTp ? GoiYTp(Live, Svc.Xuats, Svc.Items) : all.Where(l => TomGcKeys.Contains(l.Key) && !have.Contains(l.Key)).ToList();
            var quickTxt = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
            var lsxs = Svc.Xuats.Select(x => x.Lsx).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
            quickTxt.Text = isTp
                ? $"Lấy mọi dòng Tồn kho An An có Hợp đồng trùng 1 LSX đã xuất nguyên liệu ({(lsxs.Count > 0 ? string.Join(", ", lsxs.Take(12)) : "chưa xuất LSX nào")}). Dòng không phải thành phẩm gia công thì bỏ ở bảng sau, hoặc bỏ tích ở tab Định mức."
                : $"Lấy mọi dòng mà Tồn kho An An › Phân loại đang xếp vào bảng «Tôm Gia Công» (bảng đó hiện có {TomGcKeys.Count} dòng). Nhanh nhất khi Phân loại đã đúng.";
            var qm = new GridModel { ReadOnly = true }; var qg = new SheetGrid(qm) { SpareRows = 0, Height = 220, EmptyText = "Không có dòng mới (dòng đã có trong danh sách được bỏ qua)." };
            LoadRows(qm, quick, have);
            var p1 = new StackPanel { Spacing = 8 }; p1.Children.Add(quickTxt); p1.Children.Add(new TextBlock { Text = $"Sẽ thêm {quick.Count} dòng mới:", FontWeight = FontWeight.SemiBold }); p1.Children.Add(Framed(qg));

            // 2) tích từng dòng
            var q = new TextBox { Watermark = "Tìm mã / tên / size / đặc tính / hợp đồng / vị trí…" };
            var tm = new GridModel { ReadOnly = true }; var tg = new SheetGrid(tm) { SpareRows = 0, Height = 260, RowChecks = true, EmptyText = "Không có dòng nào khớp." };
            List<GcLive> tShown = new();
            void PaintT() { var s = Q(q); tShown = all.Where(l => Hit(s, l.Ma, l.Ten, l.Size, l.Dt, l.Hd, l.Vt)).Take(800).ToList(); LoadRows(tm, tShown, have); tg.Refresh(); }
            q.TextChanged += (_, _) => PaintT(); PaintT();
            var p2 = new StackPanel { Spacing = 8 }; p2.Children.Add(q); p2.Children.Add(Framed(tg));
            p2.Children.Add(Muted("Tích ô đầu dòng (hoặc bôi đen nhiều dòng) rồi bấm «Thêm vào danh sách». Dòng ghi «đã có» được bỏ qua."));

            // 3) dán
            var paste = new TextBox { AcceptsReturn = true, Height = 150, FontFamily = new FontFamily("Consolas, monospace"), Watermark = "1100235\tGC-118\n1100236" };
            var pmsg = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
            List<GcLive> pFound = new();
            void PaintP()
            {
                var (f, miss) = ParsePaste(paste.Text, Live); pFound = f;
                var neu = f.Count(l => !have.Contains(l.Key));
                pmsg.Text = (paste.Text ?? "").Trim().Length == 0 ? "" : $"Nhận {f.Count} dòng tồn An An ({neu} dòng mới)" + (miss.Count > 0 ? $" · không thấy trong tồn An An: {string.Join(", ", miss.Take(10))}{(miss.Count > 10 ? "…" : "")}" : "");
                pmsg.Foreground = miss.Count > 0 ? AppTheme.Brush("#9A5B00") : AppTheme.Brush("#5D6B78");
            }
            paste.TextChanged += (_, _) => PaintP();
            var p3 = new StackPanel { Spacing = 8 };
            p3.Children.Add(Muted("Dán cột Mã hàng chép từ Excel; thêm cột Hợp đồng (và cột Đặc tính) nếu cùng mã có nhiều dòng. Mã không có trong tồn An An báo riêng, không tự đoán."));
            p3.Children.Add(paste); p3.Children.Add(pmsg);

            var modes = new TabControl();
            modes.Items.Add(new TabItem { Header = isTp ? "Theo LSX đã xuất" : "Cả bảng «Tôm Gia Công»", Content = p1 });
            modes.Items.Add(new TabItem { Header = "Tích từng dòng", Content = p2 });
            modes.Items.Add(new TabItem { Header = "Dán danh sách mã", Content = p3 });
            if (quick.Count == 0) modes.SelectedIndex = 1;

            var ok = new Button { Content = "Thêm vào danh sách", Classes = { "primary" }, IsDefault = true };
            var close = new Button { Content = "Đóng", IsCancel = true };
            var body = new StackPanel { Spacing = 4 }; body.Children.Add(modes); body.Children.Add(Ui.Buttons(close, ok));
            var w = Ui.Dialog(isTp ? "Nạp thành phẩm lên lại từ Tồn kho An An" : "Nạp nguyên liệu gia công từ Tồn kho An An", body, 860);
            close.Click += (_, _) => w.Close();
            ok.Click += async (_, _) =>
            {
                var pick = modes.SelectedIndex switch
                {
                    0 => quick,
                    1 => tg.PickedRows.Where(r => r >= 0 && r < tShown.Count).Select(r => tShown[r]).ToList(),
                    _ => pFound,
                };
                var add = pick.Where(l => !have.Contains(l.Key)).Select(l => ItemOf(l, loai)).ToList();
                if (add.Count == 0) { await Ui.Message(w, modes.SelectedIndex == 1 ? "Chưa chọn dòng mới nào." : "Không có dòng mới (dòng đã có trong danh sách được bỏ qua)."); return; }
                var n = 0;
                if (await Ui.RunAsync(w, () => Task.Run(() => { n = Svc.AddItems(add); })))
                {
                    w.Close(); RaiseChanged();
                    Ui.Notify(owner, "Gia công", $"Đã thêm {n} dòng {(isTp ? "thành phẩm" : "nguyên liệu")} từ Tồn kho An An.", Avalonia.Controls.Notifications.NotificationType.Success, seconds: 5);
                }
            };
            await Ui.Show(owner, w);
        }

        private static void LoadRows(GridModel m, IReadOnlyList<GcLive> rows, HashSet<string> have) =>
            m.Load(new[]
            {
                new GridColumn("ma", "Mã hàng", 115), new GridColumn("ten", "Tên hàng", 190), new GridColumn("size", "Size", 65), new GridColumn("dt", "Đặc tính", 95),
                new GridColumn("hd", "Hợp đồng", 90), new GridColumn("vt", "Vị trí", 100), new GridColumn("tk", "Tồn (kiện)", 75, "number"), new GridColumn("tg", "Tồn (kg)", 90, "number"),
                new GridColumn("x", "", 60),
            }, rows.Select(l => new[] { l.Ma, l.Ten, l.Size, l.Dt, l.Hd, VtShort(l.Vt), F(l.Kien, 2), F(l.Kg, 2), have.Contains(l.Key) ? "đã có" : "" }));
    }

    // ================================================================== XUẤT NGUYÊN LIỆU (bảng chọn để xuất)

    private sealed class XuatPanel : UserControl
    {
        private readonly CalendarDatePicker _ngay = Date();
        private readonly AutoCompleteBox _lsx = new() { Width = 150, Watermark = "vd 2612-07", FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0 };
        private readonly GridModel _m = new(); private readonly SheetGrid _g;
        private readonly TextBlock _sum = SumText();
        private readonly TextBlock _msg = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        private List<GcItem> _rows = new();
        private int _cK = -1;
        private bool _filling;
        internal bool HasDraft => _cK >= 0 && Enumerable.Range(0, Math.Min(_rows.Count, _m.RowCount)).Any(r => _m.Get(r, _cK).Trim().Length > 0);

        public XuatPanel()
        {
            _g = new SheetGrid(_m) { SpareRows = 0, MinRows = 8, EmptyText = "Chưa có nguyên liệu gia công. Nạp ở tab Tồn kho › Nguyên liệu." };
            _g.Display = (r, c, v) => c == _cK + 1 && r >= 0 && r < _rows.Count && ParseNum(_m.Get(r, _cK)) is { } k && k > 0 ? N(KgOf(LiveOf(_rows[r].Key), k)) : v;
            _g.CheckFill = r => r >= 0 && r < _rows.Count && LiveOf(_rows[r].Key) is { } l ? F(l.Kien, 2) : "";
            _m.Changed += () => { if (!_filling) Total(); };
            var bar = new ToolRow();
            bar.Children.Add(Lb("Ngày xuất")); bar.Children.Add(_ngay); bar.Children.Add(Lb("Xuất cho LSX")); bar.Children.Add(_lsx); bar.Children.Add(_sum);
            bar.Children.Add(ToolRow.Gap());
            if (Svc.CanEdit) { bar.Children.Add(ToolRow.More(Btn("Xóa số đã gõ", () => Paint(true)))); bar.Children.Add(Btn("💾 Ghi xuất", Ghi, primary: true)); }
            var note = new StackPanel { Spacing = 4 };
            note.Children.Add(Muted("Gõ số kiện ở cột «Xuất (kiện)» hoặc tích ô đầu dòng = xuất hết tồn dòng đó. Kg tự tính theo kg / kiện của Tồn kho An An. Mỗi lần «Ghi xuất» lưu vào Nhật ký xuất (không trừ tồn An An)."));
            note.Children.Add(_msg);
            Content = Page(bar, note, Framed(_g));
        }

        public void Paint() => Paint(false);
        private void Paint(bool clear)
        {
            if (!clear && HasDraft) { _lsx.ItemsSource = LsxList(); Total(); return; }   // giữ số đang gõ dở
            _rows = Svc.NlItems.OrderBy(i => i.Ma, StringComparer.Ordinal).ThenBy(i => i.Hd, StringComparer.Ordinal).ToList();
            var da = DaXuat(Svc.Xuats);
            var cols = new List<GridColumn>
            {
                new("ma", "Mã hàng", 120) { ReadOnly = true }, new("ten", "Tên hàng", 200) { ReadOnly = true }, new("size", "Size", 70) { ReadOnly = true },
                new("dt", "Đặc tính", 100) { ReadOnly = true }, new("hd", "Hợp đồng", 95) { ReadOnly = true }, new("vt", "Vị trí", 110) { ReadOnly = true },
                new("tk", "Tồn (kiện)", 80, "number") { ReadOnly = true }, new("tg", "Tồn (kg)", 100, "number") { ReadOnly = true },
                new("dx", "Đã xuất GC (kg)", 110, "number") { ReadOnly = true }, new("x", "Xuất (kiện)", 90, "number"), new("xg", "Kg xuất", 100, "number") { ReadOnly = true },
            };
            _cK = 9;
            _filling = true;
            try
            {
                _m.Load(cols, _rows.Select(i =>
                {
                    var l = LiveOf(i.Key);
                    return new[] { i.Ma, l?.Ten is { Length: > 0 } t ? t : i.Ten, l?.Size is { Length: > 0 } z ? z : i.Size, i.Dt, i.Hd, VtShort(l?.Vt), l is null ? "0" : F(l.Kien, 2), l is null ? "0" : F(l.Kg, 2),
                        da.TryGetValue(i.Key, out var d) ? F(d.Kg, 2) : "", "", "" };
                }));
                _m.ReadOnly = !Svc.CanEdit;
            }
            finally { _filling = false; }
            _g.CheckCol = _cK; _g.Refresh();
            _lsx.ItemsSource = LsxList();
            Total();
        }
        private static List<string> LsxList() => Svc.Xuats.OrderByDescending(x => x.Ngay, StringComparer.Ordinal).Select(x => x.Lsx)
            .Concat(Svc.TpItems.Select(i => i.Lsx)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private List<GcXuat> Draft(out List<string> errs)
        {
            errs = new(); var o = new List<GcXuat>(); var ngay = IsoOf(_ngay); var lsx = (_lsx.Text ?? "").Trim();
            for (var r = 0; r < _rows.Count && r < _m.RowCount; r++)
            {
                var v = _m.Get(r, _cK).Trim(); if (v.Length == 0) continue;
                if (ParseNum(v) is not { } k || k < 0) { errs.Add($"Dòng {r + 1}: số kiện «{v}» không đọc được."); continue; }
                if (k <= 0) continue;
                var i = _rows[r]; var l = LiveOf(i.Key);
                o.Add(new GcXuat { Ngay = ngay, Lsx = lsx, Ma = i.Ma, Dt = i.Dt, Hd = i.Hd, Ten = l?.Ten is { Length: > 0 } t ? t : i.Ten, Size = l?.Size is { Length: > 0 } z ? z : i.Size, Kien = k, Kg = KgOf(l, k) });
            }
            return o;
        }
        private void Total()
        {
            var d = Draft(out _);
            _sum.Text = d.Count == 0 ? "" : $"  Đang chọn {d.Count} dòng · {F(d.Sum(x => x.Kien), 2)} kiện · {N(d.Sum(x => x.Kg))} kg";
            var over = d.Where(x => LiveOf(x.Key) is not { } l || x.Kien > l.Kien + 1e-6).Select(x => x.Ma).ToList();
            _msg.Foreground = AppTheme.Brush("#9A5B00");
            _msg.Text = over.Count > 0 ? $"Lưu ý: {string.Join(", ", over.Take(5))} xuất nhiều hơn tồn An An hiện tại (vẫn ghi được — Gia công chỉ theo dõi)." : "";
        }
        private async Task Ghi()
        {
            var d = Draft(out var errs); errs.AddRange(Check(d).Where(e => !errs.Contains(e)));
            if (d.Any(x => x.Kg <= 0)) errs.Add($"Chưa biết kg / kiện của {string.Join(", ", d.Where(x => x.Kg <= 0).Select(x => x.Ma).Take(5))} (không còn tồn / thiếu trọng lượng ở Tồn kho An An).");
            if (errs.Count > 0) { _msg.Text = string.Join("\n", errs.Distinct()); _msg.Foreground = AppTheme.Danger; return; }
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.GhiXuat(d))))
            {
                var lsx = d[0].Lsx; var ngay = d[0].Ngay;
                Paint(true); RaiseChanged();
                _msg.Foreground = AppTheme.Brush("#1E7B4A");
                _msg.Text = $"✓ Đã ghi {d.Count} dòng xuất ngày {Dmy(ngay)} cho LSX {lsx} ({F(d.Sum(x => x.Kien), 2)} kiện · {N(d.Sum(x => x.Kg))} kg) — xem ở Nhật ký xuất / Định mức.";
            }
        }
    }

    // ================================================================== NHẬT KÝ XUẤT

    private sealed class LogPanel : UserControl
    {
        private readonly ComboBox _lsx = new() { Width = 170 };
        private readonly TextBox _q = new() { Width = 200, Watermark = "Tìm mã / tên / hợp đồng…" };
        private readonly CalendarDatePicker _from = Date(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-2)), _to = Date();
        private readonly GridModel _m = new() { ReadOnly = true }; private readonly SheetGrid _g;
        private readonly TextBlock _sum = SumText();
        private List<GcXuat> _shown = new();
        private List<string> _lsxs = new();
        private bool _busy;

        public LogPanel()
        {
            _g = new SheetGrid(_m) { SpareRows = 0, RowChecks = Svc.CanEdit, MinRows = 8, EmptyText = "Chưa có lần xuất nào trong khoảng ngày này." };
            _lsx.SelectionChanged += (_, e) => { e.Handled = true; if (!_busy) PaintRows(); };
            _q.TextChanged += (_, _) => PaintRows(); _from.SelectedDateChanged += (_, _) => PaintRows(); _to.SelectedDateChanged += (_, _) => PaintRows();
            var bar = new ToolRow(); bar.Children.Add(Lb("Từ")); bar.Children.Add(_from); bar.Children.Add(Lb("đến")); bar.Children.Add(_to); bar.Children.Add(_lsx); bar.Children.Add(_q);
            bar.Children.Add(_sum); bar.Children.Add(ToolRow.Gap());
            if (Svc.CanEdit) bar.Children.Add(ToolRow.More(Btn("Xóa dòng đã chọn", Delete)));
            if (Svc.CanExport) bar.Children.Add(Btn("Xuất Excel", () => Export(this, _m, "NhatKyXuat_GiaCong")));
            Content = Page(bar, Muted("Mỗi lần «Ghi xuất» thành các dòng ở đây (không có số phiếu). Ghi nhầm: tích dòng › Xóa dòng đã chọn rồi ghi lại."), Framed(_g));
        }
        public void Paint()
        {
            var cur = _lsx.SelectedIndex > 0 && _lsx.SelectedIndex <= _lsxs.Count ? _lsxs[_lsx.SelectedIndex - 1] : null;
            _busy = true;
            _lsxs = Svc.Xuats.Select(x => x.Lsx).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
            _lsx.ItemsSource = new[] { "Tất cả LSX" }.Concat(_lsxs).ToList();
            _lsx.SelectedIndex = cur is not null && _lsxs.IndexOf(cur) is var i && i >= 0 ? i + 1 : 0;
            _busy = false;
            PaintRows();
        }
        private void PaintRows()
        {
            string f = IsoOf(_from), t = IsoOf(_to), q = Q(_q);
            var lsx = _lsx.SelectedIndex > 0 && _lsx.SelectedIndex <= _lsxs.Count ? _lsxs[_lsx.SelectedIndex - 1] : null;
            _shown = Svc.Xuats.Where(x => string.CompareOrdinal(x.Ngay, f) >= 0 && string.CompareOrdinal(x.Ngay, t) <= 0 && (lsx is null || SameLsx(x.Lsx, lsx)) && Hit(q, x.Ma, x.Ten, x.Size, x.Dt, x.Hd, x.Lsx))
                .OrderByDescending(x => x.Ngay, StringComparer.Ordinal).ThenByDescending(x => x.Luc, StringComparer.Ordinal).ThenBy(x => x.Ma, StringComparer.Ordinal).ToList();
            _m.Load(new[]
            {
                new GridColumn("d", "Ngày xuất", 90), new GridColumn("lsx", "LSX", 100), new GridColumn("ma", "Mã hàng", 120), new GridColumn("ten", "Tên hàng", 200),
                new GridColumn("size", "Size", 70), new GridColumn("dt", "Đặc tính", 100), new GridColumn("hd", "Hợp đồng", 95),
                new GridColumn("k", "Kiện", 75, "number"), new GridColumn("kg", "Kg", 100, "number"), new GridColumn("u", "Người ghi", 100),
            }, _shown.Select(x => new[] { Dmy(x.Ngay), x.Lsx, x.Ma, x.Ten, x.Size, x.Dt, x.Hd, F(x.Kien, 2), F(x.Kg, 2), x.Nguoi }));
            _g.Refresh();
            _sum.Text = $"  {_shown.Count} dòng · {F(_shown.Sum(x => x.Kien), 2)} kiện · {N(_shown.Sum(x => x.Kg))} kg";
        }
        private async Task Delete()
        {
            var p = _g.PickedRows.Where(r => r >= 0 && r < _shown.Count).Select(r => _shown[r]).ToList();
            if (p.Count == 0) { await Ui.Message(this, "Chọn (tích hoặc bôi đen) dòng cần xóa."); return; }
            if (!await Ui.Confirm(this, $"Xóa {p.Count} dòng nhật ký xuất ({N(p.Sum(x => x.Kg))} kg)?", "Xóa dòng xuất", "Xóa")) return;
            var ids = p.Select(x => x.Id).ToList();
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.XoaXuat(ids)))) RaiseChanged();
        }
    }

    // ================================================================== ĐỊNH MỨC THEO LSX

    private sealed class DinhMucPanel : UserControl
    {
        private readonly GridModel _m = new() { ReadOnly = true }; private readonly SheetGrid _g;
        private readonly GridModel _mn = new() { ReadOnly = true }; private readonly SheetGrid _gn;
        private readonly GridModel _mt = new(); private readonly SheetGrid _gt;
        private readonly TextBlock _sum = SumText();
        private readonly TextBlock _head = new() { FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        private List<GcDm> _rows = new();
        private List<GcItem> _tps = new();
        private string _sel = "";
        private bool _filling;

        public DinhMucPanel()
        {
            _g = new SheetGrid(_m) { SpareRows = 0, EmptyText = "Chưa có lần xuất nguyên liệu / thành phẩm nào ghi LSX." };
            _gn = new SheetGrid(_mn) { SpareRows = 0, EmptyText = "LSX này chưa xuất nguyên liệu." };
            _gt = new SheetGrid(_mt) { SpareRows = 0, EmptyText = "Chưa gắn thành phẩm. Nạp ở tab Tồn kho › Thành phẩm." };
            _g.SelectionChanged += () => { var r = _g.Row; if (r >= 0 && r < _rows.Count && _rows[r].Lsx != _sel) { _sel = _rows[r].Lsx; PaintDetail(); } };
            _gt.CheckFill = r => r >= 0 && r < _tps.Count ? F(_tps[r].Kg, 2) : "";
            _mt.Changed += OnTick;
            var bar = new ToolRow(); bar.Children.Add(_sum); bar.Children.Add(ToolRow.Gap());
            if (Svc.CanExport) bar.Children.Add(Btn("Xuất Excel", () => Export(this, _m, "DinhMuc_GiaCong")));

            var nlBox = new DockPanel(); var nlH = new TextBlock { Text = "① Nguyên liệu đã xuất (Nhật ký xuất)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(nlH, Dock.Top); nlBox.Children.Add(nlH); nlBox.Children.Add(Framed(_gn));
            var tpBox = new DockPanel(); var tpH = new TextBlock { Text = "② Thành phẩm lên lại (Tồn kho An An) — bỏ tích dòng không thuộc LSX này", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(tpH, Dock.Top); tpBox.Children.Add(tpH); tpBox.Children.Add(Framed(_gt));
            var det = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
            Grid.SetColumn(nlBox, 0); det.Children.Add(nlBox); Grid.SetColumn(tpBox, 2); det.Children.Add(tpBox);
            var (view, toggle) = Ui.SplitDetail("giacong-dm", Framed(_g), det, _head, "Hiện chi tiết LSX");
            bar.Children.Insert(0, toggle);
            Content = Page(bar, Muted("Định mức = kg nguyên liệu đã xuất ÷ kg thành phẩm lên lại (kg NL cho 1 kg TP). Thu hồi = TP ÷ NL, hao hụt = 1 − TP ÷ NL. Chỉ để theo dõi, không cảnh báo."), view);
        }

        public void Paint()
        {
            _rows = DinhMuc(Svc.Xuats, Svc.Items);
            _m.Load(new[]
            {
                new GridColumn("lsx", "LSX", 110), new GridColumn("d", "Ngày xuất NL", 170), new GridColumn("n", "Lần xuất", 70, "number"),
                new GridColumn("nl", "NL đã xuất (kg)", 120, "number"), new GridColumn("tp", "TP lên lại (kg)", 120, "number"),
                new GridColumn("dm", "Định mức (NL ÷ TP)", 130, "number"), new GridColumn("th", "Thu hồi", 90), new GridColumn("hh", "Hao hụt", 90),
            }, _rows.Select(d => new[]
            {
                d.Lsx, d.NgayTu.Length == 0 ? "" : d.NgayTu == d.NgayDen ? Dmy(d.NgayTu) : Dmy(d.NgayTu) + " – " + Dmy(d.NgayDen), d.LanXuat > 0 ? d.LanXuat.ToString(Ic) : "",
                d.NlKg > 0 ? F(d.NlKg, 2) : "", d.TpKg > 0 ? F(d.TpKg, 2) : "chưa gắn", F(d.DinhMuc, 4), Pct(d.ThuHoi), Pct(d.HaoHut),
            }));
            _g.Refresh();
            var ok = _rows.Where(d => d.DinhMuc is not null).ToList();
            double nl = ok.Sum(d => d.NlKg), tp = ok.Sum(d => d.TpKg);
            _sum.Text = $"  {_rows.Count} LSX" + (tp > 0 ? $" · chung {ok.Count} LSX đủ số: NL {N(nl)} kg ÷ TP {N(tp)} kg = {F(nl / tp, 4)}, hao hụt {Pct(Math.Round((1 - tp / nl) * 100, 2))}" : "");
            if (_rows.All(d => d.Lsx != _sel)) _sel = _rows.FirstOrDefault()?.Lsx ?? "";
            var i = _rows.FindIndex(d => d.Lsx == _sel); if (i >= 0) _g.Select(i, 0);
            PaintDetail();
        }

        private void PaintDetail()
        {
            var d = _rows.FirstOrDefault(x => x.Lsx == _sel);
            static string Or(string s) => s.Length > 0 ? s : "—";
            _head.Text = d is null ? "Chọn 1 LSX ở bảng trên." : $"Đang xem {d.Lsx}: NL {N(d.NlKg)} kg ÷ TP {N(d.TpKg)} kg = định mức {Or(F(d.DinhMuc, 4))} · thu hồi {Or(Pct(d.ThuHoi))} · hao hụt {Or(Pct(d.HaoHut))}";
            var xs = Svc.Xuats.Where(x => SameLsx(x.Lsx, _sel)).OrderBy(x => x.Ngay, StringComparer.Ordinal).ToList();
            _mn.Load(new[] { new GridColumn("d", "Ngày", 85), new GridColumn("ma", "Mã hàng", 110), new GridColumn("ten", "Tên hàng", 170), new GridColumn("size", "Size", 60),
                new GridColumn("k", "Kiện", 65, "number"), new GridColumn("kg", "Kg", 90, "number") },
                xs.Select(x => new[] { Dmy(x.Ngay), x.Ma, x.Ten, x.Size, F(x.Kien, 2), F(x.Kg, 2) }));
            _gn.Refresh();
            _tps = Svc.TpItems.Where(t => SameLsx(t.Lsx, _sel)).OrderBy(t => t.Ma, StringComparer.Ordinal).ToList();
            _filling = true;
            try
            {
                _mt.Load(new[] { new GridColumn("ma", "Mã hàng", 110) { ReadOnly = true }, new GridColumn("ten", "Tên hàng", 170) { ReadOnly = true }, new GridColumn("size", "Size", 60) { ReadOnly = true },
                    new GridColumn("hd", "Hợp đồng", 85) { ReadOnly = true }, new GridColumn("kg", "Kg tính định mức", 120, "number") { ReadOnly = !Svc.CanEdit } },
                    _tps.Select(t => new[] { t.Ma, t.Ten, t.Size, t.Hd, t.Tinh ? F(t.Kg, 2) : "" }));
                _mt.ReadOnly = !Svc.CanEdit;
            }
            finally { _filling = false; }
            _gt.CheckCol = Svc.CanEdit ? 4 : -1; _gt.Refresh();
        }

        /// <summary>Tích / bỏ tích thành phẩm (cột Kg tính định mức) → lưu «tính / không tính» ngay. Gõ số khác = sửa kg đã gắn.</summary>
        private void OnTick()
        {
            if (_filling || !Svc.CanEdit) return;
            var ch = new Dictionary<string, (string?, bool?, double?, double?)>();
            for (var r = 0; r < _tps.Count && r < _mt.RowCount; r++)
            {
                var v = _mt.Get(r, 4).Trim(); var t = _tps[r];
                if (v.Length == 0) { if (t.Tinh) ch[t.Id] = (null, false, null, null); continue; }
                if (ParseNum(v) is not { } kg || kg <= 0) continue;
                if (!t.Tinh || Math.Abs(kg - t.Kg) > 1e-6) ch[t.Id] = (null, true, null, kg);
            }
            if (ch.Count == 0) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(async () => { if (await Ui.RunAsync(this, () => Task.Run(() => Svc.UpdateTp(ch, "Định mức: chọn thành phẩm tính")))) RaiseChanged(); });
        }
    }
}
