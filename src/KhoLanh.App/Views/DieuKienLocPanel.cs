using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.406: tab «Điều kiện lọc» dùng chung cho Tồn kho An An và Tồn kho gửi (mẫu «Mẫu điều kiện phân loại tồn kho» người dùng duyệt 11/12/2026).
/// Trái: các nhóm phân loại + số dòng. Phải: các bước lọc (điều kiện MẶC ĐỊNH hiện nền xám «Khóa», không sửa được) và quy tắc phân bổ người dùng tự lập
/// (Đưa vào nhóm / Loại khỏi nhóm — bật tắt, đổi thứ tự, sửa, xóa; hộp lập quy tắc có «Thử ngay»).
/// </summary>
public sealed class DieuKienLocPanel : DockPanel
{
    /// <summary>Bước lọc: Kind = "def" (mặc định, khóa) · "custom" (tự thêm cũ) · "manual" (chuyển tay) · "rule" (quy tắc người dùng).</summary>
    public sealed record Step(string Kind, string Text, int Left, int Removed, bool Warn);

    /// <summary>1.410: 1 dòng trong hộp chọn mã chuyển (Row = chỉ số dòng dữ liệu của module).</summary>
    public sealed record PickRow(int Row, string Ma, string Ten, string DacTinh, string Khoa3, string Group);

    public const string ChuyenId = "__chuyen_ma__";

    public sealed class Adapter
    {
        public string Module = "", Rest = "";
        /// <summary>1.409: «Đưa vào» giữ điều kiện mặc định của nhóm đích ở cột quy tắc không nhắc tới (Tồn kho An An).</summary>
        public bool KeepDefault;
        /// <summary>Danh sách nhóm (đọc mỗi lần — 1.419 có nhóm tự thêm / xóa).</summary>
        public Func<List<(string Id, string Label)>> GroupsFn = () => new();
        public List<(string Id, string Label)> Groups => GroupsFn();
        /// <summary>1.419: nhóm người dùng tự thêm (không có điều kiện mặc định) — đổi tên / xóa được.</summary>
        public Func<string, bool> IsCustom = _ => false;
        public Func<string, Task<string?>> AddNhom = _ => Task.FromResult<string?>(null);
        public Func<string, string, Task<bool>> RenameNhom = (_, _) => Task.FromResult(false);
        public Func<string, Task<bool>> RemoveNhom = _ => Task.FromResult(false);
        public Func<string, int> Count = _ => 0;
        public Func<string, List<Step>> Steps = _ => new();
        public Func<List<QuyTac>> Rules = () => new();
        public Func<QuyTacPhanBo.Result?> Stats = () => null;
        public Func<List<string>> Columns = () => new();
        public Func<string, List<string>> Values = _ => new();
        public Func<QuyTac, (List<int> Rows, List<(string Group, int Count)> From)?> Preview = _ => null;
        public bool CanEdit;
        public Func<QuyTac, Task<bool>> Save = _ => Task.FromResult(false);
        public Func<string, Task<bool>> Remove = _ => Task.FromResult(false);
        public Func<string, bool, Task<bool>> Toggle = (_, _) => Task.FromResult(false);
        public Func<string, int, Task<bool>> Move = (_, _) => Task.FromResult(false);
        public Func<string, string, Task<bool>> MoveBefore = (_, _) => Task.FromResult(false);
        /// <summary>1.410: mã chuyển nhóm nhớ bền — mục «Mã chuyển nhóm» cuối danh sách nhóm. Khoa3Label = «Hợp đồng» (An An) / «Số lô» (Kho gửi).</summary>
        public string Khoa3Label = "Hợp đồng";
        public Func<List<MaChuyen>> Chuyen = () => new();
        /// <summary>Số dòng của file đang nạp khớp từng mã chuyển (theo khóa).</summary>
        public Func<Dictionary<string, int>> ChuyenHits = () => new();
        /// <summary>Dòng của file đang nạp để chọn mã: (khóa dòng, Mã, Tên, Đặc tính, Khóa 3, nhóm hiện tại).</summary>
        public Func<List<PickRow>> PickRows = () => new();
        public Func<List<int>, string, Task<bool>> AddChuyen = (_, _) => Task.FromResult(false);
        public Func<List<string>, Task<bool>> RemoveChuyen = _ => Task.FromResult(false);
        /// <summary>Phần thêm dưới bảng bước lọc (An An: điều kiện tự thêm cũ).</summary>
        public Func<string, Control?>? Extra;
        public string LabelOf(string id) => id.Length == 0 ? "Không nhóm nào" : Groups.FirstOrDefault(g => g.Id == id).Label ?? id;
    }

    private static readonly IBrush Line = AppTheme.Brush("#D0D7E2"), LockBg = AppTheme.Brush("#E4E8EE"), RuleBg = AppTheme.Brush("#EEEBFC"), WarnBg = AppTheme.Brush("#FFF2D6");
    private readonly Adapter _a;
    private readonly ListBox _list = new() { Width = 250 };
    private readonly StackPanel _main = new() { Spacing = 10, Margin = new Thickness(14, 4, 8, 12) };
    private readonly GridModel _fm = new() { ReadOnly = true };
    private readonly SheetGrid _fg;
    private List<Step> _steps = new();
    private bool _busy;

    public DieuKienLocPanel(Adapter a)
    {
        _a = a;
        _fg = new SheetGrid(_fm) { SpareRows = 0, Height = 190, ShowTotals = false, CellBackground = (r, _) => r < _steps.Count ? _steps[r].Warn ? WarnBg : _steps[r].Kind == "def" ? LockBg : _steps[r].Kind == "rule" ? RuleBg : null : null };
        _list.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, _list) && !_busy) RenderMain(); };
        var leftDock = new DockPanel();
        if (a.CanEdit)
        {   // 1.419: thêm nhóm phân loại mới (không cần cập nhật phần mềm)
            var addG = Btn("＋ Thêm nhóm mới…", async () => await AddGroup(), null, "Tạo nhóm phân loại mới: đặt tên rồi lập điều kiện (quy tắc «Đưa vào»). Nhóm mới hiện ở Phân Loại, Báo Cáo, file Excel (sheet riêng), điện thoại…");
            addG.HorizontalAlignment = HorizontalAlignment.Stretch; addG.Margin = new Thickness(0, 8, 0, 4);
            DockPanel.SetDock(addG, Dock.Bottom); leftDock.Children.Add(addG);
        }
        leftDock.Children.Add(_list);
        var left = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 4, 8, 0), Child = leftDock };
        DockPanel.SetDock(left, Dock.Left);
        Children.Add(left);
        Children.Add(new ScrollViewer { Content = _main, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
    }

    public string Current { get { var gs = _a.Groups; return _list.SelectedIndex == gs.Count ? ChuyenId : _list.SelectedIndex >= 0 && _list.SelectedIndex < gs.Count ? gs[_list.SelectedIndex].Id : gs.FirstOrDefault().Id ?? ""; } }

    public void Select(string id) { var k = id == ChuyenId ? _a.Groups.Count : _a.Groups.FindIndex(g => g.Id == id); if (k >= 0) { _busy = true; _list.SelectedIndex = k; _busy = false; } Render(); }

    public void Render()
    {
        _busy = true;
        try
        {
            var sel = Math.Max(0, _list.SelectedIndex);
            var rules = _a.Rules(); var groups = _a.Groups;
            _list.ItemsSource = groups.Select(g =>
            {
                var n = rules.Count(r => r.Target == g.Id);
                var row = new DockPanel { Margin = new Thickness(2, 1) };
                var cnt = new TextBlock { Text = Ui.Num(_a.Count(g.Id)), Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(cnt, Dock.Right); row.Children.Add(cnt);
                var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                name.Children.Add(new TextBlock { Text = g.Label, VerticalAlignment = VerticalAlignment.Center });
                if (_a.IsCustom(g.Id)) name.Children.Add(Pill("tự thêm", "ok"));
                if (n > 0) name.Children.Add(Pill(n.ToString(), "info"));
                row.Children.Add(name);
                return (Control)row;
            }).Append(ChuyenItem()).ToList();
            _list.SelectedIndex = Math.Min(sel, groups.Count);
        }
        finally { _busy = false; }
        RenderMain();
    }

    private Control ChuyenItem()
    {
        var n = _a.Chuyen().Count;
        var row = new DockPanel { Margin = new Thickness(2, 8, 2, 1) };
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        name.Children.Add(new TextBlock { Text = "🔀 Mã chuyển nhóm", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (n > 0) name.Children.Add(Pill(n.ToString(), "accent"));
        row.Children.Add(name);
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = row };
    }

    // ===================================================================================== 1.410: bảng «Mã chuyển nhóm»
    private readonly GridModel _cm = new() { ReadOnly = true };
    private SheetGrid? _cg;
    private List<MaChuyen> _cmItems = new();

    private void RenderChuyen()
    {
        _main.Children.Clear();
        var items = _a.Chuyen(); var hits = _a.ChuyenHits(); _cmItems = items;
        var head = new DockPanel();
        if (_a.CanEdit)
        {
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btns.Children.Add(Btn("Bỏ mã đã chọn", async () =>
            {
                var keys = (_cg?.PickedRows ?? new List<int>()).Where(r => r < _cmItems.Count).Select(r => _cmItems[r].Key).ToList();
                if (keys.Count == 0) { await Ui.Message(this, "Tích hoặc bôi đen các mã cần bỏ."); return; }
                if (await Ui.Confirm(this, $"Bỏ {keys.Count} mã khỏi danh sách chuyển? Các dòng đó về phân loại theo điều kiện / quy tắc.", "Bỏ mã chuyển", "Bỏ")) await _a.RemoveChuyen(keys);
            }, "danger"));
            btns.Children.Add(Btn("＋ Chọn mã để chuyển…", async () => await Pick(), "primary"));
            DockPanel.SetDock(btns, Dock.Right); head.Children.Add(btns);
        }
        var h1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        h1.Children.Add(T("Mã chuyển nhóm", true, 13.5)); h1.Children.Add(Pill(items.Count.ToString(), "accent"));
        head.Children.Add(h1);
        _main.Children.Add(head);
        _main.Children.Add(Muted($"Mã ở bảng này luôn vào đúng nhóm đã chọn, ở mọi lần nạp file sau (khớp Mã hàng + Đặc tính + {_a.Khoa3Label}). Ưu tiên cao nhất: trên cả quy tắc và điều kiện mặc định. Bỏ mã thì dòng về phân loại như thường.", true));
        var cols = new[] { new GridColumn("ma", "Mã hàng", 190), new GridColumn("ten", "Tên hàng", 220), new GridColumn("dt", "Đặc tính", 110), new GridColumn("k3", _a.Khoa3Label, 110),
            new GridColumn("g", "Chuyển vào", 140), new GridColumn("n", "Dòng trong file", 95, "number"), new GridColumn("by", "Người · lúc", 170) };
        _cm.Load(cols, items.Select(m => new[] { m.Ma, m.Ten, m.DacTinh, m.Khoa3, _a.LabelOf(m.Target), Ui.Num(hits.GetValueOrDefault(m.Key)), $"{m.By} · {m.At}".Trim(' ', '·') }));
        _cg ??= new SheetGrid(_cm) { SpareRows = 0, RowChecks = true, ShowTotals = false, MinRows = 8,
            CellBackground = (r, c) => c == 5 && r < _cmItems.Count && _a.ChuyenHits().GetValueOrDefault(_cmItems[r].Key) == 0 ? WarnBg : null };
        _cg.Refresh();
        if (_cg.Parent is Border ob) ob.Child = null;
        _main.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Height = 380, Child = _cg });
        if (items.Count == 0) _main.Children.Add(Muted(_a.CanEdit ? "Chưa có mã nào. Bấm «Chọn mã để chuyển…» để chọn mã trong file đang nạp và nhóm cần chuyển vào." : "Chưa có mã nào.", true));
        else if (items.Any(m => hits.GetValueOrDefault(m.Key) == 0)) _main.Children.Add(Muted("Nền vàng ở cột «Dòng trong file» = mã không có trong file đang nạp (vẫn giữ cho lần nạp sau).", true));
    }

    /// <summary>Hộp chọn mã: bảng dòng của file đang nạp + ô tìm, tích dòng → chọn nhóm đích → Chuyển.</summary>
    private async Task Pick()
    {
        var all = _a.PickRows();
        if (all.Count == 0) { await Ui.Message(this, "Chưa có dữ liệu — nạp file trước."); return; }
        var q = new TextBox { PlaceholderText = "Tìm mã hàng / tên hàng / đặc tính…", Width = 320 };
        var tgt = new ComboBox { Width = 220, ItemsSource = _a.Groups.Select(g => g.Label).ToList(), SelectedIndex = 0 };
        var m = new GridModel { ReadOnly = true };
        var cols = new[] { new GridColumn("ma", "Mã hàng", 190), new GridColumn("ten", "Tên hàng", 240), new GridColumn("dt", "Đặc tính", 110), new GridColumn("k3", _a.Khoa3Label, 110), new GridColumn("g", "Đang ở nhóm", 140) };
        var shown = new List<PickRow>();
        var g = new SheetGrid(m) { SpareRows = 0, RowChecks = true, ShowTotals = false, Height = 420 };
        var info = Muted("", true);
        void Fill()
        {
            var t = PhanLoaiM1.Fuzzy(q.Text ?? "");
            shown = t.Length == 0 ? all : all.Where(r => PhanLoaiM1.Fuzzy(r.Ma + " " + r.Ten + " " + r.DacTinh + " " + r.Khoa3).Contains(t)).ToList();
            m.Load(cols, shown.Select(r => new[] { r.Ma, r.Ten, r.DacTinh, r.Khoa3, _a.LabelOf(r.Group) }));
            g.Refresh();
            info.Text = $"{Ui.Num(shown.Count)} / {Ui.Num(all.Count)} dòng. Tích (hoặc bôi đen) các dòng cần chuyển — mọi dòng cùng Mã hàng + Đặc tính + {_a.Khoa3Label} đều chuyển theo.";
        }
        q.TextChanged += (_, _) => Fill();
        Fill();
        var body = new StackPanel { Spacing = 10 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        top.Children.Add(q); top.Children.Add(T("Chuyển vào nhóm")); top.Children.Add(tgt);
        body.Children.Add(top);
        body.Children.Add(info);
        body.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = g });
        var ok = new Button { Content = "Chuyển mã đã chọn", IsDefault = true, Classes = { "primary" } };
        var close = new Button { Content = "Đóng", IsCancel = true };
        body.Children.Add(Ui.Buttons(close, ok));
        var w = Ui.Dialog("Chọn mã để chuyển nhóm · " + _a.Module, body, 900);
        close.Click += (_, _) => w.Close();
        ok.Click += async (_, _) =>
        {
            var rows = g.PickedRows.Where(r => r < shown.Count).Select(r => shown[r].Row).ToList();
            if (rows.Count == 0) { await Ui.Message(w, "Tích hoặc bôi đen ít nhất 1 dòng."); return; }
            var target = _a.Groups[Math.Max(0, tgt.SelectedIndex)].Id;
            if (await _a.AddChuyen(rows, target)) w.Close();
        };
        await Ui.Show(this, w);
    }

    // ===================================================================================== 1.419: nhóm tự thêm

    private async Task AddGroup()
    {
        var ten = await Ui.Prompt(this, "Tên nhóm phân loại mới (vd «Tôm Ấn Độ tạm»). Sau khi tạo, lập quy tắc «Đưa vào» để đặt điều kiện cho nhóm.", "Thêm nhóm mới · " + _a.Module);
        if (ten is null || ten.Trim().Length == 0) return;
        var id = await _a.AddNhom(ten.Trim());
        if (id is null) return;
        Render(); Select(id);
        await Edit(null, id);   // đặt điều kiện ngay
    }

    private async Task RenameGroup(string id)
    {
        var ten = await Ui.Prompt(this, "Tên mới của nhóm:", "Đổi tên nhóm", _a.LabelOf(id));
        if (ten is null || ten.Trim().Length == 0 || ten.Trim() == _a.LabelOf(id)) return;
        if (await _a.RenameNhom(id, ten.Trim())) { Render(); Select(id); }
    }

    private async Task RemoveGroup(string id)
    {
        var nr = _a.Rules().Count(r => r.Target == id); var nc = _a.Chuyen().Count(m => m.Target == id);
        var msg = $"Xóa nhóm «{_a.LabelOf(id)}»?" + (nr + nc > 0 ? $" Sẽ xóa luôn {nr} quy tắc và {nc} mã chuyển của nhóm này." : "") + " Các dòng đang ở nhóm trở về phân loại theo điều kiện mặc định.";
        if (!await Ui.Confirm(this, msg, "Xóa nhóm", "Xóa")) return;
        if (await _a.RemoveNhom(id)) { _busy = true; _list.SelectedIndex = 0; _busy = false; Render(); }
    }

    private static Border Pill(string text, string kind) => new() { Classes = { "pill", kind }, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = text, FontSize = 11 } };
    private static TextBlock T(string t, bool bold = false, double size = 12.5) => new() { Text = t, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock Muted(string t, bool keep = false) => new() { Text = t, Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Tag = keep ? "keep" : null };   // keep: HintTrim không ẩn
    private static Button Btn(string text, Func<Task> click, string? cls = null, string? tip = null)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 3), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        if (cls is not null) b.Classes.Add(cls);
        if (tip is not null) ToolTip.SetTip(b, tip);
        b.Click += async (_, _) => await click();
        return b;
    }

    private void RenderMain()
    {
        var id = Current; if (id.Length == 0) return;
        if (id == ChuyenId) { RenderChuyen(); return; }
        _main.Children.Clear();
        var custom = _a.IsCustom(id);
        if (custom)
        {   // 1.419: nhóm tự thêm — đổi tên / xóa
            var gh = new DockPanel();
            if (_a.CanEdit)
            {
                var gb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                gb.Children.Add(Btn("Đổi tên", async () => await RenameGroup(id)));
                gb.Children.Add(Btn("Xóa nhóm", async () => await RemoveGroup(id), "danger"));
                DockPanel.SetDock(gb, Dock.Right); gh.Children.Add(gb);
            }
            var gt = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            gt.Children.Add(T(_a.LabelOf(id), true, 15)); gt.Children.Add(Pill("Nhóm tự thêm", "ok"));
            gh.Children.Add(gt);
            _main.Children.Add(gh);
            _main.Children.Add(Muted("Nhóm do người dùng tạo: KHÔNG có điều kiện mặc định. Dòng chỉ vào nhóm này nhờ quy tắc «Đưa vào» bên dưới (điều kiện chính + phụ) hoặc mục «Mã chuyển nhóm». Nhóm hiện ở Phân Loại, Báo Cáo, file Excel (sheet riêng), điện thoại như các nhóm có sẵn.", true));
        }
        var head = new DockPanel();
        var total = T($"{_a.LabelOf(id)}: {Ui.Num(_a.Count(id))} dòng"); total.Classes.Add("muted"); DockPanel.SetDock(total, Dock.Right); head.Children.Add(total);
        var h1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        h1.Children.Add(T("Các bước lọc", true, 13.5)); if (!custom) h1.Children.Add(Pill("Nền xám = điều kiện mặc định · khóa", "accent"));
        head.Children.Add(h1);
        _main.Children.Add(head);
        var cols = new[] { new GridColumn("k", "Loại", 120), new GridColumn("s", "Bước lọc", 520), new GridColumn("l", "Còn lại", 85, "number"), new GridColumn("r", "Bị loại / vào", 95) };
        void Fill(List<Step> st)
        {
            _steps = st;
            _fm.Load(cols, st.Select(s => new[] { s.Kind switch { "def" => "🔒 Mặc định", "custom" => "Tự thêm (cũ)", "manual" => "Chuyển mã", _ => "Quy tắc" }, s.Text + (s.Warn && !s.Text.Contains("bỏ qua") ? "  ⚠ không thấy cột — bỏ qua" : ""), Ui.Num(s.Left), s.Removed < 0 ? "+" + Ui.Num(-s.Removed) : Ui.Num(s.Removed) }));
            _fg.Refresh();
        }
        _steps = new(); _fm.Load(cols, new[] { new[] { "", "Đang đếm số dòng từng bước lọc…", "", "" } }); _fg.Refresh();
        var a = _a;
        _ = Task.Run(() => a.Steps(id)).ContinueWith(t => { if (t.IsCompletedSuccessfully && Current == id) Fill(t.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        if (_fg.Parent is Panel op) op.Children.Remove(_fg);
        if (_fg.Parent is Border ob) ob.Child = null;
        _main.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = _fg });
        if (!custom) _main.Children.Add(Muted("Điều kiện mặc định là điều kiện gốc của phần mềm, không sửa được. Muốn đổi cách phân loại thì lập quy tắc bên dưới — tắt hoặc xóa quy tắc là dòng về như mặc định."));
        if (_a.Extra?.Invoke(id) is { } extra) _main.Children.Add(extra);

        var rules = _a.Rules(); var mine = rules.Where(r => r.Target == id).ToList(); var stats = mine.Count > 0 ? _a.Stats() : null;
        var h2 = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (_a.CanEdit) { var add = Btn("＋ Quy tắc mới", async () => await Edit(null, id), "primary"); DockPanel.SetDock(add, Dock.Right); h2.Children.Add(add); }
        var t2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        t2.Children.Add(T("Quy tắc của người dùng", true, 13.5)); t2.Children.Add(Pill(mine.Count.ToString(), "info"));
        h2.Children.Add(t2);
        _main.Children.Add(h2);
        if (mine.Count == 0) _main.Children.Add(Muted((custom ? $"Chưa có quy tắc cho {_a.LabelOf(id)} — nhóm đang trống. Bấm «Quy tắc mới» để đặt điều kiện đưa dòng vào nhóm." : $"Chưa có quy tắc cho {_a.LabelOf(id)}. Phân loại đang theo đúng điều kiện mặc định ở trên.") + (_a.CanEdit ? "" : " (Tài khoản này chỉ xem — cần quyền «Điều kiện phân loại» mức Sửa để lập quy tắc.)"), true));
        foreach (var r in mine) _main.Children.Add(Card(r, rules, stats));
        var note = new Border { Classes = { "pill", "warn" }, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = T($"Thứ tự ưu tiên: mã chuyển nhóm (mục «Mã chuyển nhóm» cuối danh sách) → quy tắc «Đưa vào nhóm» (số nhỏ xét trước, quy tắc đầu tiên khớp quyết định) → điều kiện mặc định → quy tắc «Loại khỏi nhóm» (dòng bị loại không còn nhóm nào thì về {_a.LabelOf(_a.Rest)}). Áp cho mọi nơi dùng phân loại: Phân Loại, Báo Cáo, phiếu xuất, điện thoại…", false, 12) };
        _main.Children.Add(note);
    }

    private Control Card(QuyTac r, List<QuyTac> all, QuyTacPhanBo.Result? stats)
    {
        var no = all.IndexOf(r) + 1;
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Opacity = r.On ? 1 : 0.55 };
        var ord = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        if (_a.CanEdit) ord.Children.Add(Btn("▲", async () => await _a.Move(r.Id, -1), "ghost", "Ưu tiên lên (xét trước)"));
        ord.Children.Add(new Border { Background = AppTheme.Accent, CornerRadius = new CornerRadius(5), Width = 26, Height = 24, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = no.ToString(), Foreground = Brushes.White, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        if (_a.CanEdit) ord.Children.Add(Btn("▼", async () => await _a.Move(r.Id, 1), "ghost", "Ưu tiên xuống"));
        g.Children.Add(ord);
        var mid = new StackPanel { Spacing = 3 }; Grid.SetColumn(mid, 1);
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        title.Children.Add(T(r.Ten.Length > 0 ? r.Ten : "(không tên)", true, 13));
        title.Children.Add(Pill(r.IsIn ? "Đưa vào nhóm" : "Loại khỏi nhóm", r.IsIn ? "ok" : "warn"));
        if (!r.On) title.Children.Add(Pill("Đang tắt", "bad"));
        mid.Children.Add(title);
        mid.Children.Add(T(QuyTacPhanBo.Desc(r, _a.LabelOf), false, 12.5));
        var info = new List<string>();
        if (stats?.Stats.GetValueOrDefault(r.Id) is { } st)
        {
            if (st.Missing) info.Add("⚠ không thấy cột trong dữ liệu — quy tắc đang bị bỏ qua");
            else if (r.IsIn)
            {
                var from = st.ByGroup.Where(kv => kv.Key != r.Target && kv.Value.Out > 0).Select(kv => $"{_a.LabelOf(kv.Key)} {Ui.Num(kv.Value.Out)}").ToList();
                info.Add($"khớp {Ui.Num(st.Hits)} dòng" + (from.Count > 0 ? " · lấy từ " + string.Join(", ", from) : " · đã sẵn ở nhóm này"));
            }
            else info.Add($"loại {Ui.Num(st.Hits)} dòng");
        }
        else if (!r.On) info.Add("đang tắt — không ảnh hưởng phân loại");
        if (r.By.Length > 0 || r.At.Length > 0) info.Add($"{r.By} · {r.At}".Trim(' ', '·'));
        if (info.Count > 0) mid.Children.Add(Muted(string.Join(" · ", info), true));
        if (r.On && r.IsIn && stats?.Stats.GetValueOrDefault(r.Id) is { Shadowed: > 0 } sh && all.FindIndex(x => x.Id == sh.ShadowBy) is var bi and >= 0)
        {   // 1.407: quy tắc đứng trên đã lấy trước các dòng này (vd «XAI» đứng trên «XAI và XTC») → báo + nút đưa lên
            var warn = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            warn.Children.Add(new Border { Classes = { "pill", "warn" }, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3),
                Child = T($"⚠ {Ui.Num(sh.Shadowed)} dòng khớp nhưng đã bị quy tắc số {bi + 1} «{(all[bi].Ten.Length > 0 ? all[bi].Ten : _a.LabelOf(all[bi].Target))}» lấy trước (quy tắc số nhỏ xét trước)", false, 12) });
            if (_a.CanEdit) warn.Children.Add(Btn($"Đưa lên trên quy tắc số {bi + 1}", async () => await _a.MoveBefore(r.Id, all[bi].Id), "primary"));
            mid.Children.Add(warn);
        }
        g.Children.Add(mid);
        if (_a.CanEdit)
        {
            var act = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 0, 0) };
            var sw = new ToggleSwitch { IsChecked = r.On, OnContent = "Bật", OffContent = "Tắt", VerticalAlignment = VerticalAlignment.Center };
            sw.IsCheckedChanged += async (_, _) => { if (sw.IsChecked != r.On) await _a.Toggle(r.Id, sw.IsChecked == true); };
            act.Children.Add(sw);
            act.Children.Add(Btn("Sửa", async () => await Edit(r, r.Target)));
            act.Children.Add(Btn("Xóa", async () => { if (await Ui.Confirm(this, $"Xóa quy tắc «{(r.Ten.Length > 0 ? r.Ten : QuyTacPhanBo.Desc(r, _a.LabelOf))}»? Dòng sẽ về phân loại như trước khi có quy tắc.", "Xóa quy tắc", "Xóa")) await _a.Remove(r.Id); }, "danger"));
            Grid.SetColumn(act, 2); g.Children.Add(act);
        }
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Child = g };
    }

    // =====================================================================================
    // Hộp lập / sửa quy tắc
    // =====================================================================================

    private sealed class CondRow
    {
        public readonly ComboBox Col = new() { Width = 275 }, Op = new() { Width = 190 };
        public readonly AutoCompleteBox Val = new() { Width = 260, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, PlaceholderText = "giá trị (nhiều giá trị: cách nhau bằng ;)" };
        public readonly TextBox From = new() { Width = 46, PlaceholderText = "từ" }, To = new() { Width = 46, PlaceholderText = "đến" };
        public readonly StackPanel Root = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        public PhanLoaiM1.CustomFilter Read()
        {
            var op = AnAnData.CustomOps[Math.Max(0, Op.SelectedIndex)].Op;
            var col = Col.SelectedItem as string ?? "";
            var val = (Val.Text ?? "").Trim();
            if (QuyTacPhanBo.SegOf(col) is not null) val = QuyTacPhanBo.CleanSegValue(val);   // 1.408: «TGC — Tôm gia công» → TGC
            return new PhanLoaiM1.CustomFilter { ColLabel = col, Op = op, Value = val, From = int.TryParse(From.Text, out var f) ? f : 0, To = int.TryParse(To.Text, out var t) ? t : 0 };
        }
    }

    private async Task Edit(QuyTac? old, string target)
    {
        var cols = _a.Columns();
        var r = old?.Clone() ?? new QuyTac { Target = target, Kind = "in" };
        var name = new TextBox { Text = r.Ten, PlaceholderText = "vd: Tôm Hàn Quốc vào Nhập Khẩu", Width = 420 };
        var kIn = new RadioButton { Content = "Đưa vào nhóm", GroupName = "qtk", IsChecked = r.IsIn };
        var kOut = new RadioButton { Content = "Loại khỏi nhóm", GroupName = "qtk", IsChecked = !r.IsIn };
        var mAll = new RadioButton { Content = "Tất cả điều kiện chính", GroupName = "qtm", IsChecked = !r.Any };
        var mAny = new RadioButton { Content = "Một trong các điều kiện chính", GroupName = "qtm", IsChecked = r.Any };
        // 1.416: điều kiện phụ (tinh chỉnh) + chế độ riêng — mặc định «Tất cả điều kiện phụ»
        var pAll = new RadioButton { Content = "Tất cả điều kiện phụ", GroupName = "qtp", IsChecked = !r.PhuAny };
        var pAny = new RadioButton { Content = "Một trong các điều kiện phụ", GroupName = "qtp", IsChecked = r.PhuAny };
        var tgt = new ComboBox { Width = 260, ItemsSource = _a.Groups.Select(x => x.Label).ToList(), SelectedIndex = Math.Max(0, _a.Groups.FindIndex(x => x.Id == r.Target)) };
        var tgtLbl = T("Nhóm đích");
        var rowsBox = new StackPanel { Spacing = 6 };
        var conds = new List<CondRow>();
        var phuBox = new StackPanel { Spacing = 6 };
        var phus = new List<CondRow>();
        var phuMode = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        var prevBox = new Border { Classes = { "pill", "ok" }, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), HorizontalAlignment = HorizontalAlignment.Stretch, Child = preview, IsVisible = false };

        Control? phuField = null;
        void PhuVis() { if (phuField is not null) phuField.IsVisible = phus.Count > 1; }
        void AddRow(PhanLoaiM1.CustomFilter? c, bool phu = false)
        {
            var list = phu ? phus : conds; var box = phu ? phuBox : rowsBox;
            var cr = new CondRow();
            cr.Col.ItemsSource = cols;
            cr.Col.SelectedIndex = c is not null && cols.Contains(c.ColLabel) ? cols.IndexOf(c.ColLabel) : 0;
            cr.Op.ItemsSource = AnAnData.CustomOps.Select(o => o.Label).ToList();
            cr.Op.SelectedIndex = Math.Max(0, Array.FindIndex(AnAnData.CustomOps, o => o.Op == (c?.Op ?? "eq")));
            cr.Val.Text = c?.Value ?? "";
            cr.From.Text = c is { From: > 0 } ? c.From.ToString() : "2"; cr.To.Text = c is { To: > 0 } ? c.To.ToString() : "4";
            void Vis() { var op = AnAnData.CustomOps[Math.Max(0, cr.Op.SelectedIndex)].Op; cr.From.IsVisible = cr.To.IsVisible = op is "pos_in" or "pos_notin"; cr.Val.IsVisible = op is not ("empty" or "notempty"); }
            void Sug() { var col = cr.Col.SelectedItem as string ?? ""; cr.Val.ItemsSource = col.Length > 0 ? _a.Values(col) : new List<string>(); }
            cr.Op.SelectionChanged += (_, _) => Vis();
            cr.Col.SelectionChanged += (_, _) => Dispatcher(Sug);
            Vis(); Sug();
            var x = new Button { Content = "✕", Padding = new Thickness(8, 3), Classes = { "ghost" } }; ToolTip.SetTip(x, "Bỏ điều kiện này");
            x.Click += (_, _) => { if (!phu && list.Count <= 1) return; list.Remove(cr); box.Children.Remove(cr.Root); PhuVis(); };
            cr.Root.Children.Add(cr.Col); cr.Root.Children.Add(cr.Op); cr.Root.Children.Add(cr.Val); cr.Root.Children.Add(cr.From); cr.Root.Children.Add(cr.To); cr.Root.Children.Add(x);
            list.Add(cr); box.Children.Add(cr.Root); PhuVis();
        }
        if (r.Conds.Count == 0) AddRow(null); else foreach (var c in r.Conds) AddRow(c);
        foreach (var c in r.Phu) AddRow(c, true);

        QuyTac Collect() => new()
        {
            Id = r.Id, Ten = (name.Text ?? "").Trim(), Kind = kOut.IsChecked == true ? "out" : "in", Any = mAny.IsChecked == true, On = r.On,
            Target = _a.Groups[Math.Max(0, tgt.SelectedIndex)].Id, Conds = conds.Select(c => c.Read()).ToList(),
            Phu = phus.Select(c => c.Read()).ToList(), PhuAny = phus.Count > 1 && pAny.IsChecked == true,
        };
        async Task Try()
        {
            var q = Collect();
            if (QuyTacPhanBo.Validate(q) is { } err) { prevBox.IsVisible = true; preview.Text = err; return; }
            preview.Text = "Đang thử…"; prevBox.IsVisible = true;
            var a = _a; var res = await Task.Run(() => a.Preview(q));
            if (res is not { } p) { preview.Text = "Có cột không thấy trong dữ liệu đang nạp — quy tắc sẽ bị bỏ qua cho tới khi file có cột đó."; return; }
            var from = string.Join(", ", p.From.Select(f => $"{_a.LabelOf(f.Group)} {Ui.Num(f.Count)}"));
            var rulesNow = _a.Rules(); var myIdx = rulesNow.FindIndex(x => x.Id == q.Id); if (myIdx < 0) myIdx = rulesNow.Count;
            var set = p.Rows.ToHashSet();
            var cover = q.IsIn ? rulesNow.Take(myIdx).Where(x => x.On && x.IsIn && x.Target != q.Target).Select(x => (R: x, N: a.Preview(x)?.Rows.Count(set.Contains) ?? 0)).Where(x => x.N > 0).ToList() : new();
            var coverTxt = cover.Count == 0 ? "" : old is null && cover.Any(c => c.N == p.Rows.Count)
                ? $" Mọi dòng này cũng khớp quy tắc «{cover.First(c => c.N == p.Rows.Count).R.Ten}» nên khi lưu sẽ tự đặt quy tắc mới LÊN TRÊN quy tắc đó."
                : " Lưu ý: " + string.Join(", ", cover.Select(c => $"{Ui.Num(c.N)} dòng cũng khớp quy tắc số {rulesNow.IndexOf(c.R) + 1} «{c.R.Ten}» đứng trên — quy tắc đó lấy trước"));
            preview.Text = p.Rows.Count == 0 ? "Thử ngay: chưa dòng nào khớp với dữ liệu đang có."
                : q.IsIn ? $"Thử ngay: {Ui.Num(p.Rows.Count)} dòng khớp · theo mặc định đang ở {from} → sẽ vào {_a.LabelOf(q.Target)} (dòng đã chuyển mã không tính)."
                : $"Thử ngay: {Ui.Num(p.Rows.Count)} dòng khớp (theo mặc định: {from}) · dòng nào đang ở {_a.LabelOf(q.Target)} sẽ bị loại ra.";
            preview.Text += coverTxt;
        }
        void Kind() => tgtLbl.Text = kOut.IsChecked == true ? "Loại khỏi nhóm" : "Nhóm đích";
        kIn.IsCheckedChanged += (_, _) => Kind(); Kind();

        var body = new StackPanel { Spacing = 10 };
        Grid Field(string label, Control c) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") }; g.Children.Add(label.Length > 0 ? T(label) : new TextBlock()); Grid.SetColumn(c, 1); g.Children.Add(c); return g; }
        Grid FieldL(TextBlock l, Control c) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") }; g.Children.Add(l); Grid.SetColumn(c, 1); g.Children.Add(c); return g; }
        body.Children.Add(Field("Tên quy tắc", name));
        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 }; kinds.Children.Add(kIn); kinds.Children.Add(kOut);
        body.Children.Add(Field("Loại", kinds));
        body.Children.Add(T("Điều kiện chính — bắt buộc, quyết định dòng thuộc nhóm (vd đoạn mã XAI)", true, 13));
        var match = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 }; match.Children.Add(mAll); match.Children.Add(mAny);
        body.Children.Add(Field("Dòng khớp khi", match));
        body.Children.Add(Muted("Điều kiện (cột · toán tử · giá trị). Ô giá trị gợi ý sẵn các giá trị có trong dữ liệu; «ký tự vị trí … thuộc» dùng ô từ / đến."));
        body.Children.Add(rowsBox);
        var addC = new Button { Content = "＋ Thêm điều kiện chính", Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Left };
        addC.Click += (_, _) => AddRow(null);
        body.Children.Add(addC);
        body.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(0, 2) });
        body.Children.Add(T("Điều kiện phụ — tinh chỉnh, không bắt buộc (vd không có XTC, khách hàng)", true, 13));
        phuMode.Children.Add(pAll); phuMode.Children.Add(pAny);
        phuField = Field("Phần phụ đạt khi", phuMode); PhuVis();
        body.Children.Add(phuField);
        body.Children.Add(Muted("Dòng phải đúng điều kiện chính VÀ phần phụ. «Tất cả»: đúng mọi điều kiện phụ · «Một trong»: chỉ cần đúng 1 điều kiện phụ. Không có điều kiện phụ thì chỉ xét điều kiện chính."));
        body.Children.Add(phuBox);
        var addP = new Button { Content = "＋ Thêm điều kiện phụ", Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Left };
        addP.Click += (_, _) => AddRow(null, true);
        body.Children.Add(addP);
        body.Children.Add(FieldL(tgtLbl, tgt));
        if (_a.KeepDefault) body.Children.Add(Muted("«Đưa vào nhóm»: dòng vẫn phải đúng điều kiện mặc định của nhóm đích ở những cột quy tắc không nhắc tới (vd Tình trạng «Tạm», mã RHL). Muốn bỏ điều kiện mặc định ở cột nào thì thêm điều kiện của chính cột đó.", true));
        var tryB = new Button { Content = "Thử ngay", HorizontalAlignment = HorizontalAlignment.Left }; tryB.Click += async (_, _) => await Try();
        body.Children.Add(tryB);
        body.Children.Add(prevBox);
        var ok = new Button { Content = "Lưu quy tắc", IsDefault = true, Classes = { "primary" } };
        var close = new Button { Content = "Đóng", IsCancel = true };
        body.Children.Add(Ui.Buttons(close, ok));
        var w = Ui.Dialog((old is null ? "Quy tắc phân bổ mới · " : "Sửa quy tắc phân bổ · ") + _a.Module, body, 820);
        close.Click += (_, _) => w.Close();
        ok.Click += async (_, _) =>
        {
            var q = Collect();
            if (QuyTacPhanBo.Validate(q) is { } err) { await Ui.Message(w, err, "Chưa lưu được"); return; }
            if (await _a.Save(q)) w.Close();
        };
        await Ui.Show(this, w);
    }

    private static void Dispatcher(Action a) => Avalonia.Threading.Dispatcher.UIThread.Post(a);
}
