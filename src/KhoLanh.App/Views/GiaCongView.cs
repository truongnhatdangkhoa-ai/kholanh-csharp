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
/// GIA CÔNG (1.395, theo mẫu người dùng duyệt 10/12/2026): Nhập (nguyên liệu nội địa / nhập khẩu, bảng gõ như Excel) · Xuất (xả nguyên liệu ra làm hàng,
/// chọn từ bảng tồn, ghi LSX) · Nhập TP (lên lại thành phẩm theo LSX) · Xuất Khẩu (chọn từ bảng tồn thành phẩm) · Tồn Kho (hiện tại + theo từng ngày) ·
/// Định mức (NL đã xả ÷ TP đã lên lại theo LSX / mặt hàng, chỉ hiện % hao hụt) · Danh sách phiếu.
/// </summary>
public sealed class GiaCongView : UserControl, IPage, IReloadOnShow
{
    public string Title => "Gia công";
    public string Subtitle => "Nhập nguyên liệu › xả nguyên liệu làm hàng › nhập lại thành phẩm › xuất khẩu, theo dõi tồn và định mức theo LSX.";

    internal static GiaCongService Svc => App.Services.GiaCong;
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
    internal static event Action? Changed;
    internal static void RaiseChanged() => Changed?.Invoke();
    private readonly List<Action> _refresh = new();
    private readonly TabControl _tabs = new();
    private readonly Dictionary<string, PhieuPanel> _panels = new();
    private bool _loaded;
    public const int TNhap = 0, TXuat = 1, TNhapTp = 2, TXuatKhau = 3, TTon = 4, TDinhMuc = 5, TPhieu = 6;

    public GiaCongView()
    {
        void Tab(string h, Control c, Action refresh) { _tabs.Items.Add(new TabItem { Header = h, Content = c }); _refresh.Add(refresh); }
        foreach (var (loai, h) in new[] { (Nhap, "Nhập"), (Xuat, "Xuất"), (NhapTp, "Nhập TP"), (XuatKhau, "Xuất Khẩu") })
        { var p = new PhieuPanel(loai); _panels[loai] = p; Tab(h, p, p.Reload); }
        var ton = new TonPanel(); Tab("Tồn Kho", ton, ton.Paint);
        var dm = new DinhMucPanel(); Tab("Định mức", dm, dm.Paint);
        SrcReady += () => { if (_loaded) { ton.Paint(); dm.Paint(); } };
        var ds = new DanhSachPanel(OpenPhieu); Tab("Danh sách phiếu", ds, ds.Paint);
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

    // ------------------------------------------------------------------ 1.402: số liệu từ tồn kho An An (gợi ý mã + tự điền tên / đặc tính / hợp đồng / vị trí)

    internal static List<GcSrc> Src = new();
    internal static Dictionary<string, List<GcSrc>> SrcIdx = new();
    private static DateTime _srcAt;
    internal static event Action? SrcReady;
    /// <summary>Nạp ngầm tồn kho An An (Tồn vị trí + Load Data, theo quyền xem) + Danh mục mã hàng; giữ 5 phút.</summary>
    internal static void LoadSrc(bool force = false)
    {
        if (!force && Src.Count > 0 && (DateTime.Now - _srcAt).TotalMinutes < 5) return;
        _srcAt = DateTime.Now;
        var s = App.Services;
        Task.Run(() =>
        {
            try
            {
                var data = new Core.TimNhanh.GsService(s).Build();
                var list = GcNguon.Build(data.Rows, Core.Entry.MaGoiY.ReadCatalog(s.Lan)); var idx = GcNguon.Index(list);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { Src = list; SrcIdx = idx; SrcReady?.Invoke(); });
            }
            catch { /* gợi ý chỉ để tiện, lỗi thì thôi */ }
        });
    }

    private void OpenPhieu(string loai, string so)
    {
        var idx = Array.IndexOf(Loais, loai); if (idx < 0) return;
        _tabs.SelectedIndex = idx; _panels[loai].OpenSo(so);
    }

    private static string N(double v) => F(v, 2);
    private static TextBlock Muted(string t) => new() { Text = t, FontSize = 12, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };

    // ================================================================== PHIẾU (Nhập · Xuất · Nhập TP · Xuất Khẩu)

    private sealed class PhieuPanel : UserControl
    {
        private readonly string _loai;
        private bool IsOut => _loai is Xuat or XuatKhau;
        private readonly CalendarDatePicker _ngay = Date();
        private readonly TextBox _so = new() { Width = 140 }, _ct = new() { Width = 160, Watermark = "Số tờ khai / hóa đơn" }, _cont = new() { Width = 150, Watermark = "Số cont / xe" };
        private readonly ComboBox _nguon = new() { ItemsSource = Nguons, SelectedIndex = 0, Width = 120 };
        private readonly AutoCompleteBox _lsx = new() { Width = 150, Watermark = "LSX làm hàng", FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0 };
        private readonly GridModel _m = new(); private readonly SheetGrid _g;
        private readonly TextBlock _msg = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _head = new() { FontSize = 15, FontWeight = FontWeight.Bold };
        private List<GcPhieu> _all = new();
        private GcPhieu? _cur;
        private List<string> _ids = new();          // phiếu nhập: id dòng theo hàng lưới
        private List<GcTon> _ton = new();           // phiếu xuất: dòng tồn theo hàng lưới
        private string[] _keys = Array.Empty<string>();

        public PhieuPanel(string loai)
        {
            _loai = loai;
            _g = new SheetGrid(_m) { SpareRows = IsOut ? 0 : 12 };
            // 1.397: phiếu đang soạn dở → quay lại module (dữ liệu vừa đổi) KHÔNG mở lại phiếu đã lưu / phiếu mới đè lên
            _m.Changed += () => { if (!_filling) _edited = true; };
            // 1.402: so với giá trị đã nạp — TextChanged của ô chữ tự bắn 1 lần khi gắn vào màn hình (ngoài _filling) làm mọi tab tưởng đang soạn dở
            // → lưu phiếu nhập xong tab Xuất không nạp lại bảng tồn.
            _ct.TextChanged += (_, _) => { if (!_filling && (_ct.Text ?? "") != _ctClean) _edited = true; };
            _cont.TextChanged += (_, _) => { if (!_filling && (_cont.Text ?? "") != _contClean) _edited = true; };
            _ngay.SelectedDateChanged += (_, _) => { if (_cur is null) _so.Text = NextSo(Svc.Lines, _loai, IsoOf(_ngay)); };
            _m.Changed += () => { if (IsOut) Total(); };
            if (!IsOut)
            {   // 1.402: cột mã gợi ý từ tồn kho An An; chọn gợi ý = điền tên / đặc tính / hợp đồng / vị trí của đúng dòng tồn đó
                _g.Suggest = (c, text) => c != Col("ma") ? Array.Empty<SheetGrid.GridSuggestion>() : GcNguon.Search(Src, text).Select(x => new SheetGrid.GridSuggestion(x.Ma,
                    x.Ma + (x.Vt.Length > 0 ? "  ·  " + x.Vt : ""),
                    string.Join(" · ", new[] { x.Ten, x.Dt, x.Hd.Length > 0 ? "HĐ " + x.Hd : "", x.CoTon ? $"tồn {F(x.Ton, 2)} kiện / {N(x.Kg)} kg" : "", x.Nguon }.Where(t => t.Length > 0)), x)).ToList();
                _g.SuggestionPicked += (r, c, it) =>
                {
                    if (it.Tag is not GcSrc x) return;
                    var cells = new List<(int, int, string)> { (r, Col("ten"), x.Ten), (r, Col("dt"), x.Dt), (r, Col("hd"), x.Hd), (r, Col("vt"), x.Vt) };
                    _m.SetCells(cells.Where(t => t.Item2 >= 0));
                };
                _m.Derive = DeriveIn;
                _g.CellBackground = (r, c) => c == Col("ma") && Src.Count > 0 && _m.Get(r, c).Trim() is { Length: > 0 } ma && !GcNguon.Known(SrcIdx, ma) ? UnknownBg : null;
                SrcReady += () => _g.Refresh();
            }

            // 1.398: bỏ cột danh sách phiếu bên trái (người dùng) — tìm / mở phiếu ở tab «Danh sách phiếu»; phiếu chiếm hết chiều ngang.
            var bar = new ToolRow();
            bar.Children.Add(Lb("Ngày")); bar.Children.Add(_ngay); bar.Children.Add(Lb("Số phiếu")); bar.Children.Add(_so);
            if (loai == Nhap) { bar.Children.Add(Lb("Nguồn")); bar.Children.Add(_nguon); bar.Children.Add(_ct); }
            if (loai == Xuat) { bar.Children.Add(Lb("Xả cho")); bar.Children.Add(_lsx); }
            if (loai == XuatKhau) bar.Children.Add(_cont);
            bar.Children.Add(ToolRow.Gap());
            if (Svc.CanEdit) { bar.Children.Add(ToolRow.More(Btn("Xóa phiếu", Delete))); bar.Children.Add(Btn("➕ Phiếu mới", New, "Lập phiếu " + Ten + " mới (phiếu cũ mở lại ở tab Danh sách phiếu)")); bar.Children.Add(Btn("💾 Lưu phiếu", Save, primary: true)); }
            var top = new StackPanel { Spacing = 6 }; top.Children.Add(_head); top.Children.Add(bar);
            top.Children.Add(Muted(loai switch
            {
                Nhap => "Gõ mã → gợi ý từ tồn kho An An (mã · vị trí · đặc tính · hợp đồng), chọn để tự điền. Dán nhiều dòng từ Excel (Ctrl + V). Mã nền vàng = không có trong tồn kho An An / Danh mục mã hàng.",
                Xuat => "Bảng tồn nguyên liệu theo mã + vị trí: gõ số kiện xả ở cột cuối, hoặc tích ô đầu dòng = xả hết dòng đó. Net tính theo net bình quân / kiện của dòng tồn.",
                NhapTp => "Mỗi dòng ghi LSX; mã thành phẩm gợi ý từ tồn kho An An (chọn để điền tên / đặc tính / hợp đồng / vị trí), để trống thì lấy theo lần nhập TP trước của LSX đó. Thành phẩm vào chung khu với hàng chính.",
                _ => "Bảng tồn thành phẩm theo LSX + mã + vị trí: gõ số kiện xuất ở cột cuối, hoặc tích ô đầu dòng = xuất hết. Phiếu in ở Phiếu xuất kho «Xuất khẩu An An».",
            }));
            var editor = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
            editor.Children.Add(top);
            var gf = Framed(_g); gf.Margin = new Thickness(0, 6); Grid.SetRow(gf, 1); editor.Children.Add(gf);
            var ms = new ScrollViewer { Content = _msg, MaxHeight = 110 }; Grid.SetRow(ms, 2); editor.Children.Add(ms);
            Content = editor;
        }
        private static readonly IBrush UnknownBg = AppTheme.Brush("#FFF2D6");
        private int Col(string k) => Array.IndexOf(_keys, k);

        /// <summary>1.402: gõ / dán mã → tự điền Tên (luôn) + Đặc tính / Hợp đồng / Vị trí (ô trống, mã chỉ có 1 giá trị); gõ kiện → Net = kiện × kg/kiện của tồn (ô Net trống).</summary>
        private IEnumerable<(int r, int c, string v)> DeriveIn(IReadOnlyList<(int r, int c, string before, string after)> cells)
        {
            int cMa = Col("ma"), cTen = Col("ten"), cDt = Col("dt"), cHd = Col("hd"), cVt = Col("vt"), cK = Col("kien"), cN = Col("net");
            var o = new List<(int, int, string)>();
            if (cMa < 0 || SrcIdx.Count == 0) return o;
            foreach (var (r, c, before, after) in cells)
            {
                if (c == cMa && after.Trim().Length > 0 && after.Trim() != before.Trim())
                {
                    var (ten, dt, hd, vt) = GcNguon.Fill(SrcIdx, after);
                    if (ten.Length > 0) o.Add((r, cTen, ten));
                    if (dt.Length > 0 && _m.Get(r, cDt).Trim().Length == 0) o.Add((r, cDt, dt));
                    if (hd.Length > 0 && _m.Get(r, cHd).Trim().Length == 0) o.Add((r, cHd, hd));
                    if (vt.Length > 0 && _m.Get(r, cVt).Trim().Length == 0) o.Add((r, cVt, vt));
                }
                if (c == cK && cN >= 0 && _m.Get(r, cN).Trim().Length == 0 && ParseNum(after) is { } k && k > 0
                    && GcNguon.TlOf(SrcIdx, _m.Get(r, cMa), _m.Get(r, cVt)) is var tl && tl > 0)
                    o.Add((r, cN, F(Math.Round(k * tl, 4), 4)));
            }
            return o;
        }

        private string Ten => _loai switch { Nhap => "nhập nguyên liệu", Xuat => "xả nguyên liệu", NhapTp => "nhập thành phẩm", _ => "xuất khẩu" };

        public void Reload()
        {
            _all = Phieus(Svc.Lines, _loai);
            _lsx.ItemsSource = Svc.LsxMatHang().Keys.OrderByDescending(x => x, StringComparer.Ordinal).ToList();
            if (_edited) return;   // 1.397: giữ phiếu đang soạn dở
            if (_cur is not null && _all.FirstOrDefault(p => p.So == _cur.So) is { } again) Open(again); else New();
        }
        public void OpenSo(string so) { if (_all.FirstOrDefault(p => p.So == so) is { } p) Open(p); }
        private bool _filling, _edited;
        private string _ctClean = "", _contClean = "";
        /// <summary>1.397: phiếu đang soạn có thay đổi chưa lưu.</summary>
        internal bool Edited => _edited;
        private void New() { _filling = true; try { NewCore(); } finally { _filling = false; _edited = false; _ctClean = _ct.Text ?? ""; _contClean = _cont.Text ?? ""; } }
        private void Open(GcPhieu p) { _filling = true; try { OpenCore(p); } finally { _filling = false; _edited = false; _ctClean = _ct.Text ?? ""; _contClean = _cont.Text ?? ""; } }
        private void NewCore()
        {
            _cur = null; _ngay.SelectedDate = DateTime.Today;
            _so.Text = NextSo(Svc.Lines, _loai, Core.SoKho.SoKhoCore.Iso(DateTime.Today)); _ct.Text = ""; _cont.Text = ""; _lsx.Text = ""; _nguon.SelectedIndex = 0;
            _head.Text = "Phiếu " + Ten + " mới"; Fill(null); _msg.Text = "";
        }
        private void OpenCore(GcPhieu p)
        {
            _cur = p; var l = p.Lines[0];
            _ngay.SelectedDate = DateTime.TryParseExact(p.Ngay, "yyyy-MM-dd", Ic, DateTimeStyles.None, out var d) ? d : DateTime.Today;
            _so.Text = p.So; _ct.Text = l.ChungTu; _cont.Text = l.Cont; _lsx.Text = l.Lsx; _nguon.SelectedIndex = Math.Max(0, Array.IndexOf(Nguons, l.Nguon));
            _head.Text = $"Phiếu {Ten} {p.So} · {Dmy(p.Ngay)}" + (l.Nguoi.Length > 0 ? " · " + l.Nguoi : "");
            Fill(p); _msg.Text = "";
        }

        /// <summary>Phiếu nhập: các dòng của phiếu. Phiếu xuất: bảng tồn (không tính chính phiếu đang mở) + cột số kiện xuất điền sẵn.</summary>
        private void Fill(GcPhieu? p)
        {
            if (!IsOut)
            {
                _keys = _loai == Nhap ? new[] { "ma", "ten", "dt", "hd", "kien", "net", "vt", "gc" } : new[] { "lsx", "ma", "ten", "dt", "hd", "kien", "net", "vt", "gc" };
                var cols = _keys.Select(k => k switch
                {
                    "ma" => new GridColumn(k, _loai == Nhap ? "Mã nguyên liệu" : "Mã thành phẩm", 190), "lsx" => new GridColumn(k, "LSX", 110),
                    "ten" => new GridColumn(k, "Tên hàng", 200), "dt" => new GridColumn(k, "Đặc tính", 110), "hd" => new GridColumn(k, "Hợp đồng", 110),
                    "kien" => new GridColumn(k, "Kiện", 80, "number"), "net" => new GridColumn(k, "Net (kg)", 100, "number"),
                    "vt" => new GridColumn(k, "Vị trí", 110), _ => new GridColumn(k, "Ghi chú", 200),
                });
                var ls = p?.Lines ?? new List<GcLine>(); _ids = ls.Select(l => l.Id).ToList();
                _m.Load(cols, ls.Select(l => _keys.Select(k => k switch { "ma" => l.Ma, "lsx" => l.Lsx, "ten" => l.Ten, "dt" => l.Dt, "hd" => l.Hd, "kien" => F(l.Kien, 2), "net" => F(l.Net, 4), "vt" => l.ViTri, _ => l.GhiChu })));
                _m.ReadOnly = !Svc.CanEdit; _g.CheckCol = -1;
            }
            else
            {
                var mine = p?.Lines.Select(l => l.Id).ToHashSet() ?? new HashSet<string>();
                var baseLines = Svc.Lines.Where(l => !mine.Contains(l.Id)).ToList();
                _ton = (_loai == Xuat ? TonNl(baseLines) : TonTp(baseLines)).Where(t => t.Kien > 1e-6 || (p?.Lines.Any(l => Same(l, t)) ?? false)).ToList();
                var take = _ton.Select(t => p?.Lines.Where(l => Same(l, t)).Sum(l => l.Kien) ?? 0).ToList();
                var cols = new List<GridColumn>();
                if (_loai == XuatKhau) cols.Add(new GridColumn("lsx", "LSX", 110) { ReadOnly = true });
                cols.Add(new GridColumn("ma", _loai == Xuat ? "Mã nguyên liệu" : "Mã thành phẩm", 180) { ReadOnly = true });
                cols.Add(new GridColumn("ten", "Tên hàng", 180) { ReadOnly = true });
                cols.Add(new GridColumn("dt", "Đặc tính", 100) { ReadOnly = true });
                cols.Add(new GridColumn("hd", "Hợp đồng", 100) { ReadOnly = true });
                cols.Add(new GridColumn("vt", "Vị trí", 100) { ReadOnly = true });
                if (_loai == Xuat) cols.Add(new GridColumn("ct", "Tờ khai / hóa đơn", 170) { ReadOnly = true });
                cols.Add(new GridColumn("tk", "Tồn kiện", 80, "number") { ReadOnly = true });
                cols.Add(new GridColumn("tn", "Tồn net (kg)", 100, "number") { ReadOnly = true });
                cols.Add(new GridColumn("x", (_loai == Xuat ? "Xả" : "Xuất") + " (kiện)", 95, "number"));
                _m.Load(cols, _ton.Select((t, i) =>
                {
                    var r = new List<string>(); if (_loai == XuatKhau) r.Add(t.Lsx);
                    r.Add(t.Ma); r.Add(t.Ten); r.Add(t.Dt); r.Add(t.Hd); r.Add(t.ViTri); if (_loai == Xuat) r.Add(t.ChungTu);
                    r.Add(F(t.Kien, 2)); r.Add(F(t.Net, 2)); r.Add(take[i] > 0 ? F(take[i], 2) : ""); return r;
                }));
                _m.ReadOnly = !Svc.CanEdit;
                _g.CheckCol = cols.Count - 1; _g.CheckFill = r => r >= 0 && r < _ton.Count ? F(_ton[r].Kien, 2) : "";
                _g.EmptyText = _loai == Xuat ? "Không còn nguyên liệu tồn." : "Không còn thành phẩm tồn.";
            }
            _g.Refresh(); if (IsOut) Total();
        }
        private bool Same(GcLine l, GcTon t) => SameTon(l, t, _loai == XuatKhau);

        private void Total()
        {
            if (!IsOut || _m.ColCount == 0) return;
            var d = DraftOut(out _); _msg.Foreground = AppTheme.Brush("#5D6B78");
            _msg.Text = d.Count == 0 ? "Chưa chọn dòng nào." : $"Đã chọn {d.Count} dòng · {F(d.Sum(l => l.Kien), 2)} kiện · {N(d.Sum(l => l.Net))} kg.";
        }

        private List<GcLine> DraftOut(out List<string> errs)
        {
            errs = new(); var o = new List<GcLine>(); var c = _m.ColCount - 1; var ngay = IsoOf(_ngay);
            for (var r = 0; r < _ton.Count && r < _m.RowCount; r++)
            {
                var v = _m.Get(r, c).Trim(); if (v.Length == 0) continue;
                if (ParseNum(v) is not { } k || k < 0) { errs.Add($"Dòng {r + 1}: số kiện «{v}» không đọc được."); continue; }
                if (k <= 0) continue;
                var t = _ton[r];
                var old = _cur?.Lines.FirstOrDefault(l => Same(l, t));
                o.Add(new GcLine
                {
                    Id = old?.Id ?? "", Loai = _loai, So = (_so.Text ?? "").Trim(), Ngay = ngay, Lsx = _loai == Xuat ? (_lsx.Text ?? "").Trim() : t.Lsx, Ma = t.Ma, ViTri = t.ViTri, Ten = t.Ten, Dt = t.Dt, Hd = t.Hd,
                    ChungTu = t.ChungTu, Cont = _loai == XuatKhau ? (_cont.Text ?? "").Trim() : "", Kien = k, Net = NetOf(t, k), Nguoi = old?.Nguoi ?? "",
                });
            }
            return o;
        }
        private List<GcLine> DraftIn(out List<string> errs)
        {
            var bad = new List<string>(); errs = bad; var o = new List<GcLine>(); var ngay = IsoOf(_ngay); var mh = Svc.LsxMatHang();
            string Get(int r, string k) => Array.IndexOf(_keys, k) is var c && c >= 0 ? _m.Get(r, c).Trim() : "";
            for (var r = 0; r < _m.RowCount; r++)
            {
                if (_keys.All(k => Get(r, k).Length == 0)) continue;
                var row = r; double Num(string k) { var s = Get(row, k); if (s.Length == 0) return 0; if (ParseNum(s) is { } d) return d; bad.Add($"Dòng {row + 1}: «{s}» không phải số."); return 0; }
                var keep = r < _ids.Count ? _cur?.Lines.FirstOrDefault(l => l.Id == _ids[r]) : null;
                var lsx = Get(r, "lsx"); var ma = Get(r, "ma"); if (ma.Length == 0 && lsx.Length > 0) ma = mh.GetValueOrDefault(lsx, "");
                var ten = Get(r, "ten"); if (ten.Length == 0 && ma.Length > 0) ten = GcNguon.Fill(SrcIdx, ma).Ten;
                o.Add(new GcLine
                {
                    Id = keep?.Id ?? "", Loai = _loai, So = (_so.Text ?? "").Trim(), Ngay = ngay, Nguon = _loai == Nhap ? Nguons[Math.Max(0, _nguon.SelectedIndex)] : "",
                    ChungTu = _loai == Nhap ? (_ct.Text ?? "").Trim() : "", Lsx = lsx, Ma = ma, Ten = ten, Dt = Get(r, "dt"), Hd = Get(r, "hd"), Kien = Num("kien"), Net = Num("net"), ViTri = Get(r, "vt"), GhiChu = Get(r, "gc"), Nguoi = keep?.Nguoi ?? "",
                });
            }
            return o;
        }

        private async Task Save()
        {
            var d = IsOut ? DraftOut(out var errs) : DraftIn(out errs);
            if (_loai == Xuat && (_lsx.Text ?? "").Trim().Length == 0) errs.Add("Chưa ghi LSX (xả nguyên liệu làm hàng cho LSX nào).");
            if (d.Count == 0) errs.Add(IsOut ? "Chưa gõ số kiện ở dòng nào." : "Phiếu chưa có dòng nào.");
            if (errs.Count > 0) { _msg.Text = string.Join("\n", errs); _msg.Foreground = AppTheme.Danger; return; }
            var rep = _cur?.Lines.Select(l => l.Id).ToList();
            string? so = null;
            if (await Ui.RunAsync(this, () => Task.Run(() => { so = Svc.SavePhieu(d, rep); })))
            {
                _cur = new GcPhieu(_loai, so!, "", new()); _edited = false; RaiseChanged();
                _msg.Text = $"✓ Đã lưu phiếu {so} ({d.Count} dòng · {N(d.Sum(l => l.Net))} kg)."; _msg.Foreground = AppTheme.Brush("#1E7B4A");
            }
        }
        private async Task Delete()
        {
            if (_cur is null || _cur.Lines.Count == 0) { New(); return; }
            if (!await Ui.Confirm(this, $"Xóa phiếu {_cur.So} ({_cur.Lines.Count} dòng)?", "Xóa phiếu", "Xóa")) return;
            var so = _cur.So;
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.DeletePhieu(_loai, so)))) { _cur = null; RaiseChanged(); }
        }
    }

    // ================================================================== TỒN KHO (hiện tại · theo từng ngày)

    private sealed class TonPanel : UserControl
    {
        private readonly ComboBox _loai = new() { ItemsSource = new[] { "Nguyên liệu", "Thành phẩm" }, SelectedIndex = 0, Width = 140 };
        private readonly GridModel _m = new() { ReadOnly = true }; private readonly SheetGrid _g;
        private readonly ComboBox _loai2 = new() { ItemsSource = new[] { "Nguyên liệu", "Thành phẩm" }, SelectedIndex = 0, Width = 140 };
        private readonly ComboBox _key = new() { Width = 220 };
        private readonly CalendarDatePicker _from = Date(DateTime.Today.AddDays(-30)), _to = Date();
        private readonly CheckBox _all = new() { Content = "Cả ngày không phát sinh", VerticalAlignment = VerticalAlignment.Center };
        private readonly GridModel _m2 = new() { ReadOnly = true }; private readonly SheetGrid _g2;
        private readonly TextBlock _sum = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        private List<string> _keys = new();
        private bool _busy;

        public TonPanel()
        {
            _g = new SheetGrid(_m) { SpareRows = 0, EmptyText = "Không còn tồn." }; _g2 = new SheetGrid(_m2) { SpareRows = 0, EmptyText = "Chưa có phát sinh trong khoảng ngày này." };
            _loai.SelectionChanged += (_, e) => { e.Handled = true; Paint(); };
            _loai2.SelectionChanged += (_, e) => { e.Handled = true; if (!_busy) { FillKeys(); PaintNgay(); } };
            _key.SelectionChanged += (_, e) => { e.Handled = true; if (!_busy) PaintNgay(); };
            _from.SelectedDateChanged += (_, _) => PaintNgay(); _to.SelectedDateChanged += (_, _) => PaintNgay();
            _all.IsCheckedChanged += (_, _) => PaintNgay();

            var b1 = new ToolRow(); b1.Children.Add(Lb("Xem")); b1.Children.Add(_loai); b1.Children.Add(_sum); b1.Children.Add(ToolRow.Gap());
            if (Svc.CanExport) b1.Children.Add(Btn("Xuất Excel", () => Export(this, _m, "TonKho_GiaCong")));
            var p1 = new DockPanel(); DockPanel.SetDock(b1, Dock.Top); p1.Children.Add(b1); p1.Children.Add(Framed(_g));
            var b2 = new ToolRow(); b2.Children.Add(Lb("Xem")); b2.Children.Add(_loai2); b2.Children.Add(_key); b2.Children.Add(Lb("Từ")); b2.Children.Add(_from); b2.Children.Add(Lb("đến")); b2.Children.Add(_to); b2.Children.Add(_all);
            b2.Children.Add(ToolRow.Gap()); if (Svc.CanExport) b2.Children.Add(Btn("Xuất Excel", () => Export(this, _m2, "TonTheoNgay_GiaCong")));
            var p2 = new DockPanel(); DockPanel.SetDock(b2, Dock.Top); p2.Children.Add(b2); p2.Children.Add(Framed(_g2));
            Content = Ui.SubTabs(("Tồn hiện tại", p1), ("Theo từng ngày", p2));
        }
        public void Paint()
        {
            var nl = _loai.SelectedIndex != 1; var ton = nl ? TonNl(Svc.Lines) : TonTp(Svc.Lines);
            var cols = new List<GridColumn>();
            if (!nl) cols.Add(new GridColumn("lsx", "LSX", 110));
            cols.Add(new GridColumn("ma", nl ? "Mã nguyên liệu" : "Mã thành phẩm", 180)); cols.Add(new GridColumn("ten", "Tên hàng", 190));
            cols.Add(new GridColumn("dt", "Đặc tính", 100)); cols.Add(new GridColumn("hd", "Hợp đồng", 100)); cols.Add(new GridColumn("vt", "Vị trí", 100));
            if (nl) cols.Add(new GridColumn("ct", "Tờ khai / hóa đơn", 180));
            cols.Add(new GridColumn("k", "Kiện", 90, "number")); cols.Add(new GridColumn("n", "Net (kg)", 110, "number"));
            _m.Load(cols, ton.Select(t => { var r = new List<string>(); if (!nl) r.Add(t.Lsx); r.Add(t.Ma); r.Add(t.Ten.Length > 0 ? t.Ten : GcNguon.Fill(SrcIdx, t.Ma).Ten); r.Add(t.Dt); r.Add(t.Hd); r.Add(t.ViTri); if (nl) r.Add(t.ChungTu); r.Add(F(t.Kien, 2)); r.Add(F(t.Net, 2)); return r; }));
            _g.Refresh();
            _sum.Text = $"  {ton.Count} dòng · {F(ton.Sum(t => t.Kien), 2)} kiện · {N(ton.Sum(t => t.Net))} kg";
            FillKeys(); PaintNgay();
        }
        private void FillKeys()
        {
            var nl = _loai2.SelectedIndex != 1;
            var keys = Svc.Lines.Where(l => nl ? l.Loai is Nhap or Xuat : l.Loai is NhapTp or XuatKhau).Select(l => nl ? l.Ma : l.Lsx).Where(x => x.Length > 0).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var cur = _key.SelectedIndex > 0 && _key.SelectedIndex <= _keys.Count ? _keys[_key.SelectedIndex - 1] : null;
            _busy = true; _keys = keys;
            _key.ItemsSource = new[] { nl ? "Tất cả mã nguyên liệu" : "Tất cả LSX" }.Concat(keys).ToList();
            _key.SelectedIndex = cur is not null && keys.IndexOf(cur) is var i && i >= 0 ? i + 1 : 0; _busy = false;
        }
        private void PaintNgay()
        {
            if (_busy) return;
            var nl = _loai2.SelectedIndex != 1; var key = _key.SelectedIndex > 0 && _key.SelectedIndex <= _keys.Count ? _keys[_key.SelectedIndex - 1] : "";
            var rows = TonTheoNgay(Svc.Lines, !nl, key, IsoOf(_from), IsoOf(_to), _all.IsChecked == true);
            _m2.Load(new[] { new GridColumn("d", "Ngày", 100), new GridColumn("dau", "Tồn đầu ngày (kg)", 130, "number"), new GridColumn("n", nl ? "Nhập (kg)" : "Nhập TP (kg)", 110, "number"),
                new GridColumn("x", nl ? "Xuất / xả (kg)" : "Xuất khẩu (kg)", 120, "number"), new GridColumn("c", "Tồn cuối ngày (kg)", 140, "number") },
                rows.Select(r => new[] { Dmy(r.Ngay), F(r.Dau, 2), r.Nhap != 0 ? F(r.Nhap, 2) : "", r.Xuat != 0 ? F(r.Xuat, 2) : "", F(r.Cuoi, 2) }));
            _g2.Refresh();
        }
    }

    private static async Task Export(Control top, GridModel m, string name)
    {
        var p = await SaveXlsx(top, name + "_" + DateTime.Today.ToString("yyyy-MM-dd", Ic)); if (p is null) return;
        var head = m.Columns.Select(c => c.Header).ToList();
        var rows = Enumerable.Range(0, m.RowCount).Select(r => m.Columns.Select((c, i) => (object?)(c.Type == "number" && ParseNum(m.Get(r, i)) is { } d ? d : m.Get(r, i))).ToArray()).ToList();
        if (await Ui.Run(top, () => SoKhoService.ExportTable("Gia cong", head, rows, p))) Ui.Exported(top, p);
    }

    // ================================================================== ĐỊNH MỨC

    private sealed class DinhMucPanel : UserControl
    {
        private readonly ComboBox _by = new() { ItemsSource = new[] { "Theo LSX", "Theo mặt hàng" }, SelectedIndex = 0, Width = 150 };
        private readonly GridModel _m = new(); private readonly SheetGrid _g;
        private readonly TextBlock _sum = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _save;
        private List<GcDm> _rows = new();

        public DinhMucPanel()
        {
            _g = new SheetGrid(_m) { SpareRows = 0, EmptyText = "Chưa có phiếu xả / nhập TP nào ghi LSX." };
            _by.SelectionChanged += (_, e) => { e.Handled = true; Paint(); };
            _save = Btn("💾 Lưu định mức chuẩn", Save, primary: true);
            var bar = new ToolRow(); bar.Children.Add(Lb("Xem")); bar.Children.Add(_by); bar.Children.Add(_sum); bar.Children.Add(ToolRow.Gap());
            if (Svc.CanExport) bar.Children.Add(Btn("Xuất Excel", () => Export(this, _m, "DinhMuc_GiaCong")));
            if (Svc.CanEdit) bar.Children.Add(_save);
            var note = Muted("Định mức = kg nguyên liệu cho 1 kg thành phẩm. Thực tế = NL đã xả ÷ TP đã nhập lại. Hao hụt = 1 − TP ÷ NL. Định mức chuẩn gõ theo LSX (cột sửa được khi xem theo LSX). Chỉ để theo dõi, không cảnh báo.");
            var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar); DockPanel.SetDock(note, Dock.Bottom); note.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(note); root.Children.Add(Framed(_g));
            Content = root;
        }
        private bool ByLsx => _by.SelectedIndex != 1;
        /// <summary>1.402: tên thành phẩm — theo phiếu nhập TP (đã lấy từ tồn kho An An), không có thì tra tồn kho An An.</summary>
        private static string TenTp(string ma) => ma.Length == 0 ? "" : Svc.Lines.Where(l => l.Loai == NhapTp && l.Ma == ma && l.Ten.Length > 0).Select(l => l.Ten).LastOrDefault() ?? GcNguon.Fill(SrcIdx, ma).Ten;
        public void Paint()
        {
            _rows = DinhMuc(Svc.Lines, Svc.Chuan, !ByLsx);
            if (ByLsx) foreach (var (k, v) in Svc.Chuan.Where(kv => _rows.All(r => r.Key != kv.Key))) _rows.Add(new GcDm(k, "", 0, 0, null, v, null, Math.Round((1 - 1 / v) * 100, 2)));
            _rows = _rows.OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
            _m.Load(new[] { new GridColumn("k", ByLsx ? "LSX" : "Mặt hàng", 130) { ReadOnly = true }, new GridColumn("p", ByLsx ? "Mặt hàng" : "LSX", 170) { ReadOnly = true },
                new GridColumn("ten", "Tên thành phẩm", 190) { ReadOnly = true },
                new GridColumn("xa", "NL đã xả (kg)", 110, "number") { ReadOnly = true }, new GridColumn("tp", "TP nhập lại (kg)", 120, "number") { ReadOnly = true },
                new GridColumn("dt", "Định mức thực tế", 120, "number") { ReadOnly = true }, new GridColumn("dc", "Định mức chuẩn", 120, "number") { ReadOnly = !ByLsx || !Svc.CanEdit },
                new GridColumn("ht", "Hao hụt thực tế", 115) { ReadOnly = true }, new GridColumn("hc", "Hao hụt chuẩn", 110) { ReadOnly = true }, new GridColumn("ch", "Chênh (điểm %)", 115, "number") { ReadOnly = true } },
                _rows.Select(r => new[] { r.Key, r.Phu, TenTp(ByLsx ? r.Phu : r.Key), F(r.NlXa, 2), r.TpLen > 0 ? F(r.TpLen, 2) : "", F(r.DmThucTe, 4), F(r.DmChuan, 4), Pct(r.HhThucTe), Pct(r.HhChuan), r.Chenh is { } c ? (c > 0 ? "+" : "") + F(c, 2) : "" }));
            _g.Refresh(); _save.IsVisible = ByLsx;
            double xa = _rows.Sum(r => r.NlXa), tp = _rows.Where(r => r.TpLen > 0).Sum(r => r.TpLen), xaTp = _rows.Where(r => r.TpLen > 0).Sum(r => r.NlXa);
            _sum.Text = $"  Đã xả {N(xa)} kg · nhập lại {N(tp)} kg" + (xaTp > 0 ? $" · hao hụt chung {Pct(Math.Round((1 - tp / xaTp) * 100, 2))} (các {(ByLsx ? "LSX" : "mặt hàng")} đã có TP)" : "");
        }
        private async Task Save()
        {
            var ch = new Dictionary<string, double?>();
            for (var r = 0; r < _rows.Count && r < _m.RowCount; r++)
            {
                var s = _m.Get(r, 6).Trim(); double? v = s.Length == 0 ? null : ParseNum(s);
                if (s.Length > 0 && (v is null || v <= 0)) { await Ui.Message(this, $"{_rows[r].Key}: định mức «{s}» không hợp lệ."); return; }
                if (v != _rows[r].DmChuan) ch[_rows[r].Key] = v;
            }
            if (ch.Count == 0) { await Ui.Message(this, "Chưa đổi định mức nào."); return; }
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.SaveChuan(ch)))) RaiseChanged();
        }
    }

    // ================================================================== DANH SÁCH PHIẾU

    private sealed class DanhSachPanel : UserControl
    {
        private static readonly string[] LoaiItems = new[] { "Tất cả loại" }.Concat(Loais.Select(l => LoaiTen[l])).ToArray();
        private readonly ComboBox _loai = new() { ItemsSource = LoaiItems, SelectedIndex = 0, Width = 180 };
        private readonly TextBox _q = new() { Width = 240, Watermark = "Tìm số phiếu, mã, tên, hợp đồng, LSX, tờ khai…" };
        private readonly CalendarDatePicker _from = Date(DateTime.Today.AddDays(-60)), _to = Date();
        private readonly GridModel _m = new() { ReadOnly = true }; private readonly SheetGrid _g;
        private readonly TextBlock _sum = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        private readonly Action<string, string> _open;
        private List<GcPhieu> _shown = new();

        public DanhSachPanel(Action<string, string> open)
        {
            _open = open;
            _g = new SheetGrid(_m) { SpareRows = 0, EmptyText = "Không có phiếu nào." };
            _loai.SelectionChanged += (_, e) => { e.Handled = true; Paint(); };
            _q.TextChanged += (_, _) => Paint(); _from.SelectedDateChanged += (_, _) => Paint(); _to.SelectedDateChanged += (_, _) => Paint();
            _g.DoubleTapped += (_, _) => OpenRow();
            var bar = new ToolRow(); bar.Children.Add(_loai); bar.Children.Add(_q); bar.Children.Add(Lb("Từ")); bar.Children.Add(_from); bar.Children.Add(Lb("đến")); bar.Children.Add(_to);
            bar.Children.Add(_sum); bar.Children.Add(ToolRow.Gap());
            if (Svc.CanExport) bar.Children.Add(Btn("Xuất Excel", () => Export(this, _m, "DanhSachPhieu_GiaCong")));
            bar.Children.Add(Btn("Mở phiếu", OpenRow, primary: true));
            var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var note = Muted("Bấm đúp một phiếu (hoặc chọn rồi «Mở phiếu») để mở ở đúng tab — sửa / xóa phiếu ở đó."); DockPanel.SetDock(note, Dock.Bottom); note.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(note);
            root.Children.Add(Framed(_g));
            Content = root;
        }
        private void OpenRow() { var r = _g.Row; if (r >= 0 && r < _shown.Count) _open(_shown[r].Loai, _shown[r].So); }
        public void Paint()
        {
            var loai = _loai.SelectedIndex > 0 ? Loais[_loai.SelectedIndex - 1] : null;
            var q = Core.ChungTu.ChungTuService.StripAccents(_q.Text ?? ""); string f = IsoOf(_from), t = IsoOf(_to);
            _shown = Phieus(Svc.Lines, loai).Where(p => string.CompareOrdinal(p.Ngay, f) >= 0 && string.CompareOrdinal(p.Ngay, t) <= 0
                && (q.Length == 0 || Core.ChungTu.ChungTuService.StripAccents(p.So + " " + string.Join(" ", p.Lines.Select(l => $"{l.Ma} {l.Ten} {l.Dt} {l.Hd} {l.Lsx} {l.ChungTu} {l.Cont} {l.ViTri}"))).Contains(q))).ToList();
            _m.Load(new[] { new GridColumn("d", "Ngày", 90), new GridColumn("so", "Số phiếu", 120), new GridColumn("l", "Loại", 150), new GridColumn("ct", "Nguồn / chứng từ / cont", 190),
                new GridColumn("lsx", "LSX", 140), new GridColumn("ma", "Mã / mặt hàng", 200), new GridColumn("n", "Dòng", 60, "number"), new GridColumn("k", "Kiện", 80, "number"),
                new GridColumn("net", "Net (kg)", 100, "number"), new GridColumn("u", "Người lập", 100) },
                _shown.Select(p =>
                {
                    var l = p.Lines[0];
                    var ct = p.Loai == Nhap ? string.Join(" · ", new[] { l.Nguon, l.ChungTu }.Where(x => x.Length > 0)) : p.Loai == XuatKhau ? l.Cont : "";
                    return new[] { Dmy(p.Ngay), p.So, LoaiTen[p.Loai], ct, string.Join(", ", p.Lines.Select(x => x.Lsx).Where(x => x.Length > 0).Distinct()),
                        string.Join(", ", p.Lines.Select(x => x.Ma).Distinct()), p.Lines.Count.ToString(Ic), F(p.Kien, 2), F(p.Net, 2), l.Nguoi };
                }));
            _g.Refresh();
            _sum.Text = $"  {_shown.Count} phiếu · {N(_shown.Sum(p => p.Net))} kg";
        }
    }
}
