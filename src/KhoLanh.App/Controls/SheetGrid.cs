using System.Globalization;
using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KhoLanh.Core.Grid;

namespace KhoLanh.App.Controls;

/// <summary>
/// Lưới kiểu Excel tự vẽ (chỉ vẽ phần đang thấy nên mượt với hàng chục nghìn dòng):
/// chọn ô / vùng bằng chuột hoặc phím, gõ là sửa, F2 / nhấp đúp sửa tiếp, Enter / Tab di chuyển,
/// Ctrl+C / X / V chép dán qua Excel, Delete xóa, Ctrl+Z / Y hoàn tác, Ctrl+D điền xuống, kéo mép tiêu đề để đổi độ rộng cột.
/// </summary>
public sealed class SheetGrid : UserControl
{
    private readonly GridSurface _surface;
    private readonly ScrollBar _vbar = new() { Orientation = Orientation.Vertical, SmallChange = 1, LargeChange = 20 };
    private readonly ScrollBar _hbar = new() { Orientation = Orientation.Horizontal, SmallChange = 40, LargeChange = 400 };
    private readonly TextBox _editor = new()
    {
        IsVisible = false, BorderThickness = new Thickness(2), BorderBrush = AppTheme.Brush("#1F6FD6"),
        Padding = new Thickness(4, 2), MinHeight = 0, CornerRadius = new CornerRadius(0), AcceptsReturn = false, FontSize = 13,
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    private readonly Canvas _overlay = new();

    public GridModel Model { get; }
    // Dòng chọn lưu theo "dòng đang hiện" (VR / VA); khi có bộ lọc, dòng hiện thứ v là dòng dữ liệu ToModel(v).
    // Mọi API công khai (Row, AnchorRow, Selection, Select, SelectRange, Display, CellBackground) dùng chỉ số dòng DỮ LIỆU như trước.
    internal int VR, VA;
    public int Row => ToModel(VR);
    public int AnchorRow => ToModel(VA);
    public int Col { get; internal set; }
    public int AnchorCol { get; internal set; }
    public CellRange Selection => CellRange.Of(ToModel(VA), AnchorCol, ToModel(VR), Col);
    internal CellRange VSel => CellRange.Of(VA, AnchorCol, VR, Col);
    // 1.272: chọn nhiều vùng rời nhau như Excel (Ctrl + bấm / kéo): các vùng đã chọn trước (theo dòng ĐANG HIỆN) + vùng hiện tại VSel
    internal readonly List<CellRange> Extra = new();
    internal bool KeepExtra;
    internal IEnumerable<CellRange> AllSel() => Extra.Append(VSel);
    internal bool InExtra(int r, int c) { foreach (var x in Extra) if (x.Contains(r, c)) return true; return false; }
    internal void AddCurrentToExtra() { var v = VSel; if (!Extra.Contains(v)) Extra.Add(v); }
    /// <summary>1.273: Ctrl + bấm vào vùng đã chọn (ô / số dòng / tiêu đề cột) khi đang chọn nhiều vùng → bỏ riêng vùng đó; true = đã bỏ.</summary>
    internal bool TryDeselect(int r, int c)
    {
        if (Extra.Count == 0) return false;
        bool Hit(CellRange x) => r >= 0 && c >= 0 ? x.Contains(r, c) : r >= 0 ? r >= x.R1 && r <= x.R2 : c >= 0 && c >= x.C1 && c <= x.C2;
        for (var i = Extra.Count - 1; i >= 0; i--)
            if (Hit(Extra[i])) { Extra.RemoveAt(i); Redraw(); SelectionChanged?.Invoke(); return true; }
        if (Hit(VSel))
        {   // vùng đang chọn bị bỏ → vùng chọn trước đó thành vùng đang chọn
            var x = Extra[^1]; Extra.RemoveAt(Extra.Count - 1);
            VA = x.R1; AnchorCol = x.C1; VR = x.R2; Col = x.C2;
            Redraw(); SelectionChanged?.Invoke(); return true;
        }
        return false;
    }
    /// <summary>Có chọn nhiều vùng rời nhau không.</summary>
    public bool MultiSelect => Extra.Count > 0;
    /// <summary>1.461: đang gõ dở trong một ô.</summary>
    public bool Editing => _editing;
    /// <summary>Số dòng trống thêm ở cuối để gõ / dán tiếp.</summary>
    public int SpareRows { get; set; } = 20;
    /// <summary>Chữ hiện giữa bảng khi bảng chỉ đọc không có dòng nào (null = không hiện).</summary>
    public string? EmptyText { get; set; } = "Không có dòng nào.";
    /// <summary>Định dạng hiển thị (giá trị lưu vẫn là chuỗi gốc).</summary>
    public Func<int, int, string, string>? Display { get; set; }
    /// <summary>Màu nền riêng từng ô (null = mặc định).</summary>
    public Func<int, int, IBrush?>? CellBackground { get; set; }
    /// <summary>Màu chữ riêng từng ô (null = mặc định) — vd dòng đã khóa hiện mờ.</summary>
    public Func<int, int, IBrush?>? CellForeground { get; set; }
    /// <summary>1.73: chú thích khi rê chuột lên ô (dòng DỮ LIỆU, cột) — null = không có (vd Nhập liệu kiểm kê báo trùng / số lỗi).</summary>
    public Func<int, int, string?>? CellTip { get; set; }
    /// <summary>1.323: biểu tượng «hộp có mũi tên đi ra» cạnh số dòng (dòng DỮ LIỆU) — trả chú thích khi rê chuột, null = không có biểu tượng (vd Bảng dữ liệu kiểm kê: dòng đã xuất).</summary>
    public Func<int, string?>? RowMarkTip { get; set; }
    /// <summary>Dòng nào được cộng vào dòng Tổng cuối bảng (null = mọi dòng trừ dòng tổng có sẵn) — vd bảng có dòng nhóm + dòng chi tiết thì chỉ cộng dòng chi tiết.</summary>
    public Func<int, bool>? TotalsRowFilter { get; set; }
    /// <summary>Dòng tổng / nhóm (▾ ▸ "Tổng …") vẫn được cộng vào dòng Tổng — vd nhóm đang thu gọn chỉ còn dòng tổng nhóm.</summary>
    public Func<int, bool>? TotalsKeepRow { get; set; }
    /// <summary>1.192: dòng KHÓA MỜ (vd ô đã xuất hết ở phiếu trước): không có ô tích, không tính là đã chọn, số ở cột <see cref="CheckCol"/> không cộng vào dòng Tổng / Đã chọn (không dồn vào phiếu mới).</summary>
    public Func<int, bool>? RowLocked { get; set; }
    internal bool IsRowLocked(int m) => RowLocked?.Invoke(m) == true;
    /// <summary>1.95: dòng chữ đậm (vd dòng tổng ngày ở Đối chiếu hàng ngày).</summary>
    public Func<int, bool>? RowBold { get; set; }
    /// <summary>1.291: kiểu chữ từng ô (cờ: 1 đậm · 2 nghiêng · 4 gạch chân · 8 gạch ngang), tham số = (dòng dữ liệu, cột).</summary>
    public Func<int, int, int>? CellStyle { get; set; }
    public event Action? SelectionChanged;
    /// <summary>Bấm chuột trái (thả ra) vào một dòng dữ liệu — chỉ số dòng dữ liệu (model).</summary>
    public Action<int>? RowClicked { get; set; }
    /// <summary>1.531: cột vẽ CÔNG TẮC gạt (chữ «Mở» = bật, chữ khác = tắt; để trống = không vẽ). Bấm 1 lần vào ô = <see cref="SwitchClicked"/>, không đổi dòng đang chọn. -1 = không có.</summary>
    public int SwitchCol { get; set; } = -1;
    public Action<int>? SwitchClicked { get; set; }
    public const string SwitchOn = "Mở", SwitchOff = "Tắt";
    /// <summary>Đổi bộ lọc cột (dòng tìm kiếm / danh sách lọc).</summary>
    public event Action? FilterChanged;
    /// <summary>Có dòng tìm kiếm theo cột + nút lọc ▾ ở tiêu đề (mặc định bật cho mọi bảng; tắt cho bảng tóm tắt vài dòng).</summary>
    public bool Filterable { get => _filterable; set { _filterable = value; if (!value) ClearFilters(); UpdateScroll(); Redraw(); } }
    private bool _filterable = true;

    /// <summary>Chiều cao dòng theo mật độ bảng của tài khoản (Gọn 22 · Vừa 26 · Thoáng 32 — <see cref="AppTheme.Density"/>).</summary>
    internal static double RowH => AppTheme.RowHeight;
    /// <summary>1.422: chiều cao dòng riêng của bảng này (kéo viền dưới số dòng / menu «Chiều cao dòng…») — mọi dòng của bảng cùng cao như nhau,
    /// nên kéo 1 dòng = đổi cả bảng (giống Excel khi bôi đen tất cả rồi kéo). NaN = theo mật độ tài khoản (<see cref="RowH"/>).</summary>
    public double RowHeightOverride
    {
        get => _rowH;
        set
        {
            var v = double.IsNaN(value) ? value : Math.Clamp(Math.Round(value), MinRowH, MaxRowH);
            _rowH = v; UpdateScroll(); Redraw(); InvalidateMeasure();
        }
    }
    /// <summary>1.542: người dùng vừa đổi chiều cao dòng (menu «Chiều cao dòng…», thả chuột sau khi kéo viền, bấm đúp viền) — bảng nhập lưu theo tài khoản.
    /// Không báo khi đang kéo (mỗi lần rê chuột) hay khi code tự đặt <see cref="RowHeightOverride"/>.</summary>
    public event Action? RowHeightChanged;
    internal void NoteRowHeightChanged() => RowHeightChanged?.Invoke();
    private double _rowH = double.NaN;
    internal const double MinRowH = 16, MaxRowH = 160;
    /// <summary>Chiều cao dòng đang dùng của bảng này.</summary>
    internal double RH => double.IsNaN(_rowH) ? RowH : _rowH;
    internal const double HeadH = 28;
    /// <summary>Chiều cao dòng tìm kiếm theo cột (dưới tiêu đề).</summary>
    internal const double FilterH = 26;
    /// <summary>Tổng chiều cao phần đầu bảng (tiêu đề + dòng tìm kiếm nếu có).</summary>
    internal double TopH => HeadH + (ShowFilterRow ? FilterH : 0);
    /// <summary>Dòng tìm kiếm chỉ hiện khi bảng đủ cao (≥ 6 dòng sau khi thêm) — bảng con thấp / cố định chiều cao không bị mất dòng
    /// (1.51: sau 1.49 nhiều bảng con chỉ còn thấy 1 dòng). Bảng thấp vẫn lọc được bằng nút ▾ ở tiêu đề; đang lọc bằng chữ thì luôn hiện.</summary>
    /// <summary>Chiều cao để thấy đủ <paramref name="rows"/> dòng (kèm thanh cuộn ngang; từ 6 dòng kèm cả dòng tìm kiếm cột), tối đa <paramref name="max"/>.</summary>
    public static double FitHeight(int rows, double max = double.PositiveInfinity)
    {
        rows = Math.Max(1, rows);
        return Math.Min(max, HeadH + RowH * rows + 22 + (rows >= 6 ? FilterH : 0));
    }
    internal bool ShowFilterRow => _filterable && (_surface.Bounds.Height <= 0 || _surface.Bounds.Height >= HeadH + FilterH + RH * 6
        || _filters.Values.Any(f => f.Text.Trim().Length > 0));
    internal double NumW => Math.Max(44, (Math.Max(Model.RowCount + SpareRows, 1).ToString().Length) * 8 + 18);
    internal double RowHeadW => NumW + (HasCheck ? CheckW : 0);

    // ------------------------------------------------------------------ ô chọn đầu dòng (1.50 — chọn hàng xuất thay vì gõ số)
    internal const double CheckW = 26;
    /// <summary>Cột số lượng gắn với ô chọn ☐ đầu dòng: tích = điền <see cref="CheckFill"/> (thường là tồn còn xuất được), bỏ tích = xóa;
    /// ô có số &gt; 0 thì hiện đã tích. Tích ô tiêu đề = chọn / bỏ mọi dòng ĐANG HIỆN (sau lọc). Phím cách = tích các dòng đang chọn. -1 = không có.</summary>
    public int CheckCol { get => _checkCol; set { _checkCol = value; _sumDirty = true; UpdateScroll(); Redraw(); } }
    private int _checkCol = -1;
    /// <summary>Giá trị điền vào cột <see cref="CheckCol"/> khi tích dòng (dòng dữ liệu → chữ).</summary>
    public Func<int, string>? CheckFill { get; set; }
    internal bool HasCheckCol => _checkCol >= 0 && _checkCol < Model.ColCount && !Model.ReadOnly && !Model.Columns[_checkCol].ReadOnly;
    internal bool HasCheck => HasCheckCol || TickMode;

    // 1.93: ô tích CHỌN DÒNG (không ghi vào dữ liệu) — mọi bảng sửa được tự có (bảng chỉ xem thì không), ô tiêu đề = tích hết.
    // Dòng đã tích: dòng "Đã chọn" ở đáy bảng, chuột phải › Xóa / Chép dòng đã tích, View đọc CheckedRows (vd In chứng từ › ngày in).
    /// <summary>Ô tích chọn dòng: null = tự (bảng sửa được thì có), true / false = ép bật / tắt. Bảng có <see cref="CheckCol"/> dùng cột đó.</summary>
    public bool? RowChecks { get => _rowChecks; set { _rowChecks = value; _sumDirty = true; UpdateScroll(); Redraw(); } }
    private bool? _rowChecks;
    internal bool TickMode => _checkCol < 0 && (_rowChecks ?? !Model.ReadOnly) && Model.ColCount > 0;
    internal HashSet<int> _ticks = new();
    private (int Loads, int Rows) _tickVer = (-1, -1);
    /// <summary>Đổi dòng đã tích (chế độ ô tích chọn dòng).</summary>
    public event Action? ChecksChanged;
    /// <summary>Các dòng dữ liệu đã tích (theo thứ tự dòng).</summary>
    public IReadOnlyList<int> CheckedRows => Enumerable.Range(0, Model.RowCount).Where(IsChecked).ToList();
    /// <summary>
    /// Các dòng DỮ LIỆU đang bôi đen, theo thứ tự đang thấy — đúng cả khi bảng đang sắp xếp / lọc.
    /// KHÔNG dùng <c>Enumerable.Range(Selection.R1, Selection.Rows)</c> cho thao tác hàng loạt: <see cref="Selection"/> chỉ đổi 2 đầu vùng chọn
    /// sang chỉ số dữ liệu, khi sắp xếp / lọc các dòng ở giữa là dòng KHÁC (bỏ sót / làm nhầm dòng ẩn). Dòng trống dự phòng không tính.
    /// </summary>
    public IReadOnlyList<int> SelectedRows
    {
        get
        {
            var l = new List<int>(); var seen = new HashSet<int>();
            foreach (var s in AllSel().OrderBy(x => x.R1))
            {
                if (s.R1 < 0) continue;
                for (var v = s.R1; v <= s.R2; v++) { var m = ToModel(v); if (m >= 0 && m < Model.RowCount && seen.Add(m)) l.Add(m); }
            }
            return l;
        }
    }
    /// <summary>Dòng đã tích (nếu có), không thì dòng đang bôi đen (<see cref="SelectedRows"/>) — cho nút xóa / gộp / mở hàng loạt.</summary>
    public IReadOnlyList<int> PickedRows { get { var c = CheckedRows; return c.Count > 0 ? c : SelectedRows; } }
    /// <summary>Nạp dữ liệu mới / thêm / xóa dòng → bỏ tích (chỉ số dòng đã đổi).</summary>
    private void SyncTicks()
    {
        var v = (Model.Loads, Model.RowCount);
        if (v == _tickVer) return;
        _tickVer = v;
        if (_ticks.Count > 0) { _ticks.Clear(); ChecksChanged?.Invoke(); }
    }
    /// <summary>Phím cách = tích: bảng có cột tích, hoặc bảng chỉ xem có ô tích (bảng sửa được: phím cách để gõ).</summary>
    private bool SpaceTicks => HasCheckCol || (TickMode && Model.ReadOnly);
    // 1.194: cột "mã" (có giá trị bắt đầu bằng số 0 như 01082026) canh TRÁI cả cột — trước chỉ ô có số 0 đầu canh trái, ô khác (10082026) canh phải nên cột lệch nhau
    private (int, int, int) _codeVer = (-1, -1, -1);
    private readonly Dictionary<int, bool> _codeCols = new();
    internal bool IsCodeColumn(int c)
    {
        var ver = (Model.Version, Model.Loads, Model.ColCount);
        if (ver != _codeVer) { _codeVer = ver; _codeCols.Clear(); }
        if (_codeCols.TryGetValue(c, out var hit)) return hit;
        var code = false;
        if (c >= 0 && c < Model.ColCount && Model.Columns[c].Type == "text")
            for (var r = 0; r < Model.RowCount && r < 500 && !code; r++)
            {
                var v = Model.Get(r, c);
                code = v.Length > 1 && v[0] == '0' && char.IsDigit(v[1]);
            }
        return _codeCols[c] = code;
    }
    internal bool IsChecked(int m)
    {
        if (m < 0 || m >= Model.RowCount || IsRowLocked(m)) return false;
        if (TickMode) { SyncTicks(); return _ticks.Contains(m); }
        var v = Model.Get(m, _checkCol).Trim();
        return v.Length > 0 && v != "0" && !(GridFilter.TryNumber(v, out var n) && n <= 0);
    }
    /// <summary>Tích / bỏ tích các dòng dữ liệu (1 lần hoàn tác).</summary>
    public void SetChecked(IEnumerable<int> rows, bool on)
    {
        if (TickMode)
        {
            SyncTicks();
            var ch = false;
            foreach (var m in rows) if (m >= 0 && m < Model.RowCount && !IsRowLocked(m) && (on ? _ticks.Add(m) : _ticks.Remove(m))) ch = true;
            if (ch) { _sumDirty = true; Redraw(); ChecksChanged?.Invoke(); }
            return;
        }
        if (!HasCheck) return;
        Model.SetCells(rows.Where(m => m >= 0 && m < Model.RowCount && !IsRowLocked(m) && IsChecked(m) != on)
            .Select(m => (m, _checkCol, on ? (CheckFill?.Invoke(m) ?? "1") : "")).ToList());
    }
    internal void ToggleRows(IReadOnlyCollection<int> rows)
    {
        if (rows.Count == 0) return;
        SetChecked(rows, !rows.All(IsChecked));
    }
    /// <summary>Trạng thái ô tích tiêu đề: true = mọi dòng đang hiện đã tích, null = một phần, false = chưa dòng nào.</summary>
    internal bool? MasterState()
    {
        var cnt = VCount; if (cnt == 0) return false;
        var n = 0; var free = 0;
        for (var v = 0; v < cnt; v++) { var m = ToModel(v); if (IsRowLocked(m)) continue; free++; if (IsChecked(m)) n++; }   // không cấp phát — gọi mỗi lần vẽ; dòng khóa mờ không tính
        cnt = free; if (cnt == 0) return false;
        return n == 0 ? false : n == cnt ? true : null;
    }
    internal int TopRow;          // dòng đầu đang thấy
    internal double OffsetX;      // cuộn ngang (px)
    private bool _editing, _typedEdit;

    // ------------------------------------------------------------------ lọc (1.49)
    private readonly Dictionary<string, ColumnFilter> _filters = new();
    private List<int>? _map;                       // null = không lọc; còn lại: các dòng dữ liệu đang hiện
    private int _seenLoads = -1, _seenRows = -1;
    private readonly TextBox _fEditor = new()
    {
        IsVisible = false, BorderThickness = new Thickness(2), BorderBrush = AppTheme.Brush("#1F6FD6"), PlaceholderText = "Tìm trong cột…",
        Padding = new Thickness(4, 1), MinHeight = 0, CornerRadius = new CornerRadius(0), FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center,
    };
    private int _fCol = -1;
    private readonly DispatcherTimer _fTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };

    // ------------------------------------------------------------------ sắp xếp (1.71): bấm tiêu đề cột → A→Z, bấm lại → Z→A (chỉ đổi thứ tự hiện)
    private string? _sortKey; private bool _sortDesc;
    private int[]? _inv;                           // dòng dữ liệu → vị trí đang hiện (khi sắp xếp; -1 = đang ẩn)
    public bool Sortable { get; set; } = true;
    internal int SortCol { get { if (_sortKey is null) return -1; for (var c = 0; c < Model.ColCount; c++) if (FKey(Model.Columns[c], c) == _sortKey) return c; return -1; } }
    internal bool SortDesc => _sortDesc;
    /// <summary>Bấm tiêu đề cột: lần đầu A→Z, các lần sau đảo A→Z ↔ Z→A.</summary>
    public void ToggleSort(int c)
    {
        if (!Sortable || c < 0 || c >= Model.ColCount) return;
        if (_editing) Commit(0, 0);
        var k = FKey(Model.Columns[c], c);
        if (_sortKey == k) _sortDesc = !_sortDesc; else { _sortKey = k; _sortDesc = false; }
        ApplyFilter(); SortChanged?.Invoke();
    }
    public void ClearSort() { if (_sortKey is null) return; _sortKey = null; _sortDesc = false; ApplyFilter(); SortChanged?.Invoke(); }
    /// <summary>1.292: sắp xếp vừa đổi (bấm tiêu đề / menu / bỏ sắp xếp).</summary>
    public event Action? SortChanged;
    public bool IsSorted => _sortKey is not null;
    /// <summary>1.292: ghi thứ tự đang xếp vào chính dữ liệu (để lưu được) rồi bỏ trạng thái sắp xếp. Không làm khi đang lọc. Trả true nếu đã đổi thứ tự.</summary>
    public bool ApplySortToData()
    {
        if (_sortKey is null || _filterOn || _map is null || Model.ReadOnly) return false;
        if (_editing) Commit(0, 0);
        var order = _map.Where(r => r >= 0 && r < Model.RowCount).Take(Model.UsedRows()).ToList();
        var ok = Model.ApplyOrder(order);
        _sortKey = null; _sortDesc = false; ApplyFilter();
        return ok;
    }
    /// <summary>1.94: co giãn cột vừa dữ liệu (bấm đúp viền phải tiêu đề cột, như Excel): rộng = chữ dài nhất của tiêu đề / các dòng đang hiện.</summary>
    public void AutoFitColumn(int c)
    {
        if (c < 0 || c >= Model.ColCount || Model.Columns[c].Width < 4) return;   // cột ẩn (rộng 0) giữ nguyên
        if (_editing) Commit(0, 0);
        var col = Model.Columns[c];
        var face = new Typeface(FontFamily.Default);
        var head = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        double W(string t, Typeface tf) => new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 13, null).Width;
        var hdr = col.Header + (SortCol == c ? " ▼" : "");
        var w = W(hdr, head) + 14 + (Filterable ? GridSurface.DropW : 0);
        // chỉ đo các chữ dài nhất (theo số ký tự) — bảng hàng chục nghìn dòng vẫn tức thì
        var texts = new HashSet<string>();
        foreach (var m in ShownRows)
        {
            var t = CellText(m, c);
            var nl = t.IndexOfAny(new[] { '\r', '\n' }); if (nl >= 0) t = t[..nl] + " …";
            if (t.Length > 0) texts.Add(t);
        }
        foreach (var t in texts.OrderByDescending(t => t.Length).Take(300)) w = Math.Max(w, W(t, face) + 14);
        col.Width = Math.Clamp(Math.Ceiling(w), 36, 720);
        _sumDirty = true; UpdateScroll(); Redraw();
    }

    // 1.218: TỰ GIÃN CỘT theo dữ liệu (người dùng: "một số bảng không tự co giãn theo kích thước dữ liệu, fix toàn bộ"): chữ dài hơn bề rộng cột thì cột tự rộng ra
    // (chỉ GIÃN, không thu nhỏ — bề rộng thiết kế của từng bảng là mức tối thiểu; cột ẩn rộng 0 giữ nguyên; cột người dùng tự kéo giữ nguyên; tối đa GrowMax).
    // Chạy khi nạp dữ liệu mới / lần đầu hiện, và sau khi sửa ô (gom 1 lần ở mức ưu tiên nền).
    /// <summary>Tắt cho bảng cần giữ bề rộng cột cố định.</summary>
    public bool AutoGrow { get; set; } = true;
    public const double GrowMax = 420;
    private readonly HashSet<string> _manualCols = new();
    private bool _grown, _growPending;
    private void ScheduleGrow()
    {
        if (!AutoGrow || _growPending) return;
        _growPending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { _growPending = false; AutoGrowColumns(); }, Avalonia.Threading.DispatcherPriority.Background);
    }
    /// <summary>Giãn các cột có chữ dài hơn bề rộng hiện tại (không bao giờ thu nhỏ). Trả true nếu có cột đổi.</summary>
    public bool AutoGrowColumns()
    {
        if (!AutoGrow || Model.ColCount == 0 || Model.RowCount == 0 && Model.Columns.All(c => c.Header.Length == 0)) return false;
        var face = new Typeface(FontFamily.Default);
        var head = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        double W(string t, Typeface tf) => new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 13, null).Width;
        var scan = Math.Min(Model.RowCount, 4000); var changed = false; var fill = FillCol();
        if (FillSpread && _manualCols.Count == 0) { changed = _spread.Count > 0; for (var c = 0; c < Model.ColCount; c++) Model.Columns[c].Width = BaseWidth(c); }   // 1.471: đo theo bề rộng gốc, xong chia lại chỗ thừa
        for (var c = 0; c < Model.ColCount; c++)
        {
            var col = Model.Columns[c];
            if (c == fill || col.Width < 4 || _manualCols.Contains(FKey(col, c))) continue;
            var need = W(col.Header + (SortCol == c ? " ▼" : ""), head) + 14 + (Filterable ? GridSurface.DropW : 0);
            // chỉ đo vài chữ dài nhất (chọn theo độ dài) — bảng hàng chục nghìn dòng vẫn tức thì
            var best = new List<(int len, int m)>(24);
            for (var m = 0; m < scan; m++)
            {
                var len = Display is null ? Model.Get(m, c).Length : CellText(m, c).Length;
                if (len == 0) continue;
                if (best.Count < 24) best.Add((len, m)); else { var mi = 0; for (var i = 1; i < best.Count; i++) if (best[i].len < best[mi].len) mi = i; if (len > best[mi].len) best[mi] = (len, m); }
            }
            foreach (var (_, m) in best)
            {
                var t = CellText(m, c); var nl = t.IndexOfAny(new[] { '\r', '\n' }); if (nl >= 0) t = t[..nl] + " …";
                need = Math.Max(need, W(t, face) + 14);
            }
            need = Math.Min(Math.Ceiling(need), GrowMax);
            if (need > col.Width + 1) { col.Width = need; changed = true; }
        }
        if (changed) { _sumDirty = true; UpdateScroll(); Redraw(); }
        return changed;
    }

    /// <summary>1.271: bấm nút ở tiêu đề: chưa xếp / cột khác → A→Z; đang A→Z → Z→A; đang Z→A → bỏ sắp xếp.</summary>
    internal void CycleSort(int c)
    {
        if (SortCol != c) SetSort(c, false); else if (!_sortDesc) SetSort(c, true); else SetSort(c, null);
    }

    /// <summary>1.94: sắp xếp theo cột (false = A→Z, true = Z→A, null = bỏ sắp xếp) — từ nút ▾ của cột / chuột phải.</summary>
    public void SetSort(int c, bool? desc)
    {
        if (!Sortable || c < 0 || c >= Model.ColCount) return;
        if (_editing) Commit(0, 0);
        if (desc is null) { ClearSort(); return; }
        _sortKey = FKey(Model.Columns[c], c); _sortDesc = desc.Value;
        ApplyFilter(); SortChanged?.Invoke();
    }
    private bool _filterOn;
    public bool IsFiltered => _filterOn;
    /// <summary>Các dòng dữ liệu đang hiện (khi không lọc: mọi dòng).</summary>
    public IReadOnlyList<int> ShownRows => _map ?? (IReadOnlyList<int>)Enumerable.Range(0, Model.RowCount).ToList();
    internal int VCount => _map?.Count ?? Model.RowCount;
    internal int ToModel(int v) => _map is null || v < 0 ? v : v < _map.Count ? _map[v] : Model.RowCount + (v - _map.Count);
    internal int ToVisual(int m)
    {
        if (_map is null) return m;
        if (m >= Model.RowCount) return _map.Count + (m - Model.RowCount);
        if (_inv is not null) { var v = m >= 0 && m < _inv.Length ? _inv[m] : -1; return v >= 0 ? v : Math.Max(0, Math.Min(m, _map.Count - 1)); }
        var i = _map.BinarySearch(m);
        return i >= 0 ? i : Math.Min(~i, Math.Max(0, _map.Count - 1));
    }
    private static string FKey(GridColumn col, int c) => string.IsNullOrEmpty(col.Key) ? "#" + c : col.Key;
    internal ColumnFilter? FilterOf(int c) => c >= 0 && c < Model.ColCount && _filters.TryGetValue(FKey(Model.Columns[c], c), out var f) && f.Active ? f : null;
    internal string CellTextForTest(int m, int c) => CellText(m, c);
    internal string CellText(int m, int c) { var raw = Model.Get(m, c); return ShowText(m, c, raw); }

    // ------------------------------------------------------------------ định dạng số thống nhất (1.71): 1,500.00 kg · 1,500 kiện
    /// <summary>Tự viết lại số theo loại cột (trọng lượng / net 2 số lẻ, kiện / bao số nguyên). Tắt cho bảng tự lo định dạng riêng.</summary>
    public bool AutoNumberFormat { get; set; } = true;
    private NumFmt.Cls[] _fmtCls = Array.Empty<NumFmt.Cls>();
    private bool[] _fmtVi = Array.Empty<bool>();
    private (int, int, int, int) _fmtVer = (-1, -1, -1, -1);
    private void EnsureFmt()
    {
        var ver = (Model.Loads, Model.ColCount, Model.RowCount, Model.ReadOnly ? 1 : 0);
        if (ver == _fmtVer && _fmtCls.Length == Model.ColCount) return;
        _fmtVer = ver;
        _fmtCls = Model.Columns.Select(col => NumFmt.ClassOf(col.Header)).ToArray();
        // dữ liệu CŨ kiểu Việt (1.234,5) chỉ nhận ra ở bảng chỉ đọc (số do module / file cũ đưa vào); bảng gõ tay luôn đọc theo kiểu mới
        _fmtVi = Enumerable.Range(0, Model.ColCount).Select(c => Model.ReadOnly && GridTotals.IsViFormat(Enumerable.Range(0, Math.Min(Model.RowCount, 400)).Select(r => Model.Get(r, c)))).ToArray();
    }
    /// <summary>Chữ hiển thị của ô (Display riêng của bảng + định dạng số thống nhất).</summary>
    public string ShowText(int m, int c, string raw)
    {
        var shown = Display?.Invoke(m, c, raw) ?? raw;
        if (!AutoNumberFormat || shown.Length == 0 || c < 0 || c >= Model.ColCount) return shown;
        EnsureFmt();
        return NumFmt.Show(shown, _fmtCls[c], _fmtVi[c]);
    }
    internal NumFmt.Cls FmtClass(int c) { EnsureFmt(); return c >= 0 && c < _fmtCls.Length ? _fmtCls[c] : NumFmt.Cls.None; }

    // 1.293: lọc theo MÀU như Excel — mỗi cột giữ 1 màu nền hoặc 1 màu chữ ("" = không màu); lưu theo khóa cột
    private readonly Dictionary<string, (bool Fg, string Key)> _colorF = new();
    internal static string ColorKey(IBrush? b) => b is ISolidColorBrush sb && sb.Color.A > 0 ? $"#{sb.Color.R:X2}{sb.Color.G:X2}{sb.Color.B:X2}" : "";
    internal (bool Fg, string Key)? ColorFilterOf(int c) => c >= 0 && c < Model.ColCount && _colorF.TryGetValue(FKey(Model.Columns[c], c), out var v) ? v : null;
    public bool ColorFilterOn => _colorF.Count > 0;
    /// <summary>Đặt / bỏ (key = null) lọc màu của cột.</summary>
    public void SetColorFilter(int c, bool fg, string? key)
    {
        if (c < 0 || c >= Model.ColCount) return;
        var k = FKey(Model.Columns[c], c);
        if (key is null) _colorF.Remove(k); else _colorF[k] = (fg, key);
        ApplyFilter();
    }
    private bool RowPassColor(int r, Dictionary<int, (bool Fg, string Key)> cf)
    {
        foreach (var (c, v) in cf)
        {
            var b = v.Fg ? CellForeground?.Invoke(r, c) : CellBackground?.Invoke(r, c);
            if (ColorKey(b) != v.Key) return false;
        }
        return true;
    }
    private Dictionary<int, (bool Fg, string Key)> ColorByIndex()
    {
        var d = new Dictionary<int, (bool, string)>();
        for (var c = 0; c < Model.ColCount; c++) if (_colorF.TryGetValue(FKey(Model.Columns[c], c), out var v)) d[c] = v;
        return d;
    }

    private Dictionary<int, ColumnFilter> FilterByIndex()
    {
        var d = new Dictionary<int, ColumnFilter>();
        for (var c = 0; c < Model.ColCount; c++) if (_filters.TryGetValue(FKey(Model.Columns[c], c), out var f) && f.Active) d[c] = f;
        return d;
    }

    /// <summary>Lọc lại theo bộ lọc hiện có (gọi sau khi đổi bộ lọc hoặc nạp dữ liệu mới).</summary>
    public void ApplyFilter()
    {
        _sumDirty = true;
        var keepRow = Row; var keepAnchor = AnchorRow;
        var act = FilterByIndex();
        var cf = ColorByIndex();
        if (_hiddenRows.Count > 0 && (_hiddenLoads != Model.Loads || _hiddenRowCount != Model.RowCount)) _hiddenRows.Clear();   // 1.368: dữ liệu đổi → chỉ số dòng ẩn không còn đúng
        var hid = _hiddenRows.Count > 0;
        _filterOn = act.Count > 0 || cf.Count > 0 || hid;
        _map = act.Count == 0 ? null : GridFilter.Rows(Model.RowCount, CellText, act);
        if (cf.Count > 0) _map = (_map ?? (IEnumerable<int>)Enumerable.Range(0, Model.UsedRows())).Where(r => RowPassColor(r, cf)).ToList();
        if (hid) _map = (_map ?? (IEnumerable<int>)Enumerable.Range(0, Model.UsedRows())).Where(r => !_hiddenRows.Contains(r)).ToList();
        _inv = null;
        var sc = SortCol;
        if (sc >= 0)
        {
            _map = GridSort.Order(_map ?? (IEnumerable<int>)Enumerable.Range(0, Model.UsedRows()), r => CellText(r, sc), _sortDesc);
            if (!_filterOn) for (var r = Model.UsedRows(); r < Model.RowCount; r++) _map.Add(r);   // dòng trống cuối bảng giữ ở cuối
            _inv = new int[Model.RowCount]; Array.Fill(_inv, -1);
            for (var i = 0; i < _map.Count; i++) if (_map[i] >= 0 && _map[i] < _inv.Length) _inv[_map[i]] = i;
        }
        else if (_sortKey is not null) _sortKey = null;   // cột đã không còn
        _seenLoads = Model.Loads; _seenRows = Model.RowCount;
        VR = Math.Clamp(ToVisual(keepRow), 0, Math.Max(0, TotalRows - 1));
        VA = Math.Clamp(ToVisual(keepAnchor), 0, Math.Max(0, TotalRows - 1));
        TopRow = Math.Min(TopRow, Math.Max(0, TotalRows - 1));
        UpdateScroll(); Redraw();
        FilterChanged?.Invoke(); SelectionChanged?.Invoke();
    }

    /// <summary>Đặt bộ lọc cho cột (chữ tìm và / hoặc danh sách giá trị; null = giữ nguyên).</summary>
    public void SetFilter(int c, string? text = null, HashSet<string>? allowed = null, bool setAllowed = false)
    {
        if (c < 0 || c >= Model.ColCount) return;
        var k = FKey(Model.Columns[c], c);
        if (!_filters.TryGetValue(k, out var f)) _filters[k] = f = new ColumnFilter();
        if (text is not null) f.Text = text;
        if (setAllowed) f.Allowed = allowed;
        if (!f.Active) _filters.Remove(k);
        ApplyFilter();
    }

    public void ClearFilters()
    {
        if (_filters.Count == 0 && _colorF.Count == 0 && !_filterOn) return;
        _filters.Clear(); _colorF.Clear(); HideFilterEditor(false);
        if (Model is not null) ApplyFilter();
    }

    private void OnModelChanged()
    {
        _sumDirty = true; if (_selBadge.IsVisible) UpdateSelSum();
        if (!_grown && Model.ColCount > 0) { _grown = true; AutoGrowColumns(); }
        else if (Model.Loads != _seenLoads) AutoGrowColumns();
        else ScheduleGrow();
        // Nạp dữ liệu mới / đổi số dòng → lọc lại (giữ bộ lọc của cột còn tồn tại); sửa ô thì giữ nguyên các dòng đang hiện như Excel.
        if (Model.Loads != _seenLoads || Model.RowCount != _seenRows)
        {
            if (_colorF.Count > 0)
            {
                var ck = Model.Columns.Select(FKey).ToHashSet();
                foreach (var k in _colorF.Keys.Where(k => !ck.Contains(k)).ToList()) _colorF.Remove(k);
            }
            if (_filters.Count > 0)
            {
                var keys = Model.Columns.Select(FKey).ToHashSet();
                foreach (var k in _filters.Keys.Where(k => !keys.Contains(k)).ToList()) _filters.Remove(k);
            }
            // C (1.300): nhớ số cũ TRƯỚC khi cập nhật — trước đây gán _seenRows trước rồi mới so nên nhánh dưới không bao giờ chạy
            // (đang sắp xếp mà gõ thêm dòng cuối → cả bảng sắp xếp lại, dòng vừa gõ nhảy chỗ).
            var prevLoads = _seenLoads; var prevRows = _seenRows;
            _seenLoads = Model.Loads; _seenRows = Model.RowCount;
            if (_sortKey is not null && _filters.Count == 0 && _colorF.Count == 0 && Model.Loads == prevLoads && _map is not null && Model.RowCount > prevRows)
            {   // đang sắp xếp, chỉ thêm dòng mới (gõ tiếp cuối bảng): giữ nguyên thứ tự đang hiện, dòng mới nằm cuối — như Excel
                for (var r = prevRows; r < Model.RowCount; r++) _map.Add(r);
                _inv = new int[Model.RowCount]; Array.Fill(_inv, -1);
                for (var i = 0; i < _map.Count; i++) if (_map[i] >= 0 && _map[i] < _inv.Length) _inv[_map[i]] = i;
                _seenRows = Model.RowCount; UpdateScroll(); Redraw(); return;
            }
            if (_filters.Count > 0 || _colorF.Count > 0 || _map is not null || _sortKey is not null) { ApplyFilter(); return; }
        }
        UpdateScroll(); Redraw();
    }

    internal void ShowFilterEditor(int c)
    {
        if (!ShowFilterRow || c < 0 || c >= Model.ColCount) return;
        if (_editing) Commit(0, 0);
        _fCol = c;
        _fEditor.Text = FilterOf(c)?.Text ?? "";
        _fEditor.IsVisible = true;
        PlaceFilterEditor();
        _fEditor.Focus();
        _fEditor.CaretIndex = _fEditor.Text?.Length ?? 0;
    }

    private void PlaceFilterEditor()
    {
        if (_fCol < 0 || _fCol >= Model.ColCount) { _fEditor.IsVisible = false; return; }
        var w = Model.Columns[_fCol].Width;
        Canvas.SetLeft(_fEditor, ColX(_fCol) - 1); Canvas.SetTop(_fEditor, HeadH - 1);
        // 1.391: chừa nút lọc ▾ ở mép phải khi đang gõ (ô gõ không che nút)
        _fEditor.Width = Filterable && w >= 46 ? Math.Max(w - SurfaceDropW + 1, 40) : Math.Max(w + 2, 90); _fEditor.Height = FilterH + 1;
    }

    private bool _detaching;
    private void HideFilterEditor(bool focusGrid)
    {
        CloseFilterHints();
        if (!_fEditor.IsVisible) { _fCol = -1; return; }
        _fTimer.Stop();
        if (_fCol >= 0 && _fCol < Model.ColCount && (FilterOf(_fCol)?.Text ?? "") != (_fEditor.Text ?? "")) SetFilter(_fCol, _fEditor.Text ?? "");
        _fEditor.IsVisible = false; _fCol = -1;
        if (focusGrid) _surface.Focus();
        Redraw();
    }

    // ------------------------------------------------------------------ 1.391: gợi ý giá trị khi gõ ô tìm của cột (vd gõ mã hàng → các mã tương tự)
    private const double SurfaceDropW = 18;
    /// <summary>Gợi ý giá trị tương tự khi gõ ô tìm của cột (mặc định bật).</summary>
    public bool FilterHints { get; set; } = true;
    /// <summary>1.501: cột vị trí (Vị trí, Vị trí mới…) không hiện gợi ý — bảng đã lọc ngay khi gõ, danh sách chỉ che mất dòng (người dùng yêu cầu 27/12/2026).</summary>
    private bool HintCol(int c) => !Model.Columns[c].Header.Contains("vị trí", StringComparison.OrdinalIgnoreCase);
    private readonly Popup _fHint = new() { Placement = PlacementMode.BottomEdgeAlignedLeft, IsLightDismissEnabled = false };
    private readonly StackPanel _fHintList = new() { Spacing = 1 };
    private List<GridFilter.ValueHint> _fHints = new();
    private int _fHintSel = -1;

    private void UpdateFilterHints()
    {
        if (!FilterHints || !_fEditor.IsVisible || _fCol < 0 || _fCol >= Model.ColCount || !HintCol(_fCol)) { CloseFilterHints(); return; }
        var c = _fCol; var q = _fEditor.Text ?? "";
        List<GridFilter.ValueHint> hints;
        try
        {
            var others = FilterByIndex(); others.Remove(c);
            var rows = GridFilter.Rows(Model.RowCount, CellText, others);   // chỉ giá trị còn lại sau bộ lọc các cột khác
            hints = GridFilter.SuggestValues(rows.Take(30000).Select(r => CellText(r, c)), q);
        }
        catch { hints = new(); }
        // gợi ý duy nhất trùng hẳn chữ đang gõ thì thôi không hiện
        if (hints.Count == 1 && string.Equals(hints[0].Value, q.Trim(), StringComparison.OrdinalIgnoreCase)) hints.Clear();
        _fHints = hints; _fHintSel = -1;
        if (_fHints.Count == 0) { CloseFilterHints(); return; }
        PaintFilterHints();
        _fHint.PlacementTarget = _fEditor;
        _fHint.IsOpen = true;
    }
    private void PaintFilterHints()
    {
        _fHintList.Children.Clear();
        for (var i = 0; i < _fHints.Count; i++)
        {
            var it = _fHints[i]; var idx = i;
            var cnt = new TextBlock { Text = $"{it.Count:N0} dòng", FontSize = 11.5, Foreground = AppTheme.Brush("#5D6B78"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var val = new TextBlock { Text = it.Value, FontWeight = FontWeight.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var dp = new DockPanel();
            DockPanel.SetDock(cnt, Dock.Right); dp.Children.Add(cnt);
            dp.Children.Add(val);
            var row = new Border
            {
                Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(4), Cursor = new Cursor(StandardCursorType.Hand),
                Background = i == _fHintSel ? AppTheme.Brush("#E6F0FC") : Brushes.Transparent, Child = dp,
            };
            row.PointerPressed += (_, e) => { e.Handled = true; PickFilterHint(idx); };
            _fHintList.Children.Add(row);
        }
        _fHintList.Children.Add(new TextBlock { Text = "↑ ↓ chọn · Enter lọc theo mã này · Esc bỏ qua", FontSize = 11, Foreground = AppTheme.Brush("#7A8797"), Margin = new Thickness(8, 3, 8, 2) });
    }
    private void CloseFilterHints() { if (_fHint.IsOpen) _fHint.IsOpen = false; _fHints.Clear(); _fHintSel = -1; }
    /// <summary>Chọn 1 gợi ý: lọc cột theo ĐÚNG giá trị đó (ô tìm ghi «=giá trị», không lẫn mã dài hơn có chứa nó) rồi về bảng.</summary>
    private void PickFilterHint(int i)
    {
        if (i < 0 || i >= _fHints.Count || _fCol < 0) return;
        var v = _fHints[i].Value;
        CloseFilterHints();
        _fEditor.Text = "=" + v;
        CloseFilterHints();   // TextChanged vừa dựng lại gợi ý
        HideFilterEditor(true);
    }
    internal IReadOnlyList<GridFilter.ValueHint> FilterHintsForTest => _fHints;
    internal void TypeFilterForTest(int c, string text) { ShowFilterEditor(c); _fEditor.Text = text; }

    /// <summary>Mở danh sách lọc phân tầng của cột (nút ▾ ở tiêu đề, hoặc Alt+↓).</summary>
    internal void OpenFilterMenu(int c)
    {
        if (!_filterable || c < 0 || c >= Model.ColCount) return;
        if (_editing) Commit(0, 0);
        HideFilterEditor(false);
        var col = Model.Columns[c];
        var others = FilterByIndex(); others.Remove(c);
        var rows = GridFilter.Rows(Model.RowCount, CellText, others);   // phân tầng: chỉ giá trị còn lại sau các cột khác
        var tree = GridFilter.BuildTree(rows.Select(r => CellText(r, c)), col.Type == "date");
        var cur = FilterOf(c);
        // 1.293: các màu có trong cột (theo các dòng còn lại sau lọc cột khác) để lọc theo màu như Excel
        var bgs = new Dictionary<string, int>(); var fgs = new Dictionary<string, int>();
        var seen = 0;
        foreach (var r in rows)
        {
            if (++seen > 30000) break;
            var kb = ColorKey(CellBackground?.Invoke(r, c)); bgs[kb] = bgs.GetValueOrDefault(kb) + 1;
            var kf = ColorKey(CellForeground?.Invoke(r, c)); fgs[kf] = fgs.GetValueOrDefault(kf) + 1;
        }
        var colorNow = ColorFilterOf(c);
        // mở ngay dưới tiêu đề cột đó
        var fl = new Flyout
        {
            Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft,
            PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight,
            HorizontalOffset = Math.Max(0, ColX(c)), VerticalOffset = ShowFilterRow ? TopH : HeadH,   // 1.271: nút lọc nằm ở dòng tìm kiếm → mở ngay dưới dòng đó
        };
        fl.Content = FilterMenu.Build(col.Header, tree, cur?.Allowed, (allowed, set) => { fl.Hide(); if (set) SetFilter(c, null, allowed, true); },
            () => { fl.Hide(); SetFilter(c, "", null, true); }, () => fl.Hide(),
            Sortable ? d => { fl.Hide(); SetSort(c, d); } : null, SortCol == c ? _sortDesc : null,
            (bgs.Count > 1 || colorNow is { Fg: false }) && CellBackground is not null ? bgs : null,
            (fgs.Count > 1 || colorNow is { Fg: true }) && CellForeground is not null ? fgs : null,
            colorNow, (fg, key) => { fl.Hide(); SetColorFilter(c, fg, key); });
        fl.ShowAt(_surface);
    }

    public SheetGrid() : this(new GridModel()) { }

    public SheetGrid(GridModel model)
    {
        Model = model;
        _surface = new GridSurface(this) { Focusable = true, ClipToBounds = true };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        var host = new Panel { ClipToBounds = true };
        host.Children.Add(_surface);
        host.Children.Add(_overlay);
        host.Children.Add(_selBadge);
        _overlay.Children.Add(_editor);
        _overlay.Children.Add(_fEditor);
        g.Children.Add(host);
        Grid.SetColumn(_vbar, 1); g.Children.Add(_vbar);
        _totals = new TotalsBar(this) { IsVisible = false };
        Grid.SetRow(_totals, 1); g.Children.Add(_totals);
        Grid.SetRow(_hbar, 2); g.Children.Add(_hbar);
        Content = new Border { BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1), Background = AppTheme.Card, Child = g };
        _vbar.Scroll += (_, _) => { TopRow = (int)Math.Round(_vbar.Value); Redraw(); };
        _hbar.Scroll += (_, _) => { OffsetX = _hbar.Value; Redraw(); };
        _vbar.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { TopRow = (int)Math.Round(_vbar.Value); Redraw(); } };
        _hbar.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { OffsetX = _hbar.Value; Redraw(); } };
        _surface.SizeChanged += (_, _) => UpdateScroll();
        // nghe Model chỉ khi đang hiện: lưới trong cửa sổ lớn (OpenLarge) đóng rồi thì thôi nghe, không giữ lại bộ nhớ.
        // Gắn lại vào màn hình → đồng bộ những gì Model đổi trong lúc ẩn.
        AttachedToVisualTree += (_, _) => { _detaching = false; Model.Changed -= OnModelChanged; Model.Changed += OnModelChanged; OnModelChanged(); };
        DetachedFromVisualTree += (_, _) => { _detaching = true; Model.Changed -= OnModelChanged; };
        _seenLoads = Model.Loads; _seenRows = Model.RowCount;
        _editor.KeyDown += OnEditorKey;
        _sug.Child = new Border { Background = AppTheme.Card, BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(3), Child = _sugList, MinWidth = 380, MaxWidth = 620 };
        _overlay.Children.Add(_sug);
        _editor.TextChanged += (_, _) => UpdateSuggest();
        _fTimer.Tick += (_, _) => { _fTimer.Stop(); if (_fCol >= 0) SetFilter(_fCol, _fEditor.Text ?? ""); };
        _fEditor.TextChanged += (_, _) => { if (_fEditor.IsVisible) { _fTimer.Stop(); _fTimer.Start(); UpdateFilterHints(); } };
        _fHint.Child = new Border { Background = AppTheme.Card, BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(3), Child = _fHintList, MinWidth = 220, MaxWidth = 460 };
        _overlay.Children.Add(_fHint);
        // 1.417: ô lọc mất focus VÌ bảng đang bị gỡ khỏi cây (đổi trang / Làm mới) → áp lọc ở lượt sau, không làm các khung khác
        // dựng control giữa lúc cây đang gỡ (loi.log 1.408 «Visual is atached to visual tree but root could not be found»)
        _fEditor.LostFocus += (_, _) => { if (_detaching) Avalonia.Threading.Dispatcher.UIThread.Post(() => HideFilterEditor(false)); else HideFilterEditor(false); };
        _fEditor.KeyDown += (_, e) =>
        {
            if (_fHint.IsOpen && _fHints.Count > 0)
            {   // 1.391: ↑ ↓ chọn gợi ý, Enter lọc theo gợi ý, Esc đóng gợi ý
                switch (e.Key)
                {
                    case Key.Down: _fHintSel = Math.Min(_fHints.Count - 1, _fHintSel + 1); PaintFilterHints(); e.Handled = true; return;
                    case Key.Up: _fHintSel = Math.Max(-1, _fHintSel - 1); PaintFilterHints(); e.Handled = true; return;
                    case Key.Enter or Key.Tab when _fHintSel >= 0: PickFilterHint(_fHintSel); e.Handled = true; return;
                    case Key.Escape: CloseFilterHints(); e.Handled = true; return;
                }
            }
            if (e.Key == Key.Escape) { _fEditor.Text = ""; HideFilterEditor(true); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Down) { HideFilterEditor(true); e.Handled = true; }
            else if (e.Key == Key.Tab) { var n = _fCol + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); HideFilterEditor(false); if (n >= 0 && n < Model.ColCount) ShowFilterEditor(n); else _surface.Focus(); e.Handled = true; }
        };
        _editor.LostFocus += (_, _) => { if (_editing) Commit(0, 0); };
        BuildContextMenu();
        BuildSelBadge();
    }

    public new void Focus() => _surface.Focus();

    // ------------------------------------------------------------------ cửa sổ lớn (1.52)
    /// <summary>Tiêu đề cửa sổ lớn (mặc định: tên trang đang mở).</summary>
    public string? LargeTitle { get; set; }
    /// <summary>Có nút ⤢ ở góc trên trái để mở bảng ra cửa sổ lớn (mặc định bật; lưới trong chính cửa sổ lớn thì tắt).</summary>
    public bool CanEnlarge { get; set; } = true;
    /// <summary>1.275: giữ chuột ở SỐ DÒNG rồi kéo lên / xuống = đổi chỗ dòng (dùng ở bảng sửa cột của mẫu). Chỉ chạy khi chưa sắp xếp / lọc.</summary>
    public bool AllowRowMove { get; set; }
    /// <summary>1.448: bảng chỉ xem vẫn cho kéo số dòng — việc đổi chỗ giao cho hàm này (vd lưu thứ tự trang), không sửa GridModel.</summary>
    public Func<int, int, bool>? RowMoveHandler { get; set; }
    internal bool CanMoveRows => (RowMoveHandler is not null || AllowRowMove && !Model.ReadOnly) && !IsFiltered && (_map is null || _map.Select((m, i) => m == i).All(x => x));
    /// <summary>Đưa dòng đang hiện <paramref name="vFrom"/> tới vị trí <paramref name="vTo"/> rồi chọn lại dòng đó.</summary>
    public bool MoveRowTo(int vFrom, int vTo)
    {
        if (!CanMoveRows || vFrom < 0 || vTo < 0 || vFrom >= Model.RowCount || vTo >= Model.RowCount) return false;
        var ok = RowMoveHandler is { } h ? vFrom != vTo && h(vFrom, vTo) : Model.MoveRow(vFrom, vTo);
        SelectV(vTo, Col);
        return ok;
    }
    /// <summary>Cửa sổ lớn mở gần nhất (công cụ chụp màn hình dùng).</summary>
    internal static Window? LastLarge;

    /// <summary>
    /// Mở bảng ra cửa sổ lớn (≈ 92 % màn hình): cùng dữ liệu (cùng GridModel — sửa ở đâu cũng cập nhật cả hai), cùng định dạng,
    /// ô tích, bộ lọc riêng. Dùng cho bảng con / bảng trong khung hẹp chỉ thấy vài dòng.
    /// </summary>
    public async Task OpenLarge()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (_editing) Commit(0, 0);
        var g = new SheetGrid(Model)
        {
            SpareRows = SpareRows, EmptyText = EmptyText, Display = Display, AutoNumberFormat = AutoNumberFormat, CellBackground = CellBackground, CellForeground = CellForeground, CanEnlarge = false,
            CheckFill = CheckFill, Filterable = Filterable, Suggest = Suggest, TotalsRowFilter = TotalsRowFilter, TotalsKeepRow = TotalsKeepRow, RowLocked = RowLocked, RowBold = RowBold, CellStyle = CellStyle,
        };
        g.SuggestionPicked += (r, c, it) => SuggestionPicked?.Invoke(r, c, it);
        g.SwitchCol = SwitchCol; g.SwitchClicked = SwitchClicked;
        g.CheckCol = CheckCol; g.RowChecks = RowChecks; g._ticks = _ticks; g._tickVer = _tickVer;   // cửa sổ lớn dùng chung dòng đã tích
        g.ChecksChanged += () => { _sumDirty = true; Redraw(); ChecksChanged?.Invoke(); };
        foreach (var (k, v) in _colorF) g._colorF[k] = v;
        foreach (var (k, f) in _filters) g._filters[k] = new ColumnFilter { Text = f.Text, Allowed = f.Allowed is null ? null : new HashSet<string>(f.Allowed) };
        var title = LargeTitle ?? owner.Title ?? "Bảng";
        var close = new Button { Content = "Đóng", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var info = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
        void Info() => info.Text = g.IsFiltered ? $"Đang hiện {g.VCount:N0} / {Model.RowCount:N0} dòng" : $"{Model.RowCount:N0} dòng";
        g.FilterChanged += Info; Info();
        var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(close, Dock.Right); bar.Children.Add(close); bar.Children.Add(info);
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar); root.Children.Add(g);
        var scr = owner.Screens.ScreenFromWindow(owner)?.WorkingArea;
        var sc = owner.RenderScaling <= 0 ? 1 : owner.RenderScaling;
        var w = new Window
        {
            Title = title, Width = Math.Max(800, (scr?.Width ?? 1400) / sc * 0.92), Height = Math.Max(500, (scr?.Height ?? 860) / sc * 0.88),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = AppTheme.Card, MinWidth = 600, MinHeight = 360,
            Content = new Border { Padding = new Thickness(14, 12), Child = root },
        };
        close.Click += (_, _) => w.Close();
        LastLarge = w;
        var (row, col) = (Row, Col);
        w.Opened += (_, _) => { g.ApplyFilter(); g.Select(row, col); g.Focus(); };
        await w.ShowDialog(owner);
        Redraw();
    }

    internal void Redraw() { _totals.Update(); UpdateMinHeight(); _surface.InvalidateVisual(); if (_editing) PlaceEditor(); if (_fEditor.IsVisible) PlaceFilterEditor(); }

    /// <summary>Gọi sau khi đổi cột / nạp dữ liệu.</summary>
    private int _refreshLoads = -1;
    public void Refresh()
    {
        // 1.297: chỉ kẹp con trỏ vào giới hạn — KHÔNG thu vùng chọn về 1 ô (kiểm tra nền chạy ~0,3 s sau khi gõ / xóa gọi Refresh,
        // trước đây vùng bôi đen vừa xóa bị nhảy mất → bảng "giật")
        var maxR = Math.Max(0, TotalRows - 1); var maxC = Math.Max(0, Model.ColCount - 1);
        VR = Math.Clamp(VR, 0, maxR); Col = Math.Clamp(Col, 0, maxC);
        if (Model.Loads != _refreshLoads) { VA = VR; AnchorCol = Col; _refreshLoads = Model.Loads; }   // nạp dữ liệu mới → thu về 1 ô như cũ
        else { VA = Math.Clamp(VA, 0, maxR); AnchorCol = Math.Clamp(AnchorCol, 0, maxC); }
        UpdateScroll(); Redraw();
    }

    /// <summary>1.85: mỗi bảng luôn thấy tối thiểu ngần này dòng (bảng chỉ đọc ít dòng hơn thì đủ số dòng của nó, ít nhất 3; bảng sửa được luôn đủ 8, phần dưới là dòng trống để gõ) — không đủ chỗ thì
    /// trang cuộn dọc (<see cref="FillScroll"/> ở MainWindow) thay vì ép bảng còn 2–3 dòng. 0 = không đặt.</summary>
    public int MinRows { get => _minRows; set { _minRows = Math.Max(0, value); UpdateMinHeight(); } }
    private int _minRows = 8;
    /// <summary>Số dòng tối thiểu thật sự áp cho bảng này (xem <see cref="MinRows"/>).</summary>
    internal int MinRowsEffective => _minRows <= 0 ? 0 : Model.ReadOnly ? Math.Min(_minRows, Math.Max(3, TotalRows)) : _minRows;
    /// <summary>Chiều cao tối thiểu để thấy <paramref name="rows"/> dòng: tiêu đề + dòng tìm kiếm (từ 6 dòng) + dòng Tổng + thanh cuộn ngang + viền.</summary>
    internal double MinHeightFor(int rows)
    {
        if (rows <= 0) return 0;
        var h = HeadH + RH * rows + 2;
        if (_filterable && rows >= 6) h += FilterH;
        if (_totals.IsVisible && !double.IsNaN(_totals.Height)) h += _totals.Height;
        if (_hbar.IsVisible) h += Math.Max(12, _hbar.DesiredSize.Height);
        return Math.Ceiling(h);
    }
    private void UpdateMinHeight()
    {
        var h = MinHeightFor(MinRowsEffective);
        if (Math.Abs(MinHeight - h) > 0.5) MinHeight = h;
    }

    internal int TotalRows => VCount + (Model.ReadOnly || _filterOn ? 0 : SpareRows);
    internal double TotalWidth => Model.Columns.Sum(c => c.Width);
    internal int VisibleRows => Math.Max(1, (int)((_surface.Bounds.Height - TopH) / RH));

    private void UpdateScroll()
    {
        var vis = VisibleRows;
        _vbar.Maximum = Math.Max(0, TotalRows - vis + 1);
        _vbar.ViewportSize = vis;
        _vbar.LargeChange = Math.Max(1, vis - 1);
        TopRow = Math.Clamp(TopRow, 0, (int)_vbar.Maximum);
        _vbar.Value = TopRow;
        var viewW = Math.Max(0, _surface.Bounds.Width - RowHeadW);
        ApplyFill(viewW);
        _hbar.Maximum = (FillLast > 0 || FillSpread) && TotalWidth <= viewW ? 0 : Math.Max(0, TotalWidth - viewW + 20);
        _hbar.ViewportSize = viewW;
        _hbar.LargeChange = Math.Max(40, viewW - 40);
        OffsetX = Math.Clamp(OffsetX, 0, _hbar.Maximum);
        _hbar.Value = OffsetX;
        _hbar.IsVisible = _hbar.Maximum > 0;
        UpdateMinHeight();
    }

    internal double ColX(int c)
    {
        double x = RowHeadW - OffsetX;
        for (var i = 0; i < c && i < Model.ColCount; i++) x += Model.Columns[i].Width;
        return x;
    }

    internal (int r, int c) HitCell(Point p)
    {
        var r = p.Y < TopH ? -1 : TopRow + (int)((p.Y - TopH) / RH);
        var c = -1;
        if (p.X >= RowHeadW)
        {
            double x = RowHeadW - OffsetX;
            for (var i = 0; i < Model.ColCount; i++) { x += Model.Columns[i].Width; if (p.X < x) { c = i; break; } }
            if (c < 0) c = Model.ColCount - 1;
        }
        return (Math.Min(r, TotalRows - 1), c);
    }

    // ------------------------------------------------------------------ chọn ô

    /// <summary>Chọn ô theo dòng DỮ LIỆU (dòng bị bộ lọc ẩn → chọn dòng đang hiện gần nhất).</summary>
    public void Select(int r, int c, bool extend = false) => SelectV(ToVisual(r), c, extend);

    /// <summary>1.465: chuyển sang dòng trên / dưới theo thứ tự ĐANG THẤY (đúng cả khi bảng sắp xếp / lọc).</summary>
    public void Step(int d) { if (CanStep(d)) SelectV(VR + d, Col); }
    public bool CanStep(int d) => VR + d >= 0 && VR + d < VCount;
    /// <summary>1.465: nhấn đúp đúng vào một ô dữ liệu (không phải tiêu đề, dòng tìm kiếm, số dòng / ô tích, thanh cuộn, dòng Tổng).</summary>
    internal bool IsDataCell(TappedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, _surface)) return false;
        var p = e.GetPosition(_surface);
        if (p.Y < TopH || p.X < RowHeadW || p.X >= ColX(Model.ColCount)) return false;
        var r = HitCell(p).r;
        return r >= 0 && r < VCount && TopRow + (int)((p.Y - TopH) / RH) < VCount;
    }
    internal bool IsSwitchCell(TappedEventArgs e) => SwitchCol >= 0 && ReferenceEquals(e.Source, _surface) && HitCell(e.GetPosition(_surface)).c == SwitchCol;
    /// <summary>1.465: &gt; 0 = cột cuối đang hiện tự co giãn cho vừa hết bề ngang bảng (tối thiểu ngần này), không tự giãn theo chữ dài
    /// → không thừa khoảng trắng, không cuộn ngang khi đủ chỗ. Cột người dùng tự kéo thì giữ nguyên.</summary>
    public double FillLast { get; set; }
    private int FillCol()
    {
        if (FillLast <= 0) return -1;
        for (var c = Model.ColCount - 1; c >= 0; c--) if (Model.Columns[c].Width >= 4) return _manualCols.Contains(FKey(Model.Columns[c], c)) ? -1 : c;
        return -1;
    }
    /// <summary>1.471: true = chỗ trống bên phải chia đều cho MỌI cột theo tỷ lệ bề rộng (bảng luôn vừa hết bề ngang khung; thiếu chỗ thì cuộn ngang như thường).
    /// Người dùng tự kéo một cột → giữ nguyên mọi bề rộng, không chia lại nữa.</summary>
    public bool FillSpread { get; set; }
    private readonly Dictionary<string, (double Base, double Filled)> _spread = new();
    /// <summary>Bề rộng gốc (chưa cộng phần chia thêm); cột vừa bị đổi bề rộng nơi khác thì bề rộng hiện tại là gốc mới.</summary>
    private double BaseWidth(int c)
    {
        var w = Model.Columns[c].Width;
        return _spread.TryGetValue(FKey(Model.Columns[c], c), out var f) && f.Filled == w ? f.Base : w;
    }
    private void ApplySpread(double viewW)
    {
        if (_manualCols.Count > 0 || viewW <= 0) return;
        var cols = Enumerable.Range(0, Model.ColCount).Where(c => Model.Columns[c].Width >= 4).Select(c => (c, w: BaseWidth(c))).ToList();
        if (cols.Count == 0) return;
        var sum = cols.Sum(x => x.w); var extra = Math.Max(0, Math.Floor(viewW - sum)); var left = extra;
        for (var i = 0; i < cols.Count; i++)
        {
            var (c, w) = cols[i];
            var add = i == cols.Count - 1 ? left : Math.Floor(extra * w / sum);
            left -= add;
            Model.Columns[c].Width = w + add; _spread[FKey(Model.Columns[c], c)] = (w, w + add);
        }
    }
    private void ApplyFill(double viewW)
    {
        if (FillSpread) { ApplySpread(viewW); return; }
        var c = FillCol(); if (c < 0 || viewW <= 0) return;
        Model.Columns[c].Width = Math.Max(FillLast, Math.Floor(viewW - (TotalWidth - Model.Columns[c].Width)));
    }

    internal void SelectV(int r, int c, bool extend = false)
    {
        r = Math.Clamp(r, 0, Math.Max(0, TotalRows - 1));
        var lastC = Model.ColCount - 1;
        while (lastC > 0 && Model.Columns[lastC].Width < 4) lastC--;      // không dừng ở cột ẩn cuối bảng (mã dòng, màu ô…)
        c = Math.Clamp(c, 0, Math.Max(0, lastC));
        if (!KeepExtra) Extra.Clear();
        VR = r; Col = c;
        if (!extend) { VA = r; AnchorCol = c; }
        ScrollIntoView(r, c);
        Redraw();
        SelectionChanged?.Invoke();
    }

    public void SelectRange(CellRange range) => SelectRangeV(new CellRange(ToVisual(range.R1), range.C1, ToVisual(range.R2), range.C2));

    internal void SelectRangeV(CellRange range)
    {
        if (!KeepExtra) Extra.Clear();
        VA = range.R1; AnchorCol = range.C1; VR = range.R2; Col = range.C2;
        Redraw(); SelectionChanged?.Invoke();
    }

    private void ScrollIntoView(int r, int c)
    {
        var vis = VisibleRows;
        if (_surface.Bounds.Height < TopH + RH) vis = int.MaxValue / 2; // chưa có kích thước
        if (r < TopRow) TopRow = r;
        else if (r >= TopRow + vis) TopRow = r - vis + 1;
        var x = ColX(c) + OffsetX - RowHeadW;
        var w = c < Model.ColCount ? Model.Columns[c].Width : 0;
        var viewW = _surface.Bounds.Width - RowHeadW;
        if (viewW > 40)
        {
            if (x < OffsetX) OffsetX = x;
            else if (x + w > OffsetX + viewW) OffsetX = Math.Min(x, x + w - viewW);
        }
        UpdateScroll();
    }

    // ------------------------------------------------------------------ phím

    internal async void OnKey(KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            case Key.Down when e.KeyModifiers.HasFlag(KeyModifiers.Alt): OpenFilterMenu(Col); break;
            case Key.Up: Move(ctrl ? Edge(-1, 0) : (VR - 1, Col), shift); break;
            case Key.Down: Move(ctrl ? Edge(1, 0) : (VR + 1, Col), shift); break;
            case Key.Left: Move(ctrl ? Edge(0, -1) : (VR, Col - 1), shift); break;
            case Key.Right: Move(ctrl ? Edge(0, 1) : (VR, Col + 1), shift); break;
            case Key.PageDown: Move((VR + VisibleRows - 1, Col), shift); break;
            case Key.PageUp: Move((VR - VisibleRows + 1, Col), shift); break;
            case Key.Home: Move(ctrl ? (0, 0) : (VR, 0), shift); break;
            case Key.End: Move(ctrl ? (Math.Max(0, (_map is null ? Model.UsedRows() : VCount) - 1), Model.ColCount - 1) : (VR, Model.ColCount - 1), shift); break;
            case Key.Tab: Move((VR, Col + (shift ? -1 : 1)), false); break;
            case Key.Enter: Move((VR + (shift ? -1 : 1), Col), false); break;
            case Key.F2: BeginEdit(null); break;
            case Key.F11 when CanEnlarge: _ = OpenLarge(); break;
            case Key.Space when ctrl && !shift: { var v = VSel; Extra.Clear(); SelectRangeV(new CellRange(0, v.C1, Math.Max(0, VCount - 1), v.C2)); } break;                       // 1.285: Ctrl + Space = chọn cả cột
            case Key.Space when shift && !ctrl: { var v = VSel; Extra.Clear(); SelectRangeV(new CellRange(v.R1, 0, v.R2, Math.Max(0, Model.ColCount - 1))); } break;      // 1.285: Shift + Space = chọn cả dòng
            case Key.OemSemicolon when ctrl: PutNow(shift); break;                                                                                                       // 1.285: Ctrl + ; = ngày hôm nay, Ctrl + Shift + ; = giờ hiện tại
            case Key.OemMinus or Key.Subtract when ctrl: if (!Model.ReadOnly) DeleteSelectedRows(); break;                                                               // 1.285: Ctrl + "-" = xóa dòng
            case Key.F when ctrl: OpenFind(false); break;                                                                                                                // 1.285: Ctrl + F tìm
            case Key.H when ctrl: OpenFind(true); break;                                                                                                                 // 1.285: Ctrl + H tìm và thay thế
            case Key.V when ctrl && shift: await PasteAsync(); break;                                                                                                    // 1.285: Ctrl + Shift + V = dán chỉ giá trị
            case Key.Space when SpaceTicks && !ctrl: ToggleRows(SelModelRows().Where(m => m < Model.RowCount).ToList()); break;
            case Key.Delete when e.KeyModifiers.HasFlag(KeyModifiers.Alt): if (!Model.ReadOnly) DeleteSelectedRows(); break;   // 1.247: Alt + Delete = xóa dòng đang chọn
            case Key.OemPlus or Key.Add when e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !ctrl: InsertAt(true); break;                                                   // 1.367: Alt + "+" (cả phím + bàn số) = chèn dòng phía dưới
            case Key.Delete: ClearSelection(); break;
            case Key.Back: BeginEdit(""); break;
            case Key.A when ctrl: Extra.Clear(); VA = 0; AnchorCol = 0; VR = Math.Max(0, VCount - 1); Col = Model.ColCount - 1; Redraw(); SelectionChanged?.Invoke(); break;
            case Key.C when ctrl: await CopyAsync(); break;
            case Key.X when ctrl: await CopyAsync(); ClearSelection(); break;
            case Key.V when ctrl: await PasteAsync(); break;
            case Key.Z when ctrl: Model.Undo(); break;
            case Key.Y when ctrl: Model.Redo(); break;
            case Key.D when ctrl: FillDownSelection(); break;
            case Key.R when ctrl: FillRightSelection(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Move((int r, int c) to, bool extend) => SelectV(to.r, to.c, extend);

    /// <summary>Các dòng dữ liệu (đang hiện) trong vùng chọn.</summary>
    private IEnumerable<int> SelModelRows()
    {
        if (Extra.Count == 0) { var s = VSel; for (var v = s.R1; v <= s.R2; v++) yield return ToModel(v); yield break; }
        var seen = new HashSet<int>();
        foreach (var s in AllSel().OrderBy(x => x.R1)) for (var v = s.R1; v <= s.R2; v++) { var m = ToModel(v); if (seen.Add(m)) yield return m; }
    }

    private void ClearSelection()
    {
        if (Extra.Count > 0)
        {   // 1.272: nhiều vùng rời nhau — xóa nội dung từng vùng
            var all = AllSel().SelectMany(r => Enumerable.Range(r.R1, r.Rows).Select(ToModel).Where(m => m >= 0 && m < Model.RowCount).SelectMany(m => Enumerable.Range(r.C1, r.Cols).Select(c => (m, c)))).Distinct().ToList();
            var free = all.Where(x => SoftLock?.Invoke(x.m, x.c) != true).Select(x => (x.m, x.c, "")).ToList();
            if (free.Count < all.Count) SoftLockHit?.Invoke();
            if (free.Count > 0) Model.SetCells(free);
            ReportHardLock();
            return;
        }
        var s = VSel;
        if (SoftLock is { } lk)
        {   // 1.116: ô tự điền đang khóa tạm không bị Delete xóa nhầm (dòng hết phần nhập tay thì ô tự điền tự trống)
            var cells = SelModelRows().Where(m => m < Model.RowCount).SelectMany(m => Enumerable.Range(s.C1, s.Cols).Select(c => (m, c))).ToList();
            var free = cells.Where(x => !lk(x.m, x.c)).Select(x => (x.m, x.c, "")).ToList();
            if (free.Count < cells.Count) SoftLockHit?.Invoke();
            if (free.Count > 0) Model.SetCells(free);
            return;
        }
        if (_map is null) Model.Clear(Selection);
        else Model.SetCells(SelModelRows().Where(m => m < Model.RowCount).SelectMany(m => Enumerable.Range(s.C1, s.Cols).Select(c => (m, c, ""))));
        ReportHardLock();
    }

    /// <summary>
    /// 1.116: ô "khóa tạm" (dòng dữ liệu, cột) — vd ô đã tự điền ở Nhập liệu: gõ / F2 / Backspace / Delete không sửa được, chỉ NHẤN ĐÚP mới sửa
    /// (tránh gõ nhầm đè). Dán / điền xuống vẫn ghi được.
    /// </summary>
    public Func<int, int, bool>? SoftLock { get; set; }
    /// <summary>Người dùng vừa chạm vào ô khóa tạm (để màn hình báo "nhấn đúp để sửa").</summary>
    public event Action? SoftLockHit;
    private bool Locked(int c) => SoftLock is { } lk && Row < Model.RowCount && c >= 0 && c < Model.ColCount && lk(Row, c);

    /// <summary>Ctrl+D như Excel: chép ô trên cùng của vùng chọn xuống các ô còn lại (chọn 1 ô → lấy ô ngay trên).
    /// 1.422: vùng 1 dòng nhiều cột → chép CẢ DÒNG NGAY TRÊN xuống mọi cột đang chọn (như Excel; trước đây 1.88 chép ô đầu sang phải — nay đó là Ctrl+R).
    /// Chỉ khi vùng ở dòng đầu bảng (không có dòng trên) mới chép ô đầu sang phải.</summary>
    private void FillDownSelection()
    {
        if (Model.ReadOnly) return;
        if (Extra.Count > 0 && FillFromFirstRange()) return;   // 1.284: chọn nhiều vùng rời nhau (Ctrl + bấm) → chép vùng trên cùng sang các vùng còn lại
        var s = VSel;
        if (s.Rows < 2)
        {   // 1 ô / 1 dòng nhiều cột: lấy giá trị các ô ngay trên (Excel)
            if (s.R1 < 1) { if (s.Cols > 1) FillRightSelection(); return; }
            int up = ToModel(s.R1 - 1), me = ToModel(s.R1);
            Model.SetCells(Enumerable.Range(s.C1, s.Cols).Where(c => Writable(c)).Select(c => (me, c, Model.Get(up, c))));
            return;
        }
        var src = ToModel(s.R1);
        Model.SetCells(SelModelRows().Skip(1).SelectMany(m => Enumerable.Range(s.C1, s.Cols).Where(c => Writable(c)).Select(c => (m, c, Model.Get(src, c)))));
    }

    /// <summary>1.284: nhiều vùng rời nhau → vùng ĐỨNG TRƯỚC (trên cùng) là nguồn; mọi ô của các vùng còn lại nhận giá trị nguồn (nguồn nhiều ô thì lặp theo chu kỳ). 1 lần hoàn tác.</summary>
    private bool FillFromFirstRange(bool byCol = false)
    {
        var rs = (byCol ? AllSel().OrderBy(x => x.C1).ThenBy(x => x.R1) : AllSel().OrderBy(x => x.R1).ThenBy(x => x.C1)).ToList();
        if (rs.Count < 2) return false;
        var src = rs[0];
        var cells = new List<(int r, int c, string v)>();
        foreach (var t in rs.Skip(1))
            for (var v = t.R1; v <= t.R2; v++)
            {
                var m = ToModel(v); if (m < 0) continue;   // 1.304: dòng trống cuối bảng (chưa có trong dữ liệu) vẫn nhận — SetCells tự thêm dòng
                var sm = ToModel(src.R1 + (v - t.R1) % src.Rows);
                for (var c = t.C1; c <= t.C2; c++)
                {
                    if (!Writable(c)) continue;
                    var sc = src.C1 + (c - t.C1) % src.Cols;
                    cells.Add((m, c, Model.Get(sm, sc)));
                }
            }
        if (cells.Count > 0) Model.SetCells(cells);
        return true;
    }

    /// <summary>Ctrl+R như Excel: chép ô trái nhất của vùng chọn sang phải (từng dòng); chọn 1 ô → lấy ô ngay bên trái.</summary>
    private void FillRightSelection()
    {
        if (Model.ReadOnly) return;
        if (Extra.Count > 0 && FillFromFirstRange(true)) return;   // 1.285: nhiều vùng rời nhau → vùng ngoài cùng bên TRÁI là nguồn
        var s = VSel;
        int from = s.Cols > 1 ? s.C1 : s.C1 - 1, start = s.Cols > 1 ? s.C1 + 1 : s.C1;
        if (from < 0) return;
        Model.SetCells(SelModelRows().SelectMany(m => Enumerable.Range(start, s.C2 - start + 1).Where(c => Writable(c)).Select(c => (m, c, Model.Get(m, from)))));
    }
    private bool Writable(int c) => c >= 0 && c < Model.ColCount && !Model.Columns[c].ReadOnly;

    /// <summary>1.247: cột kéo ô vuông góc xuống thì TĂNG số cuối (vd Vị trí E.01.1.1 → E.01.1.2); cột khác chép lặp như Excel. null = mọi cột chép.</summary>
    public Func<int, bool>? FillSeries { get; set; }

    /// <summary>1.247 / 1.285: kéo ô vuông góc vùng chọn như Excel — <paramref name="dir"/> 1 xuống / 2 lên (tới dòng nhìn thấy <paramref name="to"/>), 3 sang phải / 4 sang trái (tới cột <paramref name="to"/>).
    /// Chuỗi số / ngày / "Tuần 1" tự tăng (xem <see cref="KhoLanh.Core.Grid.GridFill"/>); kéo lên / sang trái thì giảm. 1 lần hoàn tác.</summary>
    internal void FillTo(int dir, int to)
    {
        if (Model.ReadOnly || dir == 0) return;
        var s = VSel;
        var cells = new List<(int, int, string)>();
        CellRange nr;
        if (dir is 1 or 2)
        {
            if (dir == 1 ? to <= s.R2 : to >= s.R1) return;
            for (var c = s.C1; c <= s.C2; c++)
            {
                if (!Writable(c)) continue;
                var src = Enumerable.Range(s.R1, s.Rows).Select(v => Model.Get(ToModel(v), c)).ToList();
                if (dir == 2) src.Reverse();
                var ser = FillSeries?.Invoke(c) == true;
                if (dir == 1) for (var v = s.R2 + 1; v <= to; v++) Put(v, c, src, v - s.R2 - 1, ser, false);
                else for (var v = s.R1 - 1; v >= to; v--) Put(v, c, src, s.R1 - 1 - v, ser, true);
            }
            nr = dir == 1 ? new CellRange(s.R1, s.C1, to, s.C2) : new CellRange(to, s.C1, s.R2, s.C2);
        }
        else
        {
            if (dir == 3 ? to <= s.C2 : to >= s.C1) return;
            to = Math.Clamp(to, 0, Math.Max(0, Model.ColCount - 1));
            for (var v = s.R1; v <= s.R2; v++)
            {
                var src = Enumerable.Range(s.C1, s.Cols).Select(c => Model.Get(ToModel(v), c)).ToList();
                if (dir == 4) src.Reverse();
                if (dir == 3) for (var c = s.C2 + 1; c <= to; c++) Put(v, c, src, c - s.C2 - 1, false, false);
                else for (var c = s.C1 - 1; c >= to; c--) Put(v, c, src, s.C1 - 1 - c, false, true);
            }
            nr = dir == 3 ? new CellRange(s.R1, s.C1, s.R2, to) : new CellRange(s.R1, to, s.R2, s.C2);
        }
        void Put(int v, int c, List<string> src, int k, bool ser, bool back)
        {
            // 1.307: nhận cả dòng trống cuối bảng (chưa có trong dữ liệu) — SetCells tự thêm dòng
            if (!Writable(c) || v < 0 || v >= TotalRows) return;
            var m = ToModel(v);
            if (SoftLock?.Invoke(m, c) == true) return;
            var value = KhoLanh.Core.Grid.GridFill.Next(src, k, ser, back);
            if (m >= Model.RowCount && value.Length == 0) return;   // kéo ô trống không tạo thêm dòng rỗng
            cells.Add((m, c, value));
        }
        if (cells.Count > 0) Model.SetCells(cells);
        ReportHardLock();
        Extra.Clear();
        SelectRangeV(nr);
        ScrollIntoView(dir == 2 ? nr.R1 : nr.R2, dir == 4 ? nr.C1 : nr.C2);
    }

    /// <summary>1.285: Ctrl + ; điền ngày hôm nay (dd/MM/yyyy), Ctrl + Shift + ; điền giờ hiện tại (HH:mm) vào ô đang chọn.</summary>
    private void PutNow(bool time)
    {
        if (Model.ReadOnly || !Writable(Col) || Row >= Model.RowCount || Locked(Col)) return;
        Model.Set(Row, Col, time ? DateTime.Now.ToString("HH:mm") : DateTime.Today.ToString("dd/MM/yyyy"));
        ReportHardLock();
    }

    /// <summary>1.245: chèn dòng trống. Đang sắp xếp / lọc thì dòng trống mới bị xếp lên đầu hoặc bị lọc mất (nhìn như "không chèn được") → bỏ sắp xếp + lọc trước, rồi chèn đúng chỗ.</summary>
    private void InsertAt(bool below)
    {
        if (Model.ReadOnly) return;
        var sel = Selection; var n = sel.Rows; var at = below ? sel.R2 + 1 : sel.R1;
        var col = VSel.C1; var offX = OffsetX; var top = TopRow;   // 1.248: chọn nguyên dòng thì Col = cột cuối → trước đây bảng cuộn ngang sang tận phải
        if (_map is not null) { _sortKey = null; _filters.Clear(); _colorF.Clear(); HideFilterEditor(false); ApplyFilter(); top = TopRow; }
        Model.InsertRows(at, n);
        KeepPlace(ToVisual(at), col, top, offX);
    }

    private void DeleteSelectedRows()
    {
        var keep = VSel.R1; var top = TopRow; var col = VSel.C1; var offX = OffsetX;   // cột ĐẦU vùng chọn (chọn nguyên dòng thì Col = cột cuối → bảng cuộn ngang sang tận phải)
        if (_map is null && Extra.Count == 0) Model.DeleteRows(Selection.R1, Selection.R2);
        else foreach (var m in SelModelRows().Where(m => m < Model.RowCount).OrderByDescending(m => m).ToList()) Model.DeleteRows(m, m);
        Extra.Clear();
        ReportHardLock();
        KeepPlace(keep, col, top, offX);
    }

    /// <summary>1.243: sau khi xóa dòng, con trỏ ở lại đúng vị trí (dòng kế tiếp dời lên) và bảng giữ nguyên chỗ cuộn — không nhảy xuống dòng cuối.
    /// Đặt lại thêm 1 lần sau khi giao diện xếp xong (lượt vẽ / giãn cột chạy sau có thể làm thanh cuộn đổi chỗ).</summary>
    private void KeepPlace(int row, int col, int top, double offX)
    {
        void Apply()
        {
            row = Math.Clamp(row, 0, Math.Max(0, TotalRows - 1));
            VR = row; VA = row; Col = col; AnchorCol = col;
            TopRow = Math.Clamp(top, 0, Math.Max(0, TotalRows - 1));
            if (row < TopRow) TopRow = row;
            else if (row >= TopRow + VisibleRows) TopRow = row - VisibleRows + 1;
            OffsetX = offX;
            UpdateScroll(); Redraw();
        }
        Apply();
        SelectionChanged?.Invoke();
        Avalonia.Threading.Dispatcher.UIThread.Post(Apply, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Ctrl+mũi tên: nhảy tới mép khối dữ liệu như Excel.</summary>
    private (int, int) Edge(int dr, int dc)
    {
        int r = VR, c = Col;
        bool Filled(int rr, int cc) => !string.IsNullOrEmpty(Model.Get(ToModel(rr), cc));
        int maxR = Math.Max(0, VCount - 1), maxC = Model.ColCount - 1;
        bool In(int rr, int cc) => rr >= 0 && cc >= 0 && rr <= maxR && cc <= maxC;
        if (!In(r + dr, c + dc)) return (Math.Clamp(r + dr, 0, maxR), Math.Clamp(c + dc, 0, maxC));
        if (Filled(r, c) && Filled(r + dr, c + dc))
        {
            while (In(r + dr, c + dc) && Filled(r + dr, c + dc)) { r += dr; c += dc; }
        }
        else
        {
            r += dr; c += dc;
            while (In(r, c) && !Filled(r, c) && In(r + dr, c + dc)) { r += dr; c += dc; }
        }
        return (r, c);
    }

    internal void OnText(string text)
    {
        if (string.IsNullOrEmpty(text) || char.IsControl(text[0])) return;
        if (text == " " && SpaceTicks) return;   // phím cách = tích dòng
        BeginEdit(text);
    }

    // ------------------------------------------------------------------ sửa ô

    private List<CellRange> _editSel = new();

    public void BeginEdit(string? initial, bool force = false)
    {
        if (Model.ReadOnly || Col >= Model.ColCount || Model.Columns[Col].ReadOnly) return;
        if (!force && Locked(Col)) { SoftLockHit?.Invoke(); return; }
        if (Model.IsLocked(Row, Col)) { SoftLockHit?.Invoke(); return; }   // 1.117: ô khóa cứng — nhấn đúp cũng không sửa
        _editSel = AllSel().ToList();   // 1.285: nhớ vùng đang chọn (Ctrl + Enter điền cả vùng)
        VA = VR; AnchorCol = Col;
        HideFilterEditor(false);
        _editing = true; _typedEdit = initial is not null;
        _editor.Text = initial ?? Model.Get(Row, Col);
        _editor.IsVisible = true;
        PlaceEditor();
        _editor.Focus();
        _editor.CaretIndex = _editor.Text?.Length ?? 0;
        _editor.SelectionStart = _editor.SelectionEnd = _editor.CaretIndex;
    }

    private void PlaceEditor()
    {
        var x = ColX(Col); var y = TopH + (VR - TopRow) * RH;
        var w = Col < Model.ColCount ? Model.Columns[Col].Width : 100;
        Canvas.SetLeft(_editor, x - 1); Canvas.SetTop(_editor, y - 1);
        _editor.Width = Math.Max(w + 2, 60); _editor.Height = RH + 2;
        _editor.IsVisible = _editing && VR >= TopRow && VR < TopRow + VisibleRows + 1;
    }

    private void Commit(int dr, int dc)
    {
        if (!_editing) return;
        _editing = false; CloseSuggest();
        _editor.IsVisible = false;
        var v = _editor.Text ?? "";
        if (v != Model.Get(Row, Col)) Model.Set(Row, Col, v);
        _surface.Focus();
        if (dr != 0 || dc != 0) SelectV(VR + dr, Col + dc); else Redraw();
    }

    private void FillAllSelected(string v)
    {
        _editing = false; CloseSuggest(); _editor.IsVisible = false;
        var cells = new List<(int, int, string)>();
        foreach (var r in _editSel.Count > 0 ? _editSel : AllSel().ToList())
            for (var vr = r.R1; vr <= r.R2; vr++)
            {
                var m = ToModel(vr); if (m < 0 || m >= Model.RowCount) continue;
                for (var c = r.C1; c <= r.C2; c++) if (Writable(c) && SoftLock?.Invoke(m, c) != true) cells.Add((m, c, v));
            }
        if (cells.Count > 0) Model.SetCells(cells);
        ReportHardLock();
        _surface.Focus(); Redraw();
    }

    private void Cancel()
    {
        _editing = false; CloseSuggest(); _editor.IsVisible = false; _surface.Focus(); Redraw();
    }

    private void OnEditorKey(object? sender, KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (_sug.IsOpen && _sugItems.Count > 0)
        {
            switch (e.Key)
            {
                case Key.Down: _sugSel = Math.Min(_sugItems.Count - 1, _sugSel + 1); PaintSuggest(); e.Handled = true; return;
                case Key.Up: _sugSel = Math.Max(-1, _sugSel - 1); PaintSuggest(); e.Handled = true; return;
                case Key.Enter or Key.Tab when _sugSel >= 0: PickSuggest(_sugSel); e.Handled = true; return;
                case Key.Escape: CloseSuggest(); e.Handled = true; return;
            }
        }
        switch (e.Key)
        {
            case Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta):
                FillAllSelected(_editor.Text ?? ""); break;   // 1.285: Ctrl + Enter = điền giá trị đang gõ vào MỌI ô đang chọn
            case Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Alt):
                var i = _editor.CaretIndex; _editor.Text = (_editor.Text ?? "").Insert(i, "\n"); _editor.CaretIndex = i + 1; break;
            case Key.Enter: Commit(shift ? -1 : 1, 0); break;
            case Key.Tab: Commit(0, shift ? -1 : 1); break;
            case Key.Escape: Cancel(); break;
            case Key.Up when _typedEdit: Commit(-1, 0); break;
            case Key.Down when _typedEdit: Commit(1, 0); break;
            case Key.Left when _typedEdit && _editor.CaretIndex == 0: Commit(0, -1); break;
            case Key.Right when _typedEdit && _editor.CaretIndex >= (_editor.Text?.Length ?? 0): Commit(0, 1); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ gợi ý khi gõ (1.54 — vd cột Mã hàng của Nhập liệu)

    /// <summary>Một gợi ý: <see cref="Value"/> là chữ điền vào ô; <see cref="Label"/> / <see cref="Detail"/> để hiện; <see cref="Tag"/> tuỳ nơi dùng.</summary>
    public sealed record GridSuggestion(string Value, string Label, string Detail, object? Tag = null);
    /// <summary>Gợi ý cho (cột, chữ đang gõ) — null / rỗng = không gợi ý. Chọn bằng ↑ ↓ + Enter / Tab hoặc bấm chuột.</summary>
    public Func<int, string, IReadOnlyList<GridSuggestion>>? Suggest { get; set; }
    /// <summary>Đã chọn 1 gợi ý (dòng dữ liệu, cột, gợi ý) — sau khi ô đã nhận giá trị.</summary>
    public event Action<int, int, GridSuggestion>? SuggestionPicked;
    private readonly Popup _sug = new() { Placement = PlacementMode.BottomEdgeAlignedLeft, IsLightDismissEnabled = false };
    private readonly StackPanel _sugList = new() { Spacing = 1 };
    private List<GridSuggestion> _sugItems = new();
    private int _sugSel = -1;

    private void UpdateSuggest()
    {
        if (!_editing || Suggest is null || Col < 0 || Col >= Model.ColCount) { CloseSuggest(); return; }
        IReadOnlyList<GridSuggestion> items;
        try { items = Suggest(Col, _editor.Text ?? "") ?? Array.Empty<GridSuggestion>(); } catch { items = Array.Empty<GridSuggestion>(); }
        _sugItems = items.ToList(); _sugSel = -1;
        if (_sugItems.Count == 0) { CloseSuggest(); return; }
        PaintSuggest();
        _sug.PlacementTarget = _editor;
        _sug.IsOpen = true;
    }
    private void PaintSuggest()
    {
        _sugList.Children.Clear();
        for (var i = 0; i < _sugItems.Count; i++)
        {
            var it = _sugItems[i]; var idx = i;
            var row = new Border
            {
                Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(4), Cursor = new Cursor(StandardCursorType.Hand),
                Background = i == _sugSel ? AppTheme.Brush("#E6F0FC") : Brushes.Transparent,
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = it.Label, FontWeight = FontWeight.SemiBold, FontSize = 13 },
                        new TextBlock { Text = it.Detail, FontSize = 11.5, Foreground = AppTheme.Brush("#5D6B78"), TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                },
            };
            row.PointerPressed += (_, e) => { e.Handled = true; PickSuggest(idx); };
            _sugList.Children.Add(row);
        }
        _sugList.Children.Add(new TextBlock { Text = "↑ ↓ chọn · Enter điền · Esc bỏ qua", FontSize = 11, Foreground = AppTheme.Brush("#7A8797"), Margin = new Thickness(8, 3, 8, 2) });
    }
    private void CloseSuggest() { if (_sug.IsOpen) _sug.IsOpen = false; _sugItems.Clear(); _sugSel = -1; }
    private void PickSuggest(int i)
    {
        if (i < 0 || i >= _sugItems.Count) return;
        var it = _sugItems[i]; var r = Row; var c = Col;
        _editor.Text = it.Value;
        CloseSuggest();
        Commit(1, 0);
        SuggestionPicked?.Invoke(r, c, it);
    }

    // ------------------------------------------------------------------ chép / dán

    public async Task CopyAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) await cb.SetTextAsync(CopyMulti());
    }

    /// <summary>1.272: chép nhiều vùng rời nhau (cùng các cột — như chọn các dòng cách quãng) nối theo thứ tự trên xuống; khác cột thì chỉ chép vùng đang chọn.</summary>
    private string CopyMulti()
    {
        if (Extra.Count == 0) return CopyTextOf(VSel);
        var rs = AllSel().OrderBy(x => x.R1).ToList();
        if (rs.Any(x => x.C1 != rs[0].C1 || x.C2 != rs[0].C2)) return CopyTextOf(VSel);
        return string.Concat(rs.Select(CopyTextOf));
    }

    /// <summary>Chữ chép của vùng (theo dòng đang hiện — dòng bị lọc ẩn không chép, như Excel).</summary>
    private string CopyTextOf(CellRange v)
    {
        if (_map is null) return Model.CopyText(v);
        var sb = new System.Text.StringBuilder();
        for (var r = v.R1; r <= v.R2; r++) { var m = ToModel(r); sb.Append(Model.CopyText(new CellRange(m, v.C1, m, v.C2))); }
        return sb.ToString();
    }

    public async Task CopyAllAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } cb || Model.ColCount == 0) return;
        var head = string.Join("\t", Model.Columns.Select(c => c.Header)) + "\r\n";
        await cb.SetTextAsync(head + CopyTextOf(new CellRange(0, 0, Math.Max(0, (_map is null ? Model.UsedRows() : VCount) - 1), Model.ColCount - 1)));
    }

    public async Task PasteAsync(bool transpose = false)
    {
        if (Model.ReadOnly) return;
        try { await PasteCore(transpose); } finally { ReportHardLock(); }
    }

    /// <summary>1.285: dán khi đang chọn nhiều vùng rời nhau — 1 giá trị → điền vào MỌI ô của mọi vùng; nhiều ô → dán vào góc trên trái của từng vùng.</summary>
    private void PasteMulti(string text)
    {
        var data = GridModel.ParseTsv(text);
        if (data.Count == 0) return;
        var single = data.Count == 1 && data[0].Count == 1;
        var cells = new List<(int, int, string)>();
        void Add(int v, int c, string val)
        {
            if (v < 0 || v >= VCount || !Writable(c)) return;
            var m = ToModel(v);
            if (m < 0 || m >= Model.RowCount || SoftLock?.Invoke(m, c) == true) return;
            cells.Add((m, c, val));
        }
        foreach (var r in AllSel())
        {
            if (single) { for (var v = r.R1; v <= r.R2; v++) for (var c = r.C1; c <= r.C2; c++) Add(v, c, data[0][0]); }
            else for (var i = 0; i < data.Count; i++) for (var j = 0; j < data[i].Count; j++) Add(r.R1 + i, r.C1 + j, data[i][j]);
        }
        if (cells.Count > 0) Model.SetCells(cells);
    }

    /// <summary>1.117: lần sửa vừa rồi chạm ô / dòng khóa cứng (<see cref="GridModel.CellLocked"/>) → báo qua <see cref="SoftLockHit"/>.</summary>
    private void ReportHardLock() { if (Model.LockedHit) { Model.LockedHit = false; SoftLockHit?.Invoke(); } }

    /// <summary>1.368: dán chuyển vị — dòng ↔ cột của khối chữ trên bảng nhớ tạm.</summary>
    internal static string TransposeTsv(string text)
    {
        var d = GridModel.ParseTsv(text);
        if (d.Count == 0) return text;
        var w = d.Max(r => r.Count);
        var lines = new List<string>();
        for (var c = 0; c < w; c++) lines.Add(string.Join("\t", d.Select(r => c < r.Count ? r[c] : "")));
        return string.Join("\n", lines);
    }

    private async Task PasteCore(bool transpose = false)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } cb) return;
        var text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(cb);
        if (string.IsNullOrEmpty(text)) return;
        if (transpose) text = TransposeTsv(text);
        if (Extra.Count > 0) { PasteMulti(text); return; }
        if (_map is null) { SelectRange(Model.Paste(Selection, text)); return; }
        // đang lọc: dán lần lượt vào các dòng đang hiện (không đè dòng bị ẩn)
        var data = GridModel.ParseTsv(text);
        if (data.Count == 0) return;
        var s = VSel;
        var cells = new List<(int, int, string)>();
        if (data.Count == 1 && data[0].Count == 1)
            cells.AddRange(SelModelRows().Where(m => m < Model.RowCount).SelectMany(m => Enumerable.Range(s.C1, s.Cols).Select(c => (m, c, data[0][0]))));
        else
            for (var i = 0; i < data.Count && s.R1 + i < VCount; i++)
                for (var j = 0; j < data[i].Count && s.C1 + j < Model.ColCount; j++) cells.Add((ToModel(s.R1 + i), s.C1 + j, data[i][j]));
        Model.SetCells(cells);
        SelectRangeV(new CellRange(s.R1, s.C1, Math.Min(VCount - 1, s.R1 + Math.Max(data.Count, s.Rows) - 1), Math.Min(Model.ColCount - 1, s.C1 + Math.Max(data.Max(x => x.Count), s.Cols) - 1)));
    }

    /// <summary>Menu chuột phải sắp mở (sau khi bảng đã chọn ô dưới chuột): View ẩn / hiện / đổi chữ các mục riêng đã gắn bằng <see cref="AddMenuItems"/>.</summary>
    public event Action? MenuOpening;

    /// <summary>Thêm mục vào menu chuột phải của bảng (sau một vạch ngăn, cuối menu).</summary>
    /// <returns>Vạch ngăn đứng trước các mục (View ẩn cùng khi ẩn hết các mục).</returns>
    public Separator? AddMenuItems(params Control[] items)
    {
        if (_surface.ContextMenu is not ContextMenu menu || items.Length == 0) return null;
        var sep = new Separator();
        menu.Items.Add(sep);
        foreach (var i in items) menu.Items.Add(i);
        return sep;
    }

    // 1.368: menu chuột phải gọn như Excel (không ghi phím tắt — phím vẫn dùng): Cắt · Chép · Dán · Dán đặc biệt ▸ | Chèn · Xóa | Lọc ▸ · Sắp xếp ▸ |
    // [mục riêng của View] | Độ rộng cột · Ẩn · Hiện | (dòng đã tích) | Khác ▸ (Điền, Tìm, Cộng cột, Co giãn, Cửa sổ lớn, Chọn tất cả).
    private Separator? _sepBeforeCols;
    private bool _menuHasHidden => _hiddenRows.Count > 0 || _hiddenCols.Count > 0;

    private void BuildContextMenu()
    {
        MenuItem Item(string header, Action a)
        {
            var m = new MenuItem { Header = header };
            m.Click += (_, _) => a();
            return m;
        }
        MenuItem Sub(string header, params Control[] items)
        {
            var m = new MenuItem { Header = header };
            foreach (var i in items) m.Items.Add(i);
            return m;
        }
        var menu = new ContextMenu();
        var cut = Item("Cắt", async () => { await CopyAsync(); ClearSelection(); });
        var copy = Item("Chép", async () => await CopyAsync());
        var paste = Item("Dán", async () => await PasteAsync());
        var pasteSp = Sub("Dán đặc biệt",
            Item("Chỉ giá trị", async () => await PasteAsync()),
            Item("Chuyển vị (dòng ↔ cột)", async () => await PasteAsync(transpose: true)));
        var insUp = Item("Chèn dòng phía trên", () => InsertAt(false));
        var insDown = Item("Chèn dòng phía dưới", () => InsertAt(true));
        var delRows = Item("Xóa dòng", DeleteSelectedRows);
        var clear = Item("Xóa nội dung", ClearSelection);
        var fMenu = Item("Lọc cột này…", () => OpenFilterMenu(Col));
        var fCell = Item("Lọc theo giá trị của ô đang chọn", FilterByCellValue);
        var fClear = Item("Bỏ mọi bộ lọc", ClearFilters);
        var mFilter = Sub("Lọc", fMenu, fCell, fClear);
        var sAz = Item("Sắp xếp A → Z", () => SetSort(Col, false));
        var sZa = Item("Sắp xếp Z → A", () => SetSort(Col, true));
        var sNo = Item("Bỏ sắp xếp", ClearSort);
        var mSort = Sub("Sắp xếp", sAz, sZa, sNo);
        var sepCols = new Separator(); _sepBeforeCols = sepCols;
        var colW = Item("Độ rộng cột…", async () => await SetColumnWidthAsync());
        var rowH = Item("Chiều cao dòng…", async () => await SetRowHeightAsync());
        var hide = Item("Ẩn", HideSelection);
        var unhide = Item("Hiện", UnhideAll);
        // 1.93: thao tác với dòng đã tích (ô tích chọn dòng)
        var sepTick = new Separator();
        var tDel = Item("Xóa dòng đã tích", () => { var rows = CheckedRows.OrderByDescending(m => m).ToList(); SetChecked(rows, false); var keep = VR; var top = TopRow; var col = VSel.C1; var offX = OffsetX; foreach (var m in rows) Model.DeleteRows(m, m); KeepPlace(keep, col, top, offX); });
        var tCopy = Item("Chép dòng đã tích", async () =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } cb) return;
            await cb.SetTextAsync(string.Concat(CheckedRows.Select(m => Model.CopyText(new CellRange(m, 0, m, Model.ColCount - 1)))));
        });
        var tClear = Item("Bỏ tích tất cả", () => SetChecked(CheckedRows, false));
        var sumItem = new MenuItem { ToggleType = MenuItemToggleType.CheckBox };
        sumItem.Click += (_, _) => { if (Col >= 0 && Col < Model.ColCount) { ToggleSum(Model.Columns[Col].Header); } };
        var fit = Item("Co giãn cột vừa dữ liệu", () => { var v = VSel; for (var c = v.C1; c <= v.C2; c++) AutoFitColumn(c); });
        var big = Item("Mở bảng ra cửa sổ lớn", async () => await OpenLarge());
        var selAll = Item("Chọn tất cả", () => SelectRangeV(new CellRange(0, 0, Math.Max(0, VCount - 1), Math.Max(0, Model.ColCount - 1))));
        var mMore = Sub("Khác",
            Item("Điền xuống", FillDownSelection), Item("Điền sang phải", FillRightSelection),
            new Separator(),
            Item("Tìm…", () => OpenFind(false)), Item("Tìm và thay thế…", () => OpenFind(true)),
            new Separator(),
            sumItem, fit, big, selAll);
        foreach (var i in new Control[] { cut, copy, paste, pasteSp, new Separator(), insUp, insDown, delRows, clear, new Separator(), mFilter, mSort,
                     sepCols, colW, rowH, hide, unhide, sepTick, tCopy, tDel, tClear, new Separator(), mMore })
            menu.Items.Add(i);
        menu.Opening += (_, _) =>
        {
            var ro = Model.ReadOnly;
            cut.IsEnabled = !ro; paste.IsEnabled = !ro; pasteSp.IsEnabled = !ro; clear.IsEnabled = !ro;
            big.IsVisible = CanEnlarge;
            var okCol = Col >= 0 && Col < Model.ColCount;
            mSort.IsVisible = Sortable && okCol; sNo.IsVisible = Sortable && _sortKey is not null;
            var nt = TickMode ? CheckedRows.Count : 0;
            sepTick.IsVisible = tCopy.IsVisible = tClear.IsVisible = nt > 0; tDel.IsVisible = nt > 0 && !Model.ReadOnly;
            tCopy.Header = $"Chép {nt:N0} dòng đã tích"; tDel.Header = $"Xóa {nt:N0} dòng đã tích";
            mFilter.IsVisible = _filterable;
            fCell.IsEnabled = okCol && Row >= 0 && Row < Model.RowCount;
            fClear.IsEnabled = _filterOn;
            fClear.Header = !_filterOn || _map is null ? "Bỏ mọi bộ lọc" : $"Bỏ mọi bộ lọc (đang hiện {_map.Count:N0} / {Model.RowCount:N0} dòng)";
            unhide.IsEnabled = _menuHasHidden;
            var okc = ShowTotals && okCol;
            sumItem.IsVisible = okc;
            if (okc) { sumItem.Header = $"Cộng cột “{Model.Columns[Col].Header}” ở dòng Tổng"; sumItem.IsChecked = SumCol(Col); }
            try { MenuOpening?.Invoke(); } catch { /* mục riêng của View lỗi thì vẫn mở menu chung */ }
        };
        _surface.ContextMenu = menu;
    }

    // ------------------------------------------------------------------ 1.368: lọc theo ô · ẩn / hiện · độ rộng cột · dán chuyển vị
    private readonly HashSet<int> _hiddenRows = new();          // dòng dữ liệu đang ẩn (như Excel: chỉ ẩn khi xem, không đổi dữ liệu)
    private readonly Dictionary<int, double> _hiddenCols = new(); // cột đang ẩn → bề rộng cũ
    private int _hiddenLoads = -1, _hiddenRowCount = -1;

    /// <summary>Lọc cột đang đứng chỉ giữ các dòng có đúng giá trị của ô đang chọn.</summary>
    public void FilterByCellValue()
    {
        if (Col < 0 || Col >= Model.ColCount || Row < 0 || Row >= Model.RowCount) return;
        SetFilter(Col, allowed: new HashSet<string> { CellText(Row, Col) }, setAllowed: true);
    }

    /// <summary>Ẩn các dòng / cột đang chọn (chọn nguyên dòng → ẩn dòng; chọn nguyên cột → ẩn cột; chọn ô → ẩn dòng).</summary>
    public void HideSelection()
    {
        if (_editing) Commit(0, 0);
        var s = VSel;
        var wholeCols = Extra.Count == 0 && s.R1 <= 0 && s.R2 >= Math.Max(0, VCount - 1) && VCount > 0 && s.Cols < Model.ColCount;
        if (wholeCols)
        {
            var cols = Enumerable.Range(s.C1, s.Cols).Where(c => c >= 0 && c < Model.ColCount && Model.Columns[c].Width > 0).ToList();
            var visible = Enumerable.Range(0, Model.ColCount).Count(c => Model.Columns[c].Width > 0);
            if (cols.Count == 0 || cols.Count >= visible) return;   // luôn chừa lại ít nhất 1 cột
            EnsureHiddenScope();
            foreach (var c in cols) { _hiddenCols[c] = Model.Columns[c].Width; Model.Columns[c].Width = 0; }
            var next = Enumerable.Range(s.C2 + 1, Math.Max(0, Model.ColCount - s.C2 - 1)).Concat(Enumerable.Range(0, s.C1).Reverse()).FirstOrDefault(c => Model.Columns[c].Width > 0);
            Select(Row, next);
            UpdateScroll(); Redraw();
            return;
        }
        var rows = SelectedRows.Where(r => r < Model.UsedRows()).ToList();
        if (rows.Count == 0) return;
        var keepTop = TopRow;
        EnsureHiddenScope();
        foreach (var r in rows) _hiddenRows.Add(r);
        _hiddenRowCount = Model.RowCount;
        ApplyFilter();
        TopRow = Math.Min(keepTop, Math.Max(0, TotalRows - 1)); Redraw();
    }

    /// <summary>Hiện lại mọi dòng / cột đã ẩn.</summary>
    public void UnhideAll()
    {
        var cols = _hiddenCols.Count > 0;
        foreach (var (c, w) in _hiddenCols) if (c < Model.ColCount) Model.Columns[c].Width = w;
        _hiddenCols.Clear();
        var rows = _hiddenRows.Count > 0;
        _hiddenRows.Clear();
        if (rows) ApplyFilter(); else if (cols) { UpdateScroll(); Redraw(); }
    }

    /// <summary>Dữ liệu nạp lại / đổi số dòng thì chỉ số dòng cũ không còn đúng → bỏ ẩn (chỉ số cột còn đúng khi cột không đổi).</summary>
    private void EnsureHiddenScope()
    {
        if (_hiddenLoads != Model.Loads) { _hiddenRows.Clear(); _hiddenCols.Clear(); _hiddenLoads = Model.Loads; }
    }

    private async Task SetColumnWidthAsync()
    {
        var cols = AllSel().SelectMany(r => Enumerable.Range(r.C1, r.Cols)).Where(c => c >= 0 && c < Model.ColCount && Model.Columns[c].Width > 0).Distinct().ToList();
        if (cols.Count == 0) return;
        var cur = (int)Math.Round(Model.Columns[cols[0]].Width);
        var text = await Ui.Prompt(this, "Độ rộng cột (điểm ảnh, 30 – 720):", "Độ rộng cột", cur.ToString());
        if (text is null || !double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)) return;
        w = Math.Clamp(Math.Round(w), 30, 720);
        foreach (var c in cols) { Model.Columns[c].Width = w; _manualCols.Add(FKey(Model.Columns[c], c)); }
        UpdateScroll(); Redraw();
    }

    /// <summary>1.422: «Chiều cao dòng…» — cả bảng (mọi dòng cùng cao).</summary>
    private async Task SetRowHeightAsync()
    {
        var text = await Ui.Prompt(this, $"Chiều cao dòng của cả bảng (điểm ảnh, {MinRowH:0} – {MaxRowH:0}; để trống = mặc định):", "Chiều cao dòng", ((int)Math.Round(RH)).ToString());
        if (text is null) return;
        if (text.Trim().Length == 0) { RowHeightOverride = double.NaN; NoteRowHeightChanged(); return; }
        if (double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h)) { RowHeightOverride = h; NoteRowHeightChanged(); }
    }

    /// <summary>1.422: các cột đang được bôi đen NGUYÊN CỘT (bấm tiêu đề cột / chọn tất cả) — kéo viền 1 cột trong số đó thì đổi cả các cột này (như Excel).</summary>
    internal List<int> WholeSelectedCols()
    {
        var last = Math.Max(0, VCount - 1);
        return AllSel().Where(r => r.R1 <= 0 && r.R2 >= last).SelectMany(r => Enumerable.Range(r.C1, r.Cols))
            .Where(c => c >= 0 && c < Model.ColCount && Model.Columns[c].Width >= 4).Distinct().ToList();
    }
    internal void MarkManualCol(int c) => _manualCols.Add(FKey(Model.Columns[c], c));

    // ------------------------------------------------------------------ Tìm / Thay thế (1.285 — Ctrl + F / Ctrl + H)

    private Window? _findWin;

    /// <summary>Hộp Tìm / Thay thế như Excel (không chặn cửa sổ chính): Tìm tiếp, Thay, Thay tất cả; tùy chọn phân biệt hoa thường, khớp cả ô, chỉ trong vùng chọn.</summary>
    public void OpenFind(bool replace)
    {
        if (Model.ReadOnly && replace) replace = false;
        if (_findWin is { } old) { old.Close(); _findWin = null; }
        var multi = VSel.Rows * VSel.Cols > 1 || Extra.Count > 0;
        var scope = multi ? AllSel().ToList() : new List<CellRange>();
        var tFind = new TextBox { PlaceholderText = "Tìm gì…", Width = 250 };
        var tRep = new TextBox { PlaceholderText = "Thay bằng…", Width = 250, IsVisible = replace };
        if (!multi && Col >= 0 && Col < Model.ColCount && Row < Model.RowCount && Model.Get(Row, Col) is { Length: > 0 and <= 60 } cur && !cur.Contains('\n')) tFind.Text = cur;
        var cCase = new CheckBox { Content = "Phân biệt hoa thường" };
        var cWhole = new CheckBox { Content = "Khớp cả nội dung ô" };
        var cSel = new CheckBox { Content = "Chỉ trong vùng đang chọn", IsChecked = multi, IsVisible = multi };
        var msg = new TextBlock { Foreground = AppTheme.Brush("#5D6B78"), TextWrapping = TextWrapping.Wrap, MaxWidth = 330 };
        var bNext = new Button { Content = "Tìm tiếp", IsDefault = true, Classes = { "primary" } };
        var bRep = new Button { Content = "Thay", IsVisible = replace };
        var bAll = new Button { Content = "Thay tất cả", IsVisible = replace };
        var bEnd = new Button { Content = "Đóng", IsCancel = true };
        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Tìm", Width = 70, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, tFind } };
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = replace, Children = { new TextBlock { Text = "Thay bằng", Width = 70, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, tRep } };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0), Children = { bNext, bRep, bAll, bEnd } };
        var body = new StackPanel { Spacing = 8, Children = { row1, row2, cCase, cWhole, cSel, btns, msg } };
        var w = new Window
        {
            Title = replace ? "Tìm và thay thế" : "Tìm", Width = 380, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = AppTheme.Card,
            Content = new Border { Padding = new Thickness(18, 14), Child = body },
        };
        _findWin = w;

        StringComparison Cmp() => cCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        bool Hit(string cell, string q) => cWhole.IsChecked == true ? string.Equals(cell.Trim(), q, Cmp()) : cell.Contains(q, Cmp());
        bool InScope(int v, int c) => cSel.IsChecked != true || scope.Any(r => v >= r.R1 && v <= r.R2 && c >= r.C1 && c <= r.C2);
        string Rep(string cell, string q, string to)
        {
            if (cWhole.IsChecked == true) return to;
            var sb = new System.Text.StringBuilder(); var i = 0;
            while (i < cell.Length)
            {
                var j = cell.IndexOf(q, i, Cmp());
                if (j < 0) { sb.Append(cell, i, cell.Length - i); break; }
                sb.Append(cell, i, j - i).Append(to); i = j + q.Length;
            }
            return sb.ToString();
        }
        // Tìm ô khớp kế tiếp sau (VR, Col) theo thứ tự dòng rồi cột, quay vòng
        (int v, int c)? FindNext(string q, bool includeCurrent)
        {
            var rows = VCount; var cols = Model.ColCount;
            if (rows == 0 || cols == 0) return null;
            var start = VR * cols + Col + (includeCurrent ? 0 : 1);
            for (var n = 0; n < rows * cols; n++)
            {
                var idx = (start + n) % (rows * cols); var v = idx / cols; var c = idx % cols;
                if (!InScope(v, c) || Model.Columns[c].Width <= 0) continue;
                var m = ToModel(v); if (m < 0) continue;   // 1.304: dòng trống cuối bảng (chưa có trong dữ liệu) vẫn nhận — SetCells tự thêm dòng
                if (Hit(Model.Get(m, c), q)) return (v, c);
            }
            return null;
        }
        void Next(bool includeCurrent = false)
        {
            var q = tFind.Text ?? ""; if (q.Length == 0) { msg.Text = "Gõ nội dung cần tìm."; return; }
            if (FindNext(q, includeCurrent) is { } f) { KeepExtra = false; Extra.Clear(); SelectV(f.v, f.c); ScrollIntoView(f.v, f.c); msg.Text = $"Dòng {f.v + 1}, cột “{Model.Columns[f.c].Header}”."; Redraw(); }
            else msg.Text = "Không tìm thấy.";
        }
        bNext.Click += (_, _) => Next();
        bRep.Click += (_, _) =>
        {
            var q = tFind.Text ?? ""; if (q.Length == 0) return;
            var m = Row;
            if (m >= 0 && m < Model.RowCount && Col < Model.ColCount && InScope(VR, Col) && Hit(Model.Get(m, Col), q) && Writable(Col) && SoftLock?.Invoke(m, Col) != true)
            { Model.Set(m, Col, Rep(Model.Get(m, Col), q, tRep.Text ?? "")); ReportHardLock(); Next(); }
            else Next(true);
        };
        bAll.Click += (_, _) =>
        {
            var q = tFind.Text ?? ""; if (q.Length == 0) { msg.Text = "Gõ nội dung cần tìm."; return; }
            var cells = new List<(int, int, string)>();
            for (var v = 0; v < VCount; v++)
            {
                var m = ToModel(v); if (m < 0) continue;   // 1.304: dòng trống cuối bảng (chưa có trong dữ liệu) vẫn nhận — SetCells tự thêm dòng
                for (var c = 0; c < Model.ColCount; c++)
                {
                    if (!InScope(v, c) || !Writable(c) || SoftLock?.Invoke(m, c) == true) continue;
                    var t = Model.Get(m, c);
                    if (Hit(t, q)) cells.Add((m, c, Rep(t, q, tRep.Text ?? "")));
                }
            }
            if (cells.Count > 0) { Model.SetCells(cells); ReportHardLock(); }
            msg.Text = cells.Count > 0 ? $"Đã thay {cells.Count:N0} ô (Ctrl + Z để hoàn tác)." : "Không có ô nào để thay.";
        };
        bEnd.Click += (_, _) => w.Close();
        w.Closed += (_, _) => { if (ReferenceEquals(_findWin, w)) _findWin = null; _surface.Focus(); };
        w.Opened += (_, _) => { tFind.Focus(); tFind.SelectAll(); };
        if (TopLevel.GetTopLevel(this) is Window owner) w.Show(owner); else w.Show();
    }

    // ------------------------------------------------------------------ dòng tổng (1.54)

    private readonly TotalsBar _totals;
    private bool _sumDirty = true;
    private double?[] _sumAll = Array.Empty<double?>(), _sumChk = Array.Empty<double?>();
    private int _chkCount;
    /// <summary>Có dòng "Tổng" cố định ở đáy bảng (cộng các dòng đang hiện; bảng có ô tích thêm dòng "Đã chọn"). Mặc định bật; tự ẩn khi không có cột nào để cộng hoặc bảng quá thấp.</summary>
    public bool ShowTotals { get; set; } = true;
    /// <summary>Dòng trạng thái ngắn ("112 dòng gốc · 98 nhóm") hiện ở dòng Tổng, sau số dòng (1.84: không còn dòng chữ riêng trên bảng).</summary>
    public string Status { get => _status; set { if (_status == (value ?? "")) return; _status = value ?? ""; _totals?.Update(); } }
    private string _status = "";
    private static HashSet<string>? _sumOn, _sumOff;
    private const string KeyOn = "ui_sum_on", KeyOff = "ui_sum_off";
    private static void LoadSumPrefs()
    {
        if (_sumOn is not null) return;
        HashSet<string> Read(string k) { try { return App.Services.Settings.Get(k).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(); } catch { return new(); } }
        _sumOn = Read(KeyOn); _sumOff = Read(KeyOff);
    }
    /// <summary>Cột c có được cộng ở dòng Tổng không (người dùng bật / tắt theo tên cột, còn lại theo <see cref="GridTotals.DefaultSum"/>).</summary>
    internal bool SumCol(int c)
    {
        if (c < 0 || c >= Model.ColCount || Model.Columns[c].Width < 4) return false;
        LoadSumPrefs();
        var k = GridTotals.Key(Model.Columns[c].Header);
        return _sumOn!.Contains(k) || (!_sumOff!.Contains(k) && GridTotals.DefaultSum(Model.Columns[c].Header));
    }
    private void ToggleSum(string header)
    {
        LoadSumPrefs();
        var k = GridTotals.Key(header); var on = !SumCol(Model.Columns.ToList().FindIndex(x => x.Header == header));
        _sumOn!.Remove(k); _sumOff!.Remove(k);
        if (on != GridTotals.DefaultSum(header)) (on ? _sumOn : _sumOff).Add(k);
        try { App.Services.Settings.Set(KeyOn, string.Join("\n", _sumOn)); App.Services.Settings.Set(KeyOff, string.Join("\n", _sumOff)); } catch { /* chỉ là tuỳ chọn hiển thị */ }
        _sumDirty = true; Redraw();
    }

    // ------------------------------------------------------------------ 1.223: bôi đen ô số → tổng nhanh (như thanh trạng thái Excel), mọi bảng
    private readonly Border _selBadge = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 8), Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly TextBlock _selText = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold };
    private double _selSum;
    private string _selSumText = "";
    /// <summary>Có hiện ô «Tổng / TB / số ô» khi bôi đen từ 2 ô số trở lên (mặc định bật).</summary>
    public bool ShowSelectionSum { get; set; } = true;
    private void BuildSelBadge()
    {
        _selBadge.Background = AppTheme.Brush("#1A2433"); _selText.Foreground = AppTheme.Brush("#FFFFFF");
        _selBadge.Child = _selText; ToolTip.SetTip(_selBadge, "Bấm để chép tổng");
        _selBadge.PointerPressed += async (_, e) =>
        {
            e.Handled = true;
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) { await cb.SetTextAsync(_selSumText); _selText.Text = "Đã chép " + _selSumText; }
        };
        SelectionChanged += UpdateSelSum;
    }
    private void UpdateSelSum()
    {
        if (!ShowSelectionSum || VCount == 0 || _editing) { _selBadge.IsVisible = false; return; }
        long cells = 0; foreach (var rg in AllSel()) cells += (long)rg.Rows * rg.Cols;
        if (cells <= 1) { _selBadge.IsVisible = false; return; }
        if (cells > 400_000) { _selBadge.IsVisible = false; return; }
        double sum = 0, mn = double.MaxValue, mx = double.MinValue; var n = 0; var fc = -1;
        var done = Extra.Count > 0 ? new HashSet<(int, int)>() : null;   // vùng chồng nhau không cộng 2 lần
        foreach (var rg in AllSel())
        for (var v = rg.R1; v <= rg.R2 && v < VCount; v++)
        {
            var m = ToModel(v);
            if (TotalsRowFilter is not null && !TotalsRowFilter(m)) continue;   // 1.355: dòng đã xuất hết không cộng vào tổng bôi đen
            for (var c = rg.C1; c <= rg.C2 && c < Model.ColCount; c++)
            {
                if (Model.Columns[c].Width < 4) continue;
                if (done is not null && !done.Add((v, c))) continue;
                if (!GridFilter.TryNumber(CellText(m, c), out var d)) continue;
                sum += d; n++; if (d < mn) mn = d; if (d > mx) mx = d; if (fc < 0) fc = c;
            }
        }
        if (n < 2) { _selBadge.IsVisible = false; return; }
        var cls = FmtClass(fc);
        _selSum = sum; _selSumText = NumFmt.Of(sum, cls);
        _selText.Text = $"Tổng {_selSumText} · {n:#,0} ô";
        _selBadge.IsVisible = true;
    }

    private (int, int, int) _sumVer = (-1, -1, -1);
    private void ComputeSums()
    {
        var ver = (Model.Version, Model.Loads, Model.ColCount);
        if (!_sumDirty && ver == _sumVer) return;
        _sumDirty = false; _sumVer = ver;
        var rows = ShownRows;
        Func<int, int, bool>? skip = RowLocked is null || _checkCol < 0 ? null : (r, c) => c == _checkCol && IsRowLocked(r);   // 1.192
        _sumAll = GridTotals.Sum(Model, rows, SumCol, TotalsRowFilter, TotalsKeepRow, skip);
        _chkCount = 0;
        if (HasCheck)
        {
            _chkCount = rows.Count(IsChecked);
            _sumChk = _chkCount > 0 ? GridTotals.Sum(Model, rows, SumCol, r => IsChecked(r) && TotalsRowFilter?.Invoke(r) != false, TotalsKeepRow, skip) : Array.Empty<double?>();
        }
        else _sumChk = Array.Empty<double?>();
    }

    /// <summary>Dòng "Tổng" (và "Đã chọn") vẽ thẳng hàng với các cột của bảng, cuộn ngang theo bảng.</summary>
    private sealed class TotalsBar : Control
    {
        private readonly SheetGrid _g;
        private static readonly IBrush Bg = AppTheme.Brush("#F3F6FA");
        private static readonly IBrush ChkBg = AppTheme.Brush("#E6F0FC");
        private static readonly IPen Top = new Pen(AppTheme.Brush("#B9C3D0"), 1);
        private static readonly IPen Sep = new Pen(AppTheme.Brush("#DDE3EA"), 1);
        private static readonly IBrush Fg = AppTheme.Brush("#1A2433");
        private static readonly IBrush Mut = AppTheme.Brush("#5D6B78");
        private static readonly IBrush AccentFg = AppTheme.Brush("#1859AE");
        private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        private static readonly Typeface Norm = new(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);   // 1.167: chữ dữ liệu đậm thêm 1 chút (Inter Medium)
        public TotalsBar(SheetGrid g) { _g = g; ClipToBounds = true; }

        public void Update()
        {
            var g = _g;
            var show = g.ShowTotals && g.Model.ColCount > 0 && (g.Bounds.Height <= 0 || g.Bounds.Height >= HeadH + RowH * 5 + 30);
            if (show)
            {
                g.ComputeSums();
                show = g._sumAll.Any(x => x.HasValue) || g._status.Length > 0;
            }
            var h = show ? RowH * (g._chkCount > 0 ? 2 : 1) + 1 : 0;
            if (IsVisible != show) IsVisible = show;
            if (double.IsNaN(Height) || Math.Abs(Height - h) > 0.5) Height = h;
            InvalidateVisual();
        }

        public override void Render(DrawingContext dc)
        {
            var g = _g; var b = Bounds; if (b.Width <= 0 || b.Height <= 0) return;
            var rh = RowH; var rhw = g.RowHeadW;
            var lines = new List<(string Label, double?[] Sums, IBrush Bg, string Count)>
            {
                ("Tổng", g._sumAll, Bg, $"{g.VCount:#,0} dòng" + (g._status.Length > 0 ? " · " + g._status : "")),
            };
            if (g._chkCount > 0) lines.Add(("Đã chọn", g._sumChk, ChkBg, $"{g._chkCount:#,0} dòng"));
            for (var i = 0; i < lines.Count; i++)
            {
                var (label, sums, bg, cnt) = lines[i];
                var y = 1 + i * rh;
                dc.FillRectangle(bg, new Rect(0, y, b.Width, rh));
                Text(dc, label, Bold, i == 0 ? Fg : AccentFg, new Rect(6, y, rhw - 8, rh), left: true);
                using (dc.PushClip(new Rect(rhw, y, Math.Max(0, b.Width - rhw), rh)))
                {
                    var x = rhw - g.OffsetX; var cntDone = false; var spanEnd = double.MinValue;
                    for (var c = 0; c < g.Model.ColCount; c++)
                    {
                        var w = g.Model.Columns[c].Width;
                        if (x + w > rhw && x < b.Width)
                        {
                            if (c < sums.Length && sums[c] is { } v)
                                Text(dc, NumFmt.Of(v, g.FmtClass(c)), Bold, i == 0 ? Fg : AccentFg, new Rect(x + 4, y, w - 8, rh), left: false);
                            else if (!cntDone && w >= 60 && !(c < sums.Length && g.SumCol(c)))
                            {
                                // chữ đếm dòng (+ trạng thái) giãn qua các cột không có số cộng kế tiếp
                                var span = w;
                                for (var k = c + 1; k < g.Model.ColCount && !(k < sums.Length && sums[k].HasValue); k++) span += g.Model.Columns[k].Width;
                                if (g._status.Length == 0) span = w;
                                Text(dc, cnt, Norm, Mut, new Rect(x + 6, y, span - 10, rh), left: true); cntDone = true; spanEnd = x + span - 1;
                            }
                        }
                        else if (x + w <= rhw) { /* cột đã cuộn khuất bên trái */ }
                        x += w;
                        if (x < b.Width && x >= spanEnd) dc.DrawLine(Sep, new Point(x, y), new Point(x, y + rh));
                    }
                }
            }
            dc.DrawLine(Top, new Point(0, 0.5), new Point(b.Width, 0.5));
        }

        private static void Text(DrawingContext dc, string s, Typeface tf, IBrush fg, Rect r, bool left)
        {
            if (r.Width <= 4) return;
            var ft = new FormattedText(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 12.5, fg) { MaxTextWidth = r.Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            var x = left ? r.X : r.Right - ft.Width;
            dc.DrawText(ft, new Point(x, r.Y + (r.Height - ft.Height) / 2));
        }
    }

    // ------------------------------------------------------------------ bề mặt vẽ

    private sealed class GridSurface : Control
    {
        private readonly SheetGrid _g;
        private static readonly IBrush HeadBg = AppTheme.Brush("#EDF1F6");
        private static readonly IBrush HeadSelBg = AppTheme.Brush("#C3D8F5");   // 1.94: đậm hơn (người dùng: "không tô đen được")
        private static readonly IBrush SelBg = AppTheme.Brush("#CFE0F8");
        private static readonly IPen Line = new Pen(AppTheme.Brush("#DDE3EA"), 1);
        private static readonly IPen HeadLine = new Pen(AppTheme.Brush("#B9C3D0"), 1);
        private static readonly IPen SelPen = new Pen(AppTheme.Brush("#1F6FD6"), 2);
        private static readonly IBrush Text = AppTheme.Brush("#1A2433");
        private static readonly IBrush HeadText = AppTheme.Brush("#1A2433");
        private static readonly Typeface Face = new(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);   // 1.167: chữ dữ liệu trong ô đậm thêm 1 chút (Inter Medium); tiêu đề cột / dòng đậm giữ nguyên
        private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        private static readonly Typeface HeadFace = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);   // tiêu đề cột đậm, sẫm — dễ đọc (1.49)
        private static readonly IBrush OutFg = AppTheme.Brush("#1F6FD6");
        /// <summary>1.323: hộp + mũi tên đi ra (13 px) — dòng đã xuất.</summary>
        private static void DrawOutBox(DrawingContext dc, double x, double y)
        {
            var pen = new Pen(OutFg, 1.4) { LineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var box = new StreamGeometry();
            using (var c = box.Open())
            {
                c.BeginFigure(new Point(x + 8, y + 3), false);   // hộp hở bên phải-trên để mũi tên đi ra
                c.LineTo(new Point(x + 1, y + 3)); c.LineTo(new Point(x + 1, y + 12)); c.LineTo(new Point(x + 10, y + 12)); c.LineTo(new Point(x + 10, y + 9));
                c.EndFigure(false);
            }
            dc.DrawGeometry(null, pen, box);
            dc.DrawLine(pen, new Point(x + 5, y + 8), new Point(x + 12, y + 1));
            dc.DrawLine(pen, new Point(x + 8, y + 1), new Point(x + 12, y + 1));
            dc.DrawLine(pen, new Point(x + 12, y + 1), new Point(x + 12, y + 5));
        }
        private enum Drag { None, Cells, Rows, Cols, Resize, Fill, RowMove, RowResize }
        private int _moveFrom = -1, _moveTo = -1; private double _moveY0;
        private int _fillR = -1, _fillC = -1;
        /// <summary>1.285: hướng kéo ô vuông góc: 1 xuống · 2 lên · 3 phải · 4 trái (theo hướng kéo xa nhất), 0 = chưa ra khỏi vùng chọn.</summary>
        private (int dir, int to) FillTarget()
        {
            var s = _g.VSel;
            int dn = _fillR - s.R2, up = s.R1 - _fillR, rt = _fillC - s.C2, lf = s.C1 - _fillC;
            var best = Math.Max(Math.Max(dn, up), Math.Max(rt, lf));
            if (best <= 0) return (0, -1);
            return dn == best ? (1, _fillR) : up == best ? (2, _fillR) : rt == best ? (3, _fillC) : (4, _fillC);
        }
        /// <summary>1.247: chuột ở ô vuông góc dưới phải vùng chọn (kéo để điền xuống).</summary>
        private bool OnFillHandle(Point p)
        {
            if (_g.Model.ReadOnly || _g.Model.ColCount == 0 || _g.Extra.Count > 0) return false;
            var sel = _g.VSel; var m = _g.Model;
            var x2 = _g.ColX(sel.C2) + m.Columns[Math.Min(sel.C2, m.ColCount - 1)].Width; var y2 = _g.TopH + (sel.R2 - _g.TopRow + 1) * _g.RH;
            return Math.Abs(p.X - x2) <= 6 && Math.Abs(p.Y - y2) <= 6;
        }
        private Drag _drag;
        private int _headDown = -1; private bool _headMoved;   // bấm tiêu đề không kéo sang cột khác = sắp xếp (1.71)
        private int _resizeCol; private double _resizeStartX, _resizeStartW;
        private List<int> _resizeCols = new();   // 1.422: các cột cùng đổi bề rộng (đang bôi đen nguyên cột)
        private int _rowResizeK;                  // 1.422: kéo viền dưới của dòng thứ k (tính từ dòng đầu đang thấy, 1 = dòng đầu)

        public GridSurface(SheetGrid g) { _g = g; Cursor = Cursor.Default; }

        private static readonly IBrush Accent = AppTheme.Brush("#1F6FD6");
        private static readonly IBrush Muted = AppTheme.Brush("#5D6B78");
        private static readonly IBrush FilterOnBg = AppTheme.Brush("#E6F0FC");
        private static readonly Typeface Semi = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        internal const double DropW = 18;   // vùng nút ▾ ở mép phải tiêu đề cột

        // 1.412: bộ đệm chữ đã dàn (FormattedText) của ô — trước mỗi lần vẽ (cuộn, rê chuột, chọn ô) dàn lại chữ của MỌI ô đang thấy.
        // Khóa = chữ + kiểu chữ + bút màu (bút AppTheme đổi màu tại chỗ khi đổi giao diện nên vẫn đúng). Đầy thì xóa hết, dàn lại dần.
        private readonly Dictionary<(string, Typeface, IBrush), FormattedText> _ftCache = new();
        private const int FtCacheMax = 8000;
        private FormattedText CellText(string text, Typeface face, IBrush fg)
        {
            var k = (text, face, fg);
            if (_ftCache.TryGetValue(k, out var ft)) return ft;
            if (_ftCache.Count >= FtCacheMax) _ftCache.Clear();
            return _ftCache[k] = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 13, fg);
        }

        public override void Render(DrawingContext dc)
        {
            var m = _g.Model;
            var b = Bounds;
            var top = _g.TopH; var rh = _g.RH; var hh = SheetGrid.HeadH;
            dc.FillRectangle(AppTheme.Card, new Rect(b.Size));
            var rhw = _g.RowHeadW;
            var sel = _g.VSel;
            var vis = _g.VisibleRows + 1;
            var last = Math.Min(_g.TotalRows - 1, _g.TopRow + vis);
            var filtered = _g.IsFiltered;
            // cột đang thấy
            var cols = new List<(int c, double x, double w)>();
            double x = rhw - _g.OffsetX;
            for (var c = 0; c < m.ColCount; c++)
            {
                var w = m.Columns[c].Width;
                if (x + w > rhw && x < b.Width) cols.Add((c, x, w));
                x += w;
            }
            var right = Math.Min(b.Width, x);
            // ô
            using (dc.PushClip(new Rect(rhw, top, Math.Max(0, b.Width - rhw), Math.Max(0, b.Height - top))))
            {
                for (var r = _g.TopRow; r <= last; r++)
                {
                    var y = top + (r - _g.TopRow) * rh;
                    var mr = _g.ToModel(r);
                    foreach (var (c, cx, cw) in cols)
                    {
                        var rect = new Rect(cx, y, cw, rh);
                        var bg = _g.CellBackground?.Invoke(mr, c);
                        if (((sel.Contains(r, c) && !sel.Single) || _g.InExtra(r, c)) && !(r == _g.VR && c == _g.Col)) dc.FillRectangle(SelBg, rect);
                        else if (bg is not null) dc.FillRectangle(bg, rect);
                        var raw = m.Get(mr, c);
                        if (raw.Length == 0 && _g.Display is null) continue;
                        var shown = _g.ShowText(mr, c, raw);
                        if (shown.Length == 0) continue;
                        if (c == _g.SwitchCol) { using (dc.PushClip(rect)) DrawSwitch(dc, cx + (cw - 62) / 2, y + rh / 2, shown); continue; }
                        var nl = shown.IndexOfAny(new[] { '\r', '\n' });
                        if (nl >= 0) shown = shown[..nl] + " …";
                        var sf = _g.CellStyle?.Invoke(mr, c) ?? 0;
                        var face = sf == 0 ? (_g.RowBold?.Invoke(mr) == true ? HeadFace : Face)
                            : new Typeface(FontFamily.Default, (sf & 2) != 0 ? FontStyle.Italic : FontStyle.Normal, (sf & 1) != 0 || _g.RowBold?.Invoke(mr) == true ? FontWeight.Bold : FontWeight.Medium);
                        var fg = _g.CellForeground?.Invoke(mr, c) ?? Text;
                        var ft = (sf & 12) == 0 ? CellText(shown, face, fg) : new FormattedText(shown, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 13, fg);
                        if ((sf & 12) != 0)
                        {
                            var decos = new TextDecorationCollection();
                            if ((sf & 4) != 0) foreach (var d0 in TextDecorations.Underline) decos.Add(d0);
                            if ((sf & 8) != 0) foreach (var d0 in TextDecorations.Strikethrough) decos.Add(d0);
                            ft.SetTextDecorations(decos);
                        }
                        var num = m.Columns[c].Type == "number" || (m.Columns[c].Type == "text" && !_g.IsCodeColumn(c) && LooksNumber(raw));
                        var tx = m.Columns[c].Center ? cx + (cw - ft.Width) / 2 : num ? cx + cw - ft.Width - 6 : cx + 6;
                        using (dc.PushClip(rect.Deflate(new Thickness(2, 0))))
                            dc.DrawText(ft, new Point(Math.Max(cx + 4, tx), y + (rh - ft.Height) / 2));
                    }
                }
                // đường kẻ
                for (var r = _g.TopRow; r <= last + 1; r++)
                {
                    var y = top + (r - _g.TopRow) * rh + 0.5;
                    dc.DrawLine(Line, new Point(rhw, y), new Point(right, y));
                }
                foreach (var (_, cx, cw) in cols) dc.DrawLine(Line, new Point(cx + cw - 0.5, top), new Point(cx + cw - 0.5, b.Height));
                // khung vùng chọn
                if (m.ColCount > 0)
                {
                    var x1 = _g.ColX(sel.C1); var x2 = _g.ColX(sel.C2) + m.Columns[Math.Min(sel.C2, m.ColCount - 1)].Width;
                    var y1 = top + (sel.R1 - _g.TopRow) * rh; var y2 = top + (sel.R2 - _g.TopRow + 1) * rh;
                    foreach (var ex in _g.Extra)
                    {   // 1.272: khung các vùng đã chọn trước (Ctrl + bấm)
                        var ex1 = _g.ColX(ex.C1); var ex2 = _g.ColX(ex.C2) + m.Columns[Math.Min(ex.C2, m.ColCount - 1)].Width;
                        var ey1 = top + (ex.R1 - _g.TopRow) * rh; var ey2 = top + (ex.R2 - _g.TopRow + 1) * rh;
                        dc.DrawRectangle(null, SelPen, new Rect(ex1, ey1, ex2 - ex1, ey2 - ey1).Deflate(1));
                    }
                    dc.DrawRectangle(null, SelPen, new Rect(x1, y1, x2 - x1, y2 - y1).Deflate(1));
                    if (_g.Extra.Count == 0) dc.FillRectangle(SelPen.Brush!, new Rect(x2 - 4, y2 - 4, 6, 6));
                    if (_drag == Drag.Fill && FillTarget() is (var fdir, var fto) && fdir != 0)
                    {   // 1.247 / 1.285: khung nét đứt vùng sẽ điền (xuống / lên / phải / trái)
                        Rect fr;
                        if (fdir == 1) fr = new Rect(x1, y2, x2 - x1, Math.Max(0, top + (fto - _g.TopRow + 1) * rh - y2));
                        else if (fdir == 2) fr = new Rect(x1, top + (fto - _g.TopRow) * rh, x2 - x1, Math.Max(0, y1 - (top + (fto - _g.TopRow) * rh)));
                        else if (fdir == 3) fr = new Rect(x2, y1, Math.Max(0, _g.ColX(Math.Min(fto, m.ColCount - 1)) + m.Columns[Math.Min(fto, m.ColCount - 1)].Width - x2), y2 - y1);
                        else fr = new Rect(_g.ColX(Math.Max(0, fto)), y1, Math.Max(0, x1 - _g.ColX(Math.Max(0, fto))), y2 - y1);
                        dc.DrawRectangle(null, new Pen(SelPen.Brush, 1.5, new DashStyle(new double[] { 3, 2 }, 0)), fr.Deflate(1));
                    }
                }
            }
            // tiêu đề cột (+ nút ▾ lọc theo danh sách)
            dc.FillRectangle(HeadBg, new Rect(0, 0, b.Width, hh));
            using (dc.PushClip(new Rect(rhw, 0, Math.Max(0, b.Width - rhw), hh)))
                foreach (var (c, cx, cw) in cols)
                {
                    var f = _g.Filterable ? _g.FilterOf(c) : null;
                    var filterInHead = !_g.ShowFilterRow;   // 1.271: bảng thấp không có dòng tìm kiếm → nút lọc ▾ ở lại tiêu đề; còn lại tiêu đề = nút sắp xếp
                    var drop = _g.Filterable && cw >= 46 && (filterInHead || _g.Sortable);
                    if ((c >= sel.C1 && c <= sel.C2) || _g.Extra.Any(x => c >= x.C1 && c <= x.C2)) dc.FillRectangle(HeadSelBg, new Rect(cx, 0, cw, hh));
                    var avail = cw - (drop ? DropW : 0);
                    var sorted = c == _g.SortCol;
                    var head = m.Columns[c].Header;
                    var ft = new FormattedText(head, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HeadFace, 13, f is not null || sorted ? Accent : HeadText);
                    using (dc.PushClip(new Rect(cx + 2, 0, Math.Max(0, avail - 4), hh)))
                        dc.DrawText(ft, new Point(cx + Math.Max(4, (avail - ft.Width) / 2), (hh - ft.Height) / 2));
                    if (drop && !filterInHead)
                    {   // 1.271: nút sắp xếp A→Z: ▲ xanh = A→Z, ▼ xanh = Z→A, chưa xếp = 2 mũi tên mờ; bấm lần lượt A→Z → Z→A → bỏ
                        var gx = cx + cw - DropW + 4; var gy = hh / 2;
                        if (sorted)
                        {
                            dc.FillRectangle(FilterOnBg, new Rect(cx + cw - DropW, 4, DropW - 2, hh - 8));
                            var tri = new StreamGeometry();
                            using (var g = tri.Open())
                            {
                                if (_g.SortDesc) { g.BeginFigure(new Point(gx, gy - 2.5), true); g.LineTo(new Point(gx + 9, gy - 2.5)); g.LineTo(new Point(gx + 4.5, gy + 3.5)); }
                                else { g.BeginFigure(new Point(gx, gy + 2.5), true); g.LineTo(new Point(gx + 9, gy + 2.5)); g.LineTo(new Point(gx + 4.5, gy - 3.5)); }
                                g.EndFigure(true);
                            }
                            dc.DrawGeometry(Accent, null, tri);
                        }
                        else
                        {
                            var up = new StreamGeometry(); using (var g = up.Open()) { g.BeginFigure(new Point(gx + 1, gy - 1), true); g.LineTo(new Point(gx + 8, gy - 1)); g.LineTo(new Point(gx + 4.5, gy - 5)); g.EndFigure(true); }
                            var dn = new StreamGeometry(); using (var g = dn.Open()) { g.BeginFigure(new Point(gx + 1, gy + 1), true); g.LineTo(new Point(gx + 8, gy + 1)); g.LineTo(new Point(gx + 4.5, gy + 5)); g.EndFigure(true); }
                            using (dc.PushOpacity(0.55)) { dc.DrawGeometry(Muted, null, up); dc.DrawGeometry(Muted, null, dn); }
                        }
                    }
                    else if (drop)
                    {
                        var gx = cx + cw - DropW + 3; var gy = hh / 2;
                        if (f?.Allowed is not null)
                        {   // đang lọc theo danh sách: phễu xanh trên nền nhạt
                            dc.FillRectangle(FilterOnBg, new Rect(cx + cw - DropW, 4, DropW - 2, hh - 8));
                            var fun = new StreamGeometry();
                            using (var g = fun.Open()) { g.BeginFigure(new Point(gx, gy - 5), true); g.LineTo(new Point(gx + 11, gy - 5)); g.LineTo(new Point(gx + 7, gy)); g.LineTo(new Point(gx + 7, gy + 5)); g.LineTo(new Point(gx + 4, gy + 4)); g.LineTo(new Point(gx + 4, gy)); g.EndFigure(true); }
                            dc.DrawGeometry(Accent, null, fun);
                        }
                        else
                        {
                            var tri = new StreamGeometry();
                            using (var g = tri.Open()) { g.BeginFigure(new Point(gx + 1.5, gy - 2), true); g.LineTo(new Point(gx + 9.5, gy - 2)); g.LineTo(new Point(gx + 5.5, gy + 3)); g.EndFigure(true); }
                            dc.DrawGeometry(Muted, null, tri);
                        }
                    }
                    dc.DrawLine(HeadLine, new Point(cx + cw - 0.5, 0), new Point(cx + cw - 0.5, hh));
                }
            dc.DrawLine(HeadLine, new Point(0, hh - 0.5), new Point(b.Width, hh - 0.5));
            // dòng tìm kiếm riêng từng cột
            if (_g.ShowFilterRow)
            {
                dc.FillRectangle(AppTheme.Card, new Rect(0, hh, b.Width, SheetGrid.FilterH));
                using (dc.PushClip(new Rect(rhw, hh, Math.Max(0, b.Width - rhw), SheetGrid.FilterH)))
                    foreach (var (c, cx, cw) in cols)
                    {
                        if (cw < 24) continue;   // cột ẩn (rộng 0, giữ mã dòng) / quá hẹp: không có ô tìm
                        var q = _g.FilterOf(c)?.Text ?? "";
                        var cell = new Rect(cx, hh, cw, SheetGrid.FilterH);
                        var fbtn = _g.Filterable && cw >= 46;   // 1.271: nút lọc ▾ nằm ở mép phải ô tìm kiếm
                        if (q.Trim().Length > 0) dc.FillRectangle(FilterOnBg, cell);   // 1.391: tô nền TRƯỚC khi vẽ nút ▾ (trước đây tô sau → gõ chữ là mất nút lọc)
                        if (fbtn)
                        {
                            var fa = _g.FilterOf(c)?.Allowed is not null;
                            var bx = cx + cw - DropW + 3; var by = hh + SheetGrid.FilterH / 2;
                            if (fa)
                            {
                                dc.FillRectangle(FilterOnBg, new Rect(cx + cw - DropW, hh + 3, DropW - 2, SheetGrid.FilterH - 6));
                                var fun = new StreamGeometry();
                                using (var g = fun.Open()) { g.BeginFigure(new Point(bx, by - 5), true); g.LineTo(new Point(bx + 11, by - 5)); g.LineTo(new Point(bx + 7, by)); g.LineTo(new Point(bx + 7, by + 5)); g.LineTo(new Point(bx + 4, by + 4)); g.LineTo(new Point(bx + 4, by)); g.EndFigure(true); }
                                dc.DrawGeometry(Accent, null, fun);
                            }
                            else
                            {
                                var tri = new StreamGeometry();
                                using (var g = tri.Open()) { g.BeginFigure(new Point(bx + 1.5, by - 2), true); g.LineTo(new Point(bx + 9.5, by - 2)); g.LineTo(new Point(bx + 5.5, by + 3)); g.EndFigure(true); }
                                dc.DrawGeometry(Muted, null, tri);
                            }
                        }
                        var ix = cx + 7; var iy = hh + SheetGrid.FilterH / 2;
                        var lens = new Pen(q.Length > 0 ? Accent : Muted, 1.3);
                        dc.DrawEllipse(null, lens, new Point(ix + 3.5, iy - 1), 3.5, 3.5);
                        dc.DrawLine(lens, new Point(ix + 6, iy + 1.5), new Point(ix + 8.5, iy + 4));
                        var ft = q.Length > 0
                            ? new FormattedText(q, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Semi, 12.5, Accent)
                            : new FormattedText("Tìm…", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12, Muted) ;
                        using (dc.PushClip(new Rect(cx + 2, hh, Math.Max(0, cw - 4 - (fbtn ? DropW : 0)), SheetGrid.FilterH)))
                        {
                            if (q.Length == 0) using (dc.PushOpacity(0.7)) dc.DrawText(ft, new Point(ix + 14, iy - ft.Height / 2));
                            else dc.DrawText(ft, new Point(ix + 14, iy - ft.Height / 2));
                        }
                        dc.DrawLine(Line, new Point(cx + cw - 0.5, hh), new Point(cx + cw - 0.5, top));
                    }
                dc.DrawLine(HeadLine, new Point(0, top - 0.5), new Point(b.Width, top - 0.5));
            }
            // trạng thái trống: bảng chỉ đọc không có dòng nào / bộ lọc không còn dòng nào
            if (m.ColCount > 0 && _g.VCount == 0 && (filtered || (m.ReadOnly && !string.IsNullOrEmpty(_g.EmptyText))))
            {
                var msg = filtered ? "Không có dòng nào khớp bộ lọc — bấm chuột phải › Bỏ mọi bộ lọc." : _g.EmptyText!;
                var et = new FormattedText(msg, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 13, HeadText);
                dc.DrawText(et, new Point(Math.Max(rhw + 12, (b.Width - et.Width) / 2), top + 22));
            }
            // số dòng (số dòng dữ liệu gốc — khi lọc hiện chữ xanh như Excel)
            dc.FillRectangle(HeadBg, new Rect(0, hh, rhw, b.Height));
            using (dc.PushClip(new Rect(0, top, rhw, Math.Max(0, b.Height - top))))
                for (var r = _g.TopRow; r <= last; r++)
                {
                    var y = top + (r - _g.TopRow) * rh;
                    if ((r >= sel.R1 && r <= sel.R2) || _g.Extra.Any(x => r >= x.R1 && r <= x.R2)) dc.FillRectangle(HeadSelBg, new Rect(0, y, rhw, rh));
                    var mr = _g.ToModel(r);
                    var ft = new FormattedText((mr + 1).ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 11.5, filtered ? Accent : HeadText);
                    dc.DrawText(ft, new Point(_g.NumW - ft.Width - 6, y + (rh - ft.Height) / 2));
                    if (_g.RowMarkTip is { } rmt && mr < m.RowCount && rmt(mr) is not null) DrawOutBox(dc, 4, y + (rh - 13) / 2);
                    if (_g.HasCheck && mr < m.RowCount && !_g.IsRowLocked(mr)) DrawCheck(dc, new Point(_g.NumW + 5, y + (rh - 15) / 2), _g.IsChecked(mr));
                    dc.DrawLine(HeadLine, new Point(0, y + rh - 0.5), new Point(rhw, y + rh - 0.5));
                }
            if (_drag == Drag.RowMove && _moveTo >= 0)
            {   // 1.275: vạch xanh chỗ dòng sẽ rơi vào (kéo xuống → dưới dòng đích, kéo lên → trên dòng đích)
                var ly = top + (_moveTo - _g.TopRow + (_moveTo > _moveFrom ? 1 : 0)) * rh;
                dc.DrawLine(new Pen(SelPen.Brush, 3), new Point(0, ly), new Point(b.Width, ly));
            }
            if (_g.ShowFilterRow)
            {   // ô góc của dòng tìm kiếm: phễu (xanh khi đang lọc — bấm để bỏ mọi bộ lọc)
                var gx = rhw / 2 - 5.5; var gy = hh + SheetGrid.FilterH / 2;
                var fun = new StreamGeometry();
                using (var g = fun.Open()) { g.BeginFigure(new Point(gx, gy - 5), true); g.LineTo(new Point(gx + 11, gy - 5)); g.LineTo(new Point(gx + 7, gy)); g.LineTo(new Point(gx + 7, gy + 5)); g.LineTo(new Point(gx + 4, gy + 4)); g.LineTo(new Point(gx + 4, gy)); g.EndFigure(true); }
                if (filtered) { dc.FillRectangle(FilterOnBg, new Rect(1, hh + 1, rhw - 2, SheetGrid.FilterH - 2)); dc.DrawGeometry(Accent, null, fun); }
                else dc.DrawGeometry(null, new Pen(Muted, 1), fun);
                dc.DrawLine(HeadLine, new Point(0, top - 0.5), new Point(rhw, top - 0.5));
            }
            if (_g.CanEnlarge)
            {   // ô góc: nút ⤢ mở bảng ra cửa sổ lớn (hai mũi tên chéo)
                var cx = _g.NumW / 2; var cy = hh / 2; var pen = new Pen(Muted, 1.4) { LineCap = PenLineCap.Round };
                dc.DrawLine(pen, new Point(cx - 5, cy + 5), new Point(cx + 5, cy - 5));
                dc.DrawLine(pen, new Point(cx + 1, cy - 5), new Point(cx + 5, cy - 5)); dc.DrawLine(pen, new Point(cx + 5, cy - 5), new Point(cx + 5, cy - 1));
                dc.DrawLine(pen, new Point(cx - 5, cy + 1), new Point(cx - 5, cy + 5)); dc.DrawLine(pen, new Point(cx - 5, cy + 5), new Point(cx - 1, cy + 5));
            }
            if (_g.HasCheck)
            {   // ô tích tiêu đề = chọn / bỏ mọi dòng đang hiện
                dc.FillRectangle(HeadBg, new Rect(_g.NumW, 0, SheetGrid.CheckW, hh - 1));
                DrawCheck(dc, new Point(_g.NumW + 5, (hh - 15) / 2), _g.MasterState());
            }
            dc.DrawLine(HeadLine, new Point(rhw - 0.5, 0), new Point(rhw - 0.5, b.Height));
        }

        private static readonly IPen CheckPen = new Pen(AppTheme.Brush("#5D6B78"), 1.3);
        private static readonly IPen TickPen = new Pen(Brushes.White, 2) { LineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        private static readonly IBrush SwOn = AppTheme.Brush("#1E7B4A"), SwOff = AppTheme.Brush("#5D6B78");
        /// <summary>1.531: công tắc gạt 30 × 16 + chữ Mở / Tắt.</summary>
        private static void DrawSwitch(DrawingContext dc, double x, double cy, string text)
        {
            var on = text == SheetGrid.SwitchOn; var br = on ? SwOn : SwOff;
            using (dc.PushOpacity(on ? 1 : 0.6)) dc.DrawRectangle(br, null, new Rect(x, cy - 8, 30, 16), 8, 8);
            dc.DrawEllipse(Brushes.White, null, new Point(x + (on ? 22 : 8), cy), 6, 6);
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Semi, 12.5, br);
            dc.DrawText(ft, new Point(x + 37, cy - ft.Height / 2));
        }
        private static void DrawCheck(DrawingContext dc, Point at, bool? on)
        {
            var box = new Rect(at.X, at.Y, 15, 15);
            if (on == false) { dc.DrawRectangle(AppTheme.Card, CheckPen, box, 3, 3); return; }
            dc.DrawRectangle(Accent, null, box, 3, 3);
            if (on == true)
            {
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(new Point(at.X + 3.5, at.Y + 7.8), false); c.LineTo(new Point(at.X + 6.4, at.Y + 10.6)); c.LineTo(new Point(at.X + 11.6, at.Y + 4.6)); c.EndFigure(false); }
                dc.DrawGeometry(null, TickPen, g);
            }
            else dc.DrawLine(TickPen, new Point(at.X + 4, at.Y + 7.5), new Point(at.X + 11, at.Y + 7.5));
        }

        private static bool LooksNumber(string s) =>
            s.Length is > 0 and < 20 && (char.IsDigit(s[0]) || s[0] is '-' or '+') && double.TryParse(s.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && !(s.Length > 1 && s[0] == '0' && char.IsDigit(s[1])); // mã như 0123 giữ canh trái

        /// <summary>1.422: chuột ở viền dưới một dòng trong cột số dòng → số thứ tự k (≥ 1) của viền tính từ dòng đầu đang thấy; -1 nếu không.</summary>
        private int RowResizeHit(Point p)
        {
            if (p.X < 0 || p.X >= _g.NumW || p.Y < _g.TopH + 6) return -1;
            var y = p.Y - _g.TopH; var rh = _g.RH;
            var k = (int)Math.Round(y / rh);
            if (k < 1 || _g.TopRow + k > _g.TotalRows || Math.Abs(y - k * rh) > 3) return -1;
            return k;
        }

        private int ResizeHit(Point p)
        {
            if (p.Y > SheetGrid.HeadH) return -1;   // chỉ ở dòng tiêu đề (không ở dòng tìm kiếm)
            double x = _g.RowHeadW - _g.OffsetX;
            for (var c = 0; c < _g.Model.ColCount; c++)
            {
                x += _g.Model.Columns[c].Width;
                if (Math.Abs(p.X - x) <= 4) return c;
            }
            return -1;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var ctrlAdd = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta));
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {   // 1.272: Ctrl + bấm = giữ vùng đang chọn, thêm vùng mới (ô / dòng / cột) như Excel; bấm thường = bỏ các vùng cũ
                var pp = e.GetPosition(this); var inFilterRow = _g.ShowFilterRow && pp.Y >= SheetGrid.HeadH && pp.Y < _g.TopH;
                var (hr, hc) = _g.HitCell(pp);
                if (ctrlAdd && !inFilterRow && !(hr < 0 && hc < 0))
                {
                    if (_g.TryDeselect(hr, hc)) { e.Handled = true; return; }   // 1.273: Ctrl + bấm lại vào vùng đã chọn = bỏ riêng vùng đó
                    _g.AddCurrentToExtra();
                }
                else if (!ctrlAdd) _g.Extra.Clear();
            }
            _g.KeepExtra = ctrlAdd;
            try { PressCore(e); } finally { _g.KeepExtra = false; }
        }

        private void PressCore(PointerPressedEventArgs e)
        {
            Focus();
            var p = e.GetPosition(this);
            var props = e.GetCurrentPoint(this).Properties;
            var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (props.IsRightButtonPressed)
            {
                var (rr, cc) = _g.HitCell(p);
                if (rr >= 0 && cc >= 0 && !_g.VSel.Contains(rr, cc)) _g.SelectV(rr, cc);
                return;
            }
            if (!props.IsLeftButtonPressed) return;
            var rc = ResizeHit(p);
            if (rc >= 0 && e.ClickCount == 2)
            {   // 1.94: bấm đúp viền cột = vừa dữ liệu; 1.422: đang bôi đen nhiều cột nguyên cột (có cột này) → vừa dữ liệu cả các cột đó
                _drag = Drag.None; e.Pointer.Capture(null);
                var ws = _g.WholeSelectedCols();
                foreach (var fc in ws.Contains(rc) ? ws : new List<int> { rc }) _g.AutoFitColumn(fc);
                e.Handled = true; return;
            }
            var rk = rc < 0 ? RowResizeHit(p) : -1;
            if (rk > 0 && e.ClickCount == 2) { _drag = Drag.None; e.Pointer.Capture(null); _g.RowHeightOverride = double.NaN; _g.NoteRowHeightChanged(); e.Handled = true; return; }   // 1.422: bấm đúp viền dòng = cao mặc định
            if (rk > 0) { _drag = Drag.RowResize; _rowResizeK = rk; e.Pointer.Capture(this); e.Handled = true; return; }
            if (OnFillHandle(p)) { _drag = Drag.Fill; _fillR = _g.VSel.R2; _fillC = _g.VSel.C2; e.Pointer.Capture(this); e.Handled = true; return; }
            if (rc >= 0)
            {
                _drag = Drag.Resize; _resizeCol = rc; _resizeStartX = p.X; _resizeStartW = _g.Model.Columns[rc].Width;
                var ws = _g.WholeSelectedCols(); _resizeCols = ws.Contains(rc) ? ws : new List<int> { rc };
                e.Pointer.Capture(this); return;
            }
            var (r, c) = _g.HitCell(p);
            if (_g.ShowFilterRow && p.Y >= SheetGrid.HeadH && p.Y < _g.TopH)
            {   // dòng tìm kiếm: ô góc = bỏ mọi bộ lọc; ô cột = gõ chữ tìm
                if (c < 0) _g.ClearFilters();
                else if (_g.Filterable && _g.Model.Columns[c].Width >= 46 && p.X >= _g.ColX(c) + _g.Model.Columns[c].Width - DropW) _g.OpenFilterMenu(c);   // 1.271: nút lọc ▾ ở dòng tìm kiếm
                else _g.ShowFilterEditor(c);
                e.Handled = true; return;
            }
            if (_g.HasCheck && c < 0 && p.X >= _g.NumW)
            {
                if (r < 0 && p.Y < SheetGrid.HeadH) { var all = _g.ShownRows; _g.SetChecked(all, _g.MasterState() != true); e.Handled = true; return; }
                if (r >= 0) { var m = _g.ToModel(r); if (m < _g.Model.RowCount && !_g.IsRowLocked(m)) { _g.SelectV(r, _g.Col); _g.ToggleRows(new[] { m }); } e.Handled = true; return; }
            }
            if (r < 0 && c < 0 && _g.CanEnlarge && p.Y < SheetGrid.HeadH && p.X < _g.NumW) { e.Handled = true; _ = _g.OpenLarge(); return; }
            if (r < 0 && c < 0) { _g.SelectRangeV(new CellRange(0, 0, Math.Max(0, _g.VCount - 1), _g.Model.ColCount - 1)); return; }
            if (r < 0) // tiêu đề cột
            {
                if (_g.Filterable && c >= 0 && _g.Model.Columns[c].Width >= 46 && p.X >= _g.ColX(c) + _g.Model.Columns[c].Width - DropW)
                {   // 1.271: có dòng tìm kiếm → nút ở tiêu đề = sắp xếp (A→Z → Z→A → bỏ); bảng thấp (không có dòng tìm kiếm) → vẫn mở danh sách lọc
                    if (_g.ShowFilterRow) { if (_g.Sortable) _g.CycleSort(c); } else _g.OpenFilterMenu(c);
                    e.Handled = true; return;
                }
                _drag = Drag.Cols;
                _headDown = shift ? -1 : c; _headMoved = false;
                if (!shift) { _g.AnchorCol = c; }
                _g.VA = 0; _g.Col = c; _g.VR = Math.Max(0, _g.VCount - 1);
                _g.Redraw(); e.Pointer.Capture(this); return;
            }
            if (c < 0) // số dòng
            {
                _drag = Drag.Rows;
                if (_g.CanMoveRows && !shift && r >= 0 && r < _g.Model.RowCount) { _moveFrom = r; _moveTo = r; _moveY0 = p.Y; }   // 1.275: kéo số dòng = đổi chỗ dòng
                if (!shift) _g.VA = r;
                _g.AnchorCol = 0; _g.VR = r; _g.Col = _g.Model.ColCount - 1;
                _g.Redraw(); e.Pointer.Capture(this); return;
            }
            if (c == _g.SwitchCol && _g.SwitchClicked is { } sw)
            {   // 1.531: bấm công tắc — không chọn dòng (chọn dòng ở Danh sách trang = mở trang đó)
                var m = _g.ToModel(r); if (m < _g.Model.RowCount && r < _g.VCount && p.X < _g.ColX(_g.Model.ColCount) && _g.Model.Get(m, c).Length > 0) sw(m);
                e.Handled = true; return;
            }
            if (e.ClickCount == 2) { _g.SelectV(r, c); _g.BeginEdit(null, force: true); return; }   // 1.116: nhấn đúp mở cả ô khóa tạm
            _g.SelectV(r, c, shift);
            _drag = Drag.Cells;
            e.Pointer.Capture(this);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var p = e.GetPosition(this);
            if (_drag == Drag.None)
            {
                var onBig = _g.CanEnlarge && p.Y < SheetGrid.HeadH && p.X < _g.NumW;
                Cursor = OnFillHandle(p) ? new Cursor(StandardCursorType.Cross)
                    : ResizeHit(p) >= 0 ? new Cursor(StandardCursorType.SizeWestEast)
                    : RowResizeHit(p) > 0 ? new Cursor(StandardCursorType.SizeNorthSouth)
                    : onBig ? new Cursor(StandardCursorType.Hand)
                    : _g.CanMoveRows && p.X < _g.NumW && p.Y >= _g.TopH ? new Cursor(StandardCursorType.SizeAll)
                    : _g.ShowFilterRow && p.Y >= SheetGrid.HeadH && p.Y < _g.TopH ? new Cursor(StandardCursorType.Ibeam) : Cursor.Default;
                var tip = onBig ? "Mở bảng ra cửa sổ lớn (F11)" : null;
                if (tip is null && _g.CellTip is { } ct && p.Y >= _g.TopH && p.X >= _g.RowHeadW)
                {
                    var (vr, vc) = _g.HitCell(p);
                    if (vr >= 0 && vr < _g.TotalRows && vc >= 0) { var mr = _g.ToModel(vr); if (mr < _g.Model.RowCount) tip = ct(mr, vc); }
                }
                if (tip is null && _g.RowMarkTip is { } rmt && p.Y >= _g.TopH && p.X < _g.NumW)
                {
                    var (vr2, _) = _g.HitCell(new Point(_g.RowHeadW + 1, p.Y));
                    if (vr2 >= 0 && vr2 < _g.TotalRows) { var mr2 = _g.ToModel(vr2); if (mr2 < _g.Model.RowCount) tip = rmt(mr2); }
                }
                if (!Equals(ToolTip.GetTip(this), tip)) { ToolTip.SetTip(this, tip); ToolTip.SetIsOpen(this, tip is not null); }
                return;
            }
            if (_drag == Drag.Resize)
            {
                var nw = Math.Max(30, _resizeStartW + p.X - _resizeStartX);
                foreach (var rcol in _resizeCols) { _g.Model.Columns[rcol].Width = nw; _g.MarkManualCol(rcol); }   // 1.218: cột người dùng tự kéo thì không tự giãn nữa; 1.422: cả các cột đang bôi đen
                _g.UpdateScrollPublic(); _g.Redraw(); return;
            }
            if (_drag == Drag.RowResize)
            {   // 1.422: viền dưới dòng thứ k đi theo chuột → mọi dòng cùng cao (y - đầu bảng) / k
                _g.RowHeightOverride = Math.Clamp((p.Y - _g.TopH) / _rowResizeK, MinRowH, MaxRowH);
                return;
            }
            // tự cuộn khi kéo ra mép
            if (p.Y > Bounds.Height - 4) _g.TopRow = Math.Min(_g.TopRow + 1, Math.Max(0, _g.TotalRows - _g.VisibleRows));
            if (p.Y < _g.TopH && _drag != Drag.Cols) _g.TopRow = Math.Max(0, _g.TopRow - 1);
            var (r, c) = _g.HitCell(new Point(Math.Max(p.X, _g.RowHeadW + 1), Math.Max(p.Y, _g.TopH + 1)));
            if (_drag == Drag.Rows && _moveFrom >= 0 && Math.Abs(p.Y - _moveY0) > 5) { _drag = Drag.RowMove; _g.VA = _moveFrom; _g.VR = _moveFrom; Cursor = new Cursor(StandardCursorType.SizeAll); }
            if (_drag == Drag.RowMove)
            {
                _moveTo = Math.Clamp(r < 0 ? 0 : r, 0, Math.Max(0, _g.Model.RowCount - 1));
                _g.UpdateScrollPublic(); _g.Redraw(); return;
            }
            switch (_drag)
            {
                case Drag.Cells: _g.VR = Math.Max(0, r); _g.Col = Math.Max(0, c); break;
                case Drag.Cols: if (c != _headDown) _headMoved = true; _g.Col = Math.Max(0, c); break;
                case Drag.Rows: _g.VR = Math.Max(0, r); break;
                case Drag.Fill: _fillR = Math.Max(0, r); _fillC = Math.Max(0, c); break;
            }
            _g.UpdateScrollPublic();
            _g.Redraw();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_drag == Drag.RowResize) _g.NoteRowHeightChanged();   // 1.542: thả chuột sau khi kéo viền dòng
            _headDown = -1;   // 1.94: bấm tiêu đề = bôi đen cả cột (không sắp xếp — sắp xếp ở nút ▾ / chuột phải)
            if (_drag is Drag.Cells && e.InitialPressMouseButton == MouseButton.Left && _g.RowClicked is { } rc)
            {   // 1.82: bấm chuột trái vào 1 dòng dữ liệu (dòng nhóm tháng ở danh sách phiếu xuất → mở / thu)
                var p = e.GetPosition(this); var (hr, _) = _g.HitCell(p);
                if (p.Y >= _g.TopH && hr >= 0 && hr < _g.VCount && hr == _g.VR) rc(_g.ToModel(hr));
            }
            if (_drag == Drag.RowMove)
            {   // 1.275: thả → đổi chỗ dòng
                var (from, to) = (_moveFrom, _moveTo);
                _drag = Drag.None; _moveFrom = _moveTo = -1; e.Pointer.Capture(null); Cursor = Cursor.Default;
                _g.MoveRowTo(from, to); _g.SelectionChanged?.Invoke(); _g.Redraw();
                return;
            }
            _moveFrom = _moveTo = -1;
            if (_drag is Drag.Cells or Drag.Rows or Drag.Cols) _g.SelectionChanged?.Invoke();
            if (_drag is Drag.Fill) { var (fd, ft) = FillTarget(); _drag = Drag.None; _fillR = _fillC = -1; e.Pointer.Capture(null); _g.FillTo(fd, ft); return; }
            _drag = Drag.None;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            var (top0, off0) = (_g.TopRow, _g.OffsetX);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
                _g.OffsetX = Math.Max(0, _g.OffsetX - (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * 60);
            else
                _g.TopRow = Math.Clamp(_g.TopRow - (int)Math.Round(e.Delta.Y * 3), 0, Math.Max(0, _g.TotalRows - _g.VisibleRows + 1));
            _g.UpdateScrollPublic();
            _g.Redraw();
            // 1.85: bảng đã cuộn thì giữ sự kiện; hết chỗ cuộn (đầu / cuối bảng) thì để trang (FillScroll) cuộn tiếp
            if (_g.TopRow != top0 || Math.Abs(_g.OffsetX - off0) > 0.5) e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled) _g.OnKey(e); }
        protected override void OnTextInput(TextInputEventArgs e) { base.OnTextInput(e); if (e.Text is { } t) { _g.OnText(t); e.Handled = true; } }
    }

    internal void UpdateScrollPublic() => UpdateScroll();
}
