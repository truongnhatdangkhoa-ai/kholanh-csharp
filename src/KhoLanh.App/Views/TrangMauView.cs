using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoKho;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.504 (người dùng duyệt 27/12/2026): Hệ thống › Trang mẫu — MỘT chỗ xem / sửa mẫu cột của mọi module, thay tab «Mẫu» ở Kiểm kê › Nhập kiểm kê,
/// Gia công › Nhập và phần «Mẫu cột phiếu» ở NXT Bột/Sốt › Cấu hình. Dữ liệu mẫu vẫn nằm ở database từng module; xem / sửa theo quyền của module đó.
/// Module mới có trang nhập (<see cref="EntryService"/>) → thêm một <see cref="Nhom"/> ở <see cref="CacNhom"/>.
/// </summary>
public sealed partial class TrangMauView : UserControl, IPage, IUnsaved, IReloadOnShow
{
    public const string Key = "trangmau", KiemKe = "kk", GiaCong = "gc", BotSot = "sk";
    public string Title => "Trang mẫu";
    public string Subtitle => "Mẫu cột của trang nhập / phiếu ở mọi module: tên cột, kiểu, độ rộng, tự điền, công thức.";

    /// <summary>Một module có mẫu: <paramref name="Svc"/> null = mẫu cột phiếu NXT Bột/Sốt.</summary>
    internal sealed record Nhom(string Id, string Ten, string ModuleKey, EntryService? Svc);
    private static List<Nhom> CacNhom()
    {
        var s = App.Services; var o = new List<Nhom>();
        if (s.Session.Can(EntryService.PermKey) && s.Session.Can(KiemKeService.PermKey)) o.Add(new(KiemKe, "Kiểm kê", "m6", s.Entry));
        if (s.Session.Can(KhoLanh.Core.GiaCong.GiaCongService.PermKey)) o.Add(new(GiaCong, "Gia công", "m25gc", s.GiaCongNhap));
        if (s.Session.Can(SoKhoService.PermKey)) o.Add(new(BotSot, "NXT Bột/Sốt", "m3sk", null));
        return o;
    }
    /// <summary>Mục menu hiện khi xem được ít nhất một module có mẫu.</summary>
    internal static bool DuocXem => App.Services.Session.CurrentUser is not null && CacNhom().Count > 0;

    /// <summary>Mở Trang mẫu đúng nhóm + mẫu (nút «Sửa mẫu…» trong module).</summary>
    internal static async Task Mo(Control tu, string nhom, string? mauId = null)
    {
        if (MainWindow.Of(tu) is not { } nav) return;
        nav.Navigate(Key);
        if (nav.TrangCua(Key) is TrangMauView v) await v.Chon(nhom, mauId);
    }

    private readonly List<Nhom> _nhoms = CacNhom();
    private readonly StackPanel _list = new() { Spacing = 2 };
    /// <summary>Nút từng mẫu ở danh sách trái, khóa «nhóm/mã mẫu» — ảnh chụp / kiểm thử.</summary>
    internal readonly Dictionary<string, Button> ListButtons = new();
    private readonly ContentControl _tools = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly TextBlock _state = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _kind = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _name = new() { Width = 320 };
    private Nhom? _nhom;
    private string _id = "";
    /// <summary>Mẫu xem gần nhất trong phiên: màn hình được dựng lại (dữ liệu vừa đổi) thì vẫn ở mẫu đó.</summary>
    private static (string Nhom, string Id) _nho = (KiemKe, "kiem-ke");
    private bool _loaded, _loading, _dirty;
    private string _sig = "";

    public bool HasUnsaved => _dirty;
    private static IBrush LockedBg => AppTheme.Brush("#EEF1F5");
    private static IBrush LockedFg => AppTheme.Brush("#5D6B78");
    private static IBrush WarnFg => AppTheme.Brush("#9A5B00");

    public TrangMauView()
    {
        BuildCot(); BuildSk();
        var top = new Border { Classes = { "card" }, Padding = new Thickness(8, 5), Margin = new Thickness(0, 8, 0, 6), Child = _tools };
        DockPanel.SetDock(top, Dock.Top);
        var left = new Border { Classes = { "card" }, Padding = new Thickness(6), Width = 270, Margin = new Thickness(0, 0, 8, 0), Child = new ScrollViewer { Content = _list } };
        DockPanel.SetDock(left, Dock.Left);
        var head = new WrapPanel
        {
            ItemSpacing = 10, LineSpacing = 4, Margin = new Thickness(0, 0, 0, 8),
            Children = { new TextBlock { Text = "Tên mẫu", VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } }, _name, _kind, _state },
        };
        DockPanel.SetDock(head, Dock.Top);
        _name.TextChanged += (_, _) => Touched();
        var right = new Border { Classes = { "card" }, Padding = new Thickness(10), Child = new DockPanel { Children = { head, _body } } };
        Content = new DockPanel { Children = { top, left, right } };
        AttachedToVisualTree += (_, _) =>
        {
            if (Ui.SkipReload(this) && _loaded) return;
            if (!_dirty) Nap();   // đang sửa dở thì giữ nguyên
        };
    }

    // ------------------------------------------------------------------ danh sách trái

    private static readonly (string Loai, string Ten)[] SkLoais = { ("", "Mẫu chung (mọi loại phiếu)"), ("nhap", "Phiếu nhập"), ("xuat", "Phiếu xuất"), ("chuyen", "Chuyển vị trí") };

    /// <summary>Đọc lại mẫu của mọi module, giữ mẫu đang chọn (không còn thì chọn mẫu đầu).</summary>
    private void Nap(bool show = true)
    {
        _loaded = true;
        _list.Children.Clear(); ListButtons.Clear();
        (Nhom N, string Id)? pick = null, first = null;
        var (gn, gi) = _nhom is null ? _nho : (_nhom.Id, _id);
        foreach (var n in _nhoms)
        {
            _list.Children.Add(new TextBlock { Text = n.Ten, Classes = { "muted" }, FontSize = 12, FontWeight = FontWeight.SemiBold, Margin = new Thickness(10, _list.Children.Count == 0 ? 4 : 12, 0, 2) });
            List<(string Id, string Ten, string Phu)> ds;
            try
            {
                ds = n.Svc is { } svc
                    ? svc.Templates().Select(t => (t.Id, t.Name, KindText(t) + $" · {t.Columns.Count} cột")).ToList()
                    : SkDanhSach();
            }
            catch (Exception ex)
            {
                _list.Children.Add(new TextBlock { Text = "Chưa đọc được: " + (ex is KhoLanh.Core.Services.BusinessException ? ex.Message : Ui.Describe(ex)), FontSize = 12, Foreground = WarnFg, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0) });
                continue;
            }
            foreach (var (id, ten, phu) in ds)
            {
                var b = new Button
                {
                    Classes = { "uitem" },
                    Content = new StackPanel { Children = { new TextBlock { Text = ten, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = phu, Classes = { "muted" }, FontSize = 11.5 } } },
                };
                b.Click += async (_, _) => { if (!(_nhom?.Id == n.Id && _id == id)) await Chon(n.Id, id); };
                ListButtons[n.Id + "/" + id] = b; _list.Children.Add(b);
                first ??= (n, id);
                if (n.Id == gn && id == gi) pick = (n, id);
            }
        }
        if (show && (pick ?? first) is { } p) Hien(p.N, p.Id); else Mark();
    }

    private void Mark() { foreach (var (k, b) in ListButtons) b.Classes.Set("sel", k == _nhom?.Id + "/" + _id); }

    /// <summary>Chọn mẫu; mẫu đang sửa chưa lưu thì hỏi trước. <paramref name="mauId"/> không có → mẫu đầu của nhóm.</summary>
    internal async Task Chon(string nhom, string? mauId)
    {
        if (!_loaded) Nap(show: false);
        if (_nhoms.FirstOrDefault(n => n.Id == nhom) is not { } g) return;
        var id = mauId is not null && ListButtons.ContainsKey(nhom + "/" + mauId) ? mauId
            : ListButtons.Keys.FirstOrDefault(k => k.StartsWith(nhom + "/", StringComparison.Ordinal))?[(nhom.Length + 1)..];
        if (id is null || (_dirty && _nhom?.Id == nhom && _id == id) || !await Leave()) return;
        Hien(g, id);
    }

    private void Hien(Nhom n, string id)
    {
        try
        {
            if (n.Svc is null) { SkHien(n, id); return; }
            if (n.Svc.Templates().FirstOrDefault(t => t.Id == id) is { } t) CotHien(n, t, isNew: false);
        }
        catch (Exception ex) { _state.Text = ex is KhoLanh.Core.Services.BusinessException ? ex.Message : Ui.Describe(ex); _state.Foreground = WarnFg; }
    }

    /// <summary>Đặt phần chung sau khi nạp một mẫu vào bảng bên phải.</summary>
    private void DaHien(Nhom n, string id, bool isNew, Control tools, Control body)
    {
        _nhom = n; _id = id; if (!isNew) _nho = (n.Id, id);
        if (!ReferenceEquals(_tools.Content, tools)) _tools.Content = tools;
        if (!ReferenceEquals(_body.Content, body)) _body.Content = body;
        _sig = Sig(); _dirty = isNew;
        Status(isNew ? "Chưa lưu mẫu…" : "");
        Mark();
    }

    private void Status(string text, bool warn = false)
    {
        _state.Text = text;
        if (warn) _state.Foreground = WarnFg; else _state.ClearValue(TextBlock.ForegroundProperty);
    }

    private string Sig()
    {
        var m = _nhom?.Svc is null ? _skModel : _model;
        return (_name.Text ?? "").Trim() + "\n" + string.Join("\n", m.Snapshot().Select(r => string.Join("\t", r)).Where(l => l.Trim('\t').Length > 0));
    }

    private void Touched()
    {
        if (_loading || _nhom is null || _id.Length == 0) return;   // mẫu mới: luôn là chưa lưu
        _dirty = Sig() != _sig; Status(_dirty ? "Chưa lưu mẫu…" : "");
    }

    /// <summary>Rời mẫu đang sửa chưa lưu → hỏi.</summary>
    private async Task<bool> Leave()
    {
        if (!_dirty) return true;
        if (!await Ui.Confirm(this, $"Mẫu “{(_name.Text ?? "").Trim()}” đang sửa chưa lưu. Bỏ phần đã sửa?", "Mẫu chưa lưu", "Bỏ")) return false;
        _dirty = false;
        return true;
    }

    // ------------------------------------------------------------------ mẫu cột trang nhập (Kiểm kê, Gia công) — chuyển từ tab «Mẫu» (1.62)

    private readonly GridModel _model = new();
    private SheetGrid _grid = null!;
    private ToolRow _cotTools = null!;
    private Button _new = null!, _copy = null!, _use = null!, _apply = null!, _undo = null!, _del = null!, _save = null!;
    private EntryService.Template? _mau;
    private HashSet<string> _locked = new();
    private EntryService Svc => _nhom!.Svc!;

    private void BuildCot()
    {
        Button B(string t, Func<Task> click, string? tip = null) { var b = new Button { Content = t }; if (tip is not null) ToolTip.SetTip(b, tip); b.Click += async (_, _) => await click(); return b; }
        _new = B("+ Mẫu mới", async () => { if (await Leave()) CotHien(_nhom!, NewTemplate(), isNew: true); });
        _copy = B("Nhân bản", async () =>
        {
            if (_mau is null) return;
            var cols = ColumnTable.Read(_model, _mau.Columns.Select(c => c.Key), out _); var name = (_name.Text ?? _mau.Name).Trim() + " (bản sao)";
            if (await Leave()) CotHien(_nhom!, new EntryService.Template("", name, cols, false), isNew: true);
        });
        _use = B("Tạo trang từ mẫu", Use);
        _apply = B("Áp dụng cho trang đã tạo…", Apply, "Đưa bộ cột của mẫu sang các trang đã tạo từ mẫu này: xem trước, chọn trang, hoàn tác được");
        _undo = B("Hoàn tác lần áp dụng", UndoApply);
        _del = B("Xóa mẫu", Delete); _del.Classes.Add("danger");
        _save = B("Lưu mẫu", Save); _save.Classes.Add("primary");
        _cotTools = new ToolRow();
        foreach (var c in new Control[] { _new, _copy, _use, _apply, _undo, ColumnTable.HelpButton(), ToolRow.Gap(), _del, _save }) _cotTools.Children.Add(c);

        _grid = ColumnTable.Grid(_model);
        // 1.117: cột hệ thống của mẫu có sẵn (Size, Trọng lượng, Đặc tính, Tổng Net…) khóa cứng Kiểu / Tự điền / Công thức, không xóa dòng — chỉ đổi tên / độ rộng
        bool Khoa(int r, int c) => c is 1 or 3 or 4 && r < _model.RowCount && _locked.Contains(_model.Get(r, 5));
        _model.CellLocked = Khoa;
        _grid.CellBackground = (r, c) => Khoa(r, c) ? LockedBg : null;
        _grid.CellForeground = (r, c) => Khoa(r, c) ? LockedFg : null;
        _grid.SoftLockHit += () => Status("Cột hệ thống (nền xám): chỉ đổi tên / độ rộng — không sửa kiểu, tự điền, công thức, không xóa.", warn: true);
        _model.Changed += Touched;
    }

    private static string KindText(EntryService.Template t) => t.BuiltIn ? (t.Edited ? "Có sẵn · đã sửa" : "Có sẵn") : "Tự tạo";

    private static EntryService.Template NewTemplate() => new("", "Mẫu mới", new List<GridColumn>
    {
        new("c0", "Mã hàng", 190), new("c1", "Tên hàng", 240) { Auto = EntryRules.Ten }, new("c2", "Size", 90) { Auto = EntryRules.Size },
        new("c3", "Số lượng", 90, "number"), new("c4", "Ghi chú", 200), new("c5", "Ngày", 100, "date") { Auto = EntryRules.Today },
    }, false);

    private void CotHien(Nhom n, EntryService.Template t, bool isNew)
    {
        var tao = n.Svc!.CanEdit; var edit = tao && App.Services.Session.CanViec(n.Id == GiaCong ? "m25gc.mau" : "m6.mau");
        _loading = true;
        try
        {
            _nhom = n; _mau = t;
            _locked = EntryService.SystemKeys(t);
            _name.Text = t.Name; _name.IsReadOnly = !edit;
            _model.ReadOnly = false; ColumnTable.Load(_model, t.Columns); _model.ReadOnly = !edit;
            _grid.Refresh();
            _kind.Text = isNew ? "Mẫu mới — bấm Lưu mẫu" : KindText(t) + (edit && _locked.Count > 0 ? $" · {_locked.Count} cột hệ thống khóa (nền xám, chỉ đổi tên / độ rộng)" : "") + (edit ? "" : " · chỉ xem");
            _use.IsVisible = tao; _new.IsVisible = _copy.IsVisible = _apply.IsVisible = _undo.IsVisible = _save.IsVisible = edit;
            _del.IsVisible = edit && !isNew && (!t.BuiltIn || t.Edited);
            _del.Content = t.BuiltIn ? "Về mặc định" : "Xóa mẫu";
            var dung = EntryView.DungDuoc(t, n.Id == GiaCong);
            _copy.IsEnabled = _apply.IsEnabled = !isNew; _use.IsEnabled = !isNew && dung;
            ToolTip.SetTip(_use, dung ? $"Tạo trang mới ở {n.Ten} theo mẫu này rồi mở ra nhập" : $"Mẫu này thiếu cột cần có của trang {n.Ten} nên không tạo trang được");
            RefreshUndo();
            DaHien(n, t.Id, isNew, _cotTools, _grid);
        }
        finally { _loading = false; }
    }

    private async Task Save()
    {
        if (_mau is null) return;
        var cols = ColumnTable.Read(_model, _mau.Columns.Select(c => c.Key), out var err);
        cols = EntryService.KeepSystemCols(_mau, cols, out var sysErr);   // 1.117
        err ??= sysErr;
        if (err is not null) { await Ui.Message(this, err, "Chưa lưu được mẫu"); return; }
        cols = EntryService.RenameRefs(_mau.Columns, cols);               // 1.117: đổi tên cột → công thức gọi theo tên mới
        var svc = Svc; var name = (_name.Text ?? "").Trim();
        string? id = _mau.Id.Length > 0 ? _mau.Id : null;
        if (id is null && svc.Templates().FirstOrDefault(t => t.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) is { } same
            && !await Ui.Confirm(this, $"Đã có mẫu “{same.Name}”. Thay mẫu đó bằng mẫu này?", "Trùng tên mẫu", "Thay")) return;
        EntryService.Template? saved = null;
        if (!await Ui.Run(this, () => saved = svc.SaveTemplate(name, cols, id))) return;
        _dirty = false; _id = saved!.Id;
        Nap();
        EntryView.MauDaDoi(svc, cacTrang: false);
        Status($"Đã lưu mẫu {DateTime.Now:HH:mm:ss}");
    }

    private async Task Delete()
    {
        if (_mau is null || _mau.Id.Length == 0) return;
        var msg = _mau.BuiltIn ? $"Đưa mẫu “{_mau.Name}” về như mặc định (bỏ phần đã sửa)?" : $"Xóa mẫu “{_mau.Name}”? Các trang đã tạo từ mẫu không bị ảnh hưởng.";
        if (!await Ui.Confirm(this, msg, _mau.BuiltIn ? "Về mặc định" : "Xóa mẫu", _mau.BuiltIn ? "Về mặc định" : "Xóa")) return;
        var id = _mau.Id; var svc = Svc; var nhom = _nhom!.Id; var giu = _mau.BuiltIn;
        if (!await Ui.Run(this, () => svc.DeleteTemplate(id))) return;
        _dirty = false;
        Nap(show: false);
        EntryView.MauDaDoi(svc, cacTrang: false);
        await Chon(nhom, giu ? id : null);
    }

    /// <summary>Mẫu đang sửa chưa lưu → hỏi lưu trước khi dùng. True = đã lưu, làm tiếp được.</summary>
    private async Task<bool> LuuTruoc(string cauHoi, string tieuDe, string nut)
    {
        if (!_dirty) return true;
        if (!await Ui.Confirm(this, cauHoi, tieuDe, nut)) return false;
        await Save();
        return !_dirty;
    }

    /// <summary>Tạo trang mới theo mẫu đang chọn rồi mở ở module của mẫu.</summary>
    private async Task Use()
    {
        if (_mau is null || _mau.Id.Length == 0 || MainWindow.Of(this) is not { } nav) return;
        if (!await LuuTruoc("Mẫu đang sửa chưa lưu. Lưu mẫu rồi tạo trang?", "Tạo trang", "Lưu và tạo")) return;
        var tpl = _mau; var svc = Svc; var key = _nhom!.ModuleKey;
        var name = await Ui.Prompt(this, "Tên trang mới:", "Tạo trang từ mẫu", tpl.Name + " " + DateTime.Now.ToString("dd/MM/yyyy"));
        if (name is null) return;
        EntryService.PageInfo? p = null;
        if (!await Ui.Run(this, () => p = svc.Create(name, tpl))) return;
        nav.Navigate(key);
        switch (nav.TrangCua(key == "m6" ? "m9" : key))
        {
            case KiemKeView kv: await kv.MoTrangMoi(p!.Id); break;
            case GiaCongView gv: await gv.MoTrangMoi(p!.Id); break;
        }
    }

    private void RefreshUndo()
    {
        try { var l = _nhom!.Svc!.LastApply(); _undo.IsEnabled = l is not null; ToolTip.SetTip(_undo, l is { } x ? $"Trả bộ cột cũ cho {x.pages} trang (mẫu “{x.name}”, {x.at})" : "Chưa có lần áp dụng nào"); }
        catch { _undo.IsEnabled = false; }
    }

    /// <summary>1.295: đưa bộ cột của mẫu (thêm cột, đổi chỗ, đổi tên) sang các trang đã tạo từ mẫu — xem trước, chọn trang, hoàn tác được.</summary>
    private async Task Apply()
    {
        if (_mau is null || _mau.Id.Length == 0) return;
        if (!await LuuTruoc("Mẫu đang sửa chưa lưu. Lưu mẫu rồi xem các trang sẽ đổi?", "Áp dụng mẫu", "Lưu và tiếp tục")) return;
        var tpl = _mau; var svc = Svc;
        if (!await EntryView.LuuHet(svc)) return;   // trang đang nhập dở trong module (kể cả cửa sổ riêng) → lưu trước
        List<EntryService.TemplateChange> plan = new();
        if (!await Ui.Run(this, () => plan = svc.PlanApplyTemplate(tpl))) return;
        if (plan.Count == 0) { await Ui.Message(this, $"Các trang tạo từ mẫu “{tpl.Name}” đã có đúng bộ cột của mẫu — không có gì để đổi.", "Áp dụng mẫu"); return; }

        var checks = plan.Select(c => new CheckBox { IsChecked = true, Content = new StackPanel { Children = {
            new TextBlock { Text = c.Page.Name, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = c.Summary, Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 } } } }).ToList();
        var list = new StackPanel { Spacing = 6 }; foreach (var c in checks) list.Children.Add(c);
        var ok = new Button { Content = "Áp dụng", Classes = { "primary" } }; var cancel = new Button { Content = "Đóng" };
        var all = new Button { Content = "Chọn / bỏ tất cả" };
        var note = new TextBlock { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 680,
            Text = "Chỉ đổi danh sách cột (thêm cột, đổi chỗ, đổi tên). Dữ liệu đã nhập, màu ô và kiểu chữ giữ nguyên; cột người dùng tự thêm vào trang nằm cuối. Sau khi áp dụng có thể bấm «Hoàn tác lần áp dụng»." };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { all, cancel, ok } };
        var body = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(note, Dock.Top); DockPanel.SetDock(btns, Dock.Bottom);
        note.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(note); body.Children.Add(btns);
        body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 360 });
        var w = new Window { Title = $"Áp dụng mẫu “{tpl.Name}” — {plan.Count} trang sẽ đổi", Width = 720, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = body, ShowInTaskbar = false };
        var go = false;
        all.Click += (_, _) => { var v = checks.Any(c => c.IsChecked != true); foreach (var c in checks) c.IsChecked = v; };
        cancel.Click += (_, _) => w.Close();
        ok.Click += (_, _) => { go = true; w.Close(); };
        await Ui.Show(this, w);
        if (!go) return;
        var ids = plan.Where((_, i) => checks[i].IsChecked == true).Select(c => c.Page.Id).ToList();
        if (ids.Count == 0) return;
        var n = 0;
        if (!await Ui.Run(this, () => n = svc.ApplyTemplate(tpl, ids))) return;
        EntryView.MauDaDoi(svc, cacTrang: true);
        RefreshUndo();
        Status($"Đã áp dụng mẫu cho {n} trang");
    }

    private async Task UndoApply()
    {
        var svc = Svc;
        if (svc.LastApply() is not { } l) return;
        if (!await Ui.Confirm(this, $"Trả bộ cột cũ cho {l.pages} trang (lần áp dụng mẫu “{l.name}” lúc {l.at})?", "Hoàn tác áp dụng mẫu", "Hoàn tác")) return;
        if (!await EntryView.LuuHet(svc)) return;
        var n = 0;
        if (!await Ui.Run(this, () => n = svc.UndoApplyTemplate())) return;
        EntryView.MauDaDoi(svc, cacTrang: true);
        RefreshUndo();
        Status($"Đã hoàn tác cho {n} trang");
    }
}
