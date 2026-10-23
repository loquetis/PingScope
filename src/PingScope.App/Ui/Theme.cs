using System.Data;
using System.Reflection;

namespace PingScope;

internal static class UiTheme
{
    public static readonly Color Navy = Color.FromArgb(11, 31, 51);
    public static readonly Color Teal = Color.FromArgb(13, 148, 136);
    public static readonly Color TealDark = Color.FromArgb(15, 118, 110);
    public static readonly Color TealDeep = Color.FromArgb(17, 94, 89);
    public static readonly Color Tagline = Color.FromArgb(186, 230, 220);
    public static readonly Color Page = Color.FromArgb(241, 245, 249);
    public static readonly Color Ink = Color.FromArgb(15, 23, 42);
    public static readonly Color Muted = Color.FromArgb(71, 85, 105);
    public static readonly Color Line = Color.FromArgb(203, 213, 225);
    public static readonly Color Header = Color.FromArgb(226, 232, 240);
    public static readonly Color Alt = Color.FromArgb(248, 250, 252);
    public static readonly Color UpBack = Color.FromArgb(209, 250, 229);
    public static readonly Color UpFore = Color.FromArgb(6, 95, 70);
    public static readonly Color DownBack = Color.FromArgb(254, 226, 226);
    public static readonly Color DownFore = Color.FromArgb(153, 27, 27);
    public static readonly Color WarnBack = Color.FromArgb(254, 243, 199);
    public static readonly Color WarnFore = Color.FromArgb(146, 64, 14);
    public static readonly Color Select = Color.FromArgb(204, 251, 241);
    public static readonly Color BannerBack = Color.FromArgb(255, 247, 237);
    public static readonly Color BannerInk = Color.FromArgb(154, 52, 18);

    public static readonly Font Ui = Create(9f, FontStyle.Regular, false);
    public static readonly Font UiBold = Create(9f, FontStyle.Bold, false);
    public static readonly Font Title = Create(18f, FontStyle.Bold, false);
    public static readonly Font Tag = Create(10f, FontStyle.Regular, false);
    public static readonly Font Mono = Create(10f, FontStyle.Regular, true);

    private static Font Create(float size, FontStyle style, bool mono)
    {
        var names = mono
            ? new[] { "Cascadia Mono", "Consolas", "Liberation Mono", "DejaVu Sans Mono", "Courier New" }
            : new[] { "Segoe UI", "Liberation Sans", "DejaVu Sans", "Tahoma", "Arial" };
        foreach (var name in names)
        {
            try
            {
                var font = new Font(name, size, style, GraphicsUnit.Point);
                if (font.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return font;
                font.Dispose();
            }
            catch (ArgumentException)
            {
                // Try the next installed family.
            }
        }

        return new Font(mono ? FontFamily.GenericMonospace : FontFamily.GenericSansSerif, size, style, GraphicsUnit.Point);
    }
}

internal static class AppImages
{
    public static Icon Icon { get; } = Load();

    private static Icon Load()
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PingScope.pingscope.ico");
        if (stream is null)
            return SystemIcons.Application;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        return new Icon(copy);
    }
}

internal static class UiFactory
{
    public static Button Primary(string text) => Button(text, UiTheme.Teal, Color.White, Color.Empty, 0);

    public static Button Secondary(string text) => Button(text, Color.White, UiTheme.TealDark, UiTheme.Teal, 1);

    public static Button Quiet(string text)
    {
        var button = Button(text, Color.White, UiTheme.Ink, UiTheme.Line, 1);
        return button;
    }

    public static Label Caption(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = UiTheme.Ink,
            Margin = new Padding(0, 8, 6, 0),
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    public static TextBox Box(int width, string placeholder)
    {
        return new TextBox
        {
            Width = width,
            PlaceholderText = placeholder,
            Margin = new Padding(0, 4, 0, 0)
        };
    }

    public static NumericUpDown Number(int min, int max, int value, int width)
    {
        return new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Width = width,
            Margin = new Padding(0, 4, 0, 0),
            ThousandsSeparator = true
        };
    }

    public static Control Pair(string label, Control input)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(2, 2, 10, 2),
            Padding = new Padding(0),
            BackColor = Color.Transparent
        };
        flow.Controls.Add(Caption(label));
        flow.Controls.Add(input);
        return flow;
    }

    public static CheckBox Check(string text, bool value = false)
    {
        return new CheckBox
        {
            Text = text,
            AutoSize = true,
            Checked = value,
            Margin = new Padding(8, 8, 8, 4),
            ForeColor = UiTheme.Ink
        };
    }

    private static Button Button(string text, Color back, Color fore, Color border, int borderSize)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(4, 4, 4, 4),
            MinimumSize = new Size(0, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = borderSize;
        button.FlatAppearance.BorderColor = borderSize == 0 ? back : border;
        button.FlatAppearance.MouseOverBackColor = back == UiTheme.Teal ? UiTheme.TealDark : Color.FromArgb(240, 253, 250);
        button.FlatAppearance.MouseDownBackColor = back == UiTheme.Teal ? UiTheme.TealDeep : UiTheme.Select;
        return button;
    }
}

internal enum ColumnFit
{
    /// <summary>Header and cell text, and no share of leftover width.</summary>
    Compact,

    /// <summary>Content width, then leftover width. Shrinks only down to its floor.</summary>
    Grow
}

internal static class GridStyler
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGridView, GridState> States = new();

    public static void Apply(DataGridView grid)
    {
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.ReadOnly = true;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersVisible = true;
        grid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.Header;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.Ink;
        grid.ColumnHeadersDefaultCellStyle.Font = UiTheme.UiBold;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 2, 8, 2);
        grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.DefaultCellStyle.Font = UiTheme.Ui;
        grid.DefaultCellStyle.ForeColor = UiTheme.Ink;
        grid.DefaultCellStyle.BackColor = Color.White;
        grid.DefaultCellStyle.SelectionBackColor = UiTheme.Select;
        grid.DefaultCellStyle.SelectionForeColor = UiTheme.Ink;
        grid.DefaultCellStyle.Padding = new Padding(6, 2, 6, 2);
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
        grid.DefaultCellStyle.NullValue = "—";
        grid.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.Alt;
        grid.GridColor = UiTheme.Line;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        grid.ScrollBars = ScrollBars.Both;
        grid.ShowCellToolTips = true;
        EnsureChrome(grid);
        grid.CellPainting += PaintHeader;
        grid.CellToolTipTextNeeded += ShowFullText;
        grid.SizeChanged += (_, _) => Queue(grid);
        grid.DataBindingComplete += (_, _) => Queue(grid);
        grid.RowsAdded += (_, _) => Queue(grid);
        grid.RowsRemoved += (_, _) => Queue(grid);
        grid.ColumnAdded += (_, _) => Queue(grid);
        grid.Sorted += (_, _) => Queue(grid);
        grid.HandleCreated += (_, _) => Queue(grid);
        try
        {
            typeof(DataGridView).InvokeMember(
                "DoubleBuffered",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.SetProperty,
                null,
                grid,
                new object[] { true });
        }
        catch (MissingMethodException)
        {
            // Double buffering is optional.
        }
    }

    public static void Bind(
        DataGridView grid,
        string name,
        ColumnFit fit,
        DataGridViewContentAlignment alignment,
        bool sortable = true,
        int preferred = 0,
        int floor = 0)
    {
        if (!grid.Columns.Contains(name))
            return;
        var column = grid.Columns[name];
        if (string.IsNullOrEmpty(column.HeaderText))
            column.HeaderText = name;
        column.Tag = new ColumnPlan(fit, preferred, floor);
        column.SortMode = sortable ? DataGridViewColumnSortMode.Automatic : DataGridViewColumnSortMode.NotSortable;
        column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        column.DefaultCellStyle.Alignment = alignment;
        column.HeaderCell.Style.Alignment = alignment;
        column.HeaderCell.Style.WrapMode = DataGridViewTriState.False;
        column.HeaderCell.Style.Font = UiTheme.UiBold;
        column.HeaderCell.Style.ForeColor = UiTheme.Ink;
        column.HeaderCell.Style.BackColor = UiTheme.Header;
        column.HeaderCell.Style.Padding = new Padding(8, 2, 8, 2);
    }

    public static void Fit(DataGridView grid)
    {
        EnsureChrome(grid);
        Reflow(grid);
    }

    public static Control Present(DataGridView grid)
    {
        grid.ColumnHeadersVisible = false;
        grid.Dock = DockStyle.None;
        grid.Margin = new Padding(0);
        return new GridFrame(grid);
    }

    public static void EnsureChrome(DataGridView grid)
    {
        // Names are drawn by GridHeaderBar. The native header row stays collapsed.
        if (grid.ColumnHeadersVisible)
            grid.ColumnHeadersVisible = false;
        if (grid.ColumnHeadersHeightSizeMode != DataGridViewColumnHeadersHeightSizeMode.DisableResizing)
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        if (grid.ColumnHeadersHeight != 4)
            grid.ColumnHeadersHeight = 4;
        var cellFont = grid.DefaultCellStyle.Font ?? UiTheme.Ui;
        var rowHeight = Math.Max(32, cellFont.Height + 16);
        grid.RowTemplate.Height = rowHeight;
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (!row.IsNewRow && row.Height != rowHeight)
                row.Height = rowHeight;
        }
    }

    private static void Queue(DataGridView grid)
    {
        if (grid.IsDisposed)
            return;
        var state = States.GetOrCreateValue(grid);
        if (state.Queued)
            return;
        state.Queued = true;
        void Flush()
        {
            state.Queued = false;
            Reflow(grid);
        }

        if (!grid.IsHandleCreated)
        {
            void Created(object? sender, EventArgs e)
            {
                grid.HandleCreated -= Created;
                Flush();
            }

            grid.HandleCreated += Created;
            return;
        }

        try
        {
            grid.BeginInvoke((System.Windows.Forms.MethodInvoker)Flush);
        }
        catch (InvalidOperationException)
        {
            state.Queued = false;
        }
    }

    public static void Reflow(DataGridView grid)
    {
        if (grid.IsDisposed || grid.Columns.Count == 0)
            return;
        var state = States.GetOrCreateValue(grid);
        if (state.InReflow)
        {
            state.Again = true;
            return;
        }

        state.InReflow = true;
        try
        {
            do
            {
                state.Again = false;
                EnsureChrome(grid);
                ApplyWidths(grid);
            }
            while (state.Again);
        }
        finally
        {
            state.InReflow = false;
        }
    }

    private static void ApplyWidths(DataGridView grid)
    {
        var columns = grid.Columns.Cast<DataGridViewColumn>().Where(column => column.Visible).ToList();
        if (columns.Count == 0)
            return;
        var natural = new int[columns.Count];
        var floor = new int[columns.Count];
        var grow = new bool[columns.Count];
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var plan = column.Tag as ColumnPlan ?? new ColumnPlan(ColumnFit.Compact, 0, 0);
            var headerWidth = Measure(HeaderText(column), column.HeaderCell.Style.Font ?? UiTheme.UiBold, true);
            var contentWidth = ContentWidth(grid, column);
            var painted = PaintedWidth(grid, column);
            natural[i] = Math.Max(headerWidth, Math.Max(contentWidth, Math.Max(painted, plan.Preferred)));
            grow[i] = plan.Fit == ColumnFit.Grow;
            floor[i] = plan.Fit == ColumnFit.Grow && plan.Floor > 0
                ? Math.Max(headerWidth, plan.Floor)
                : natural[i];
            if (floor[i] > natural[i])
                natural[i] = floor[i];
        }

        var widths = (int[])natural.Clone();
        var available = AvailableWidth(grid);
        var used = widths.Sum();
        if (available > used)
        {
            var extra = available - used;
            var growWidth = 0;
            for (var i = 0; i < widths.Length; i++)
            {
                if (grow[i])
                    growWidth += Math.Max(1, natural[i]);
            }

            if (growWidth > 0)
            {
                var given = 0;
                var last = -1;
                for (var i = 0; i < widths.Length; i++)
                {
                    if (!grow[i])
                        continue;
                    last = i;
                    var share = extra * Math.Max(1, natural[i]) / growWidth;
                    widths[i] += share;
                    given += share;
                }

                if (last >= 0)
                    widths[last] += extra - given;
            }
        }
        else if (available > 0 && available < used)
        {
            var overflow = used - available;
            var shrinkable = 0;
            for (var i = 0; i < widths.Length; i++)
            {
                if (grow[i])
                    shrinkable += Math.Max(0, natural[i] - floor[i]);
            }

            var shrink = Math.Min(overflow, shrinkable);
            if (shrink > 0 && shrinkable > 0)
            {
                var removed = 0;
                var last = -1;
                for (var i = 0; i < widths.Length; i++)
                {
                    if (!grow[i] || natural[i] <= floor[i])
                        continue;
                    last = i;
                    var piece = shrink * (natural[i] - floor[i]) / shrinkable;
                    widths[i] -= piece;
                    removed += piece;
                }

                if (last >= 0)
                    widths[last] -= shrink - removed;
            }
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var width = Math.Max(widths[i], floor[i]);
            var column = columns[i];
            if (column.MinimumWidth > width)
                column.MinimumWidth = width;
            if (column.Width != width)
                column.Width = width;
            if (column.MinimumWidth != Math.Min(floor[i], column.Width))
                column.MinimumWidth = Math.Min(floor[i], column.Width);
        }
    }

    private static int PaintedWidth(DataGridView grid, DataGridViewColumn column)
    {
        if (grid.Rows.Count == 0 && string.IsNullOrEmpty(HeaderText(column)))
            return 0;
        try
        {
            return column.GetPreferredWidth(DataGridViewAutoSizeColumnMode.AllCells, true);
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static int AvailableWidth(DataGridView grid)
    {
        var width = grid.ClientSize.Width;
        if (width <= 0)
            return 0;
        var body = grid.ColumnHeadersHeight;
        foreach (DataGridViewRow row in grid.Rows)
            body += row.Height;
        if (body > grid.ClientSize.Height)
            width -= SystemInformation.VerticalScrollBarWidth;
        return Math.Max(0, width - 2);
    }

    private static int ContentWidth(DataGridView grid, DataGridViewColumn column)
    {
        var font = grid.DefaultCellStyle.Font ?? UiTheme.Ui;
        var width = 0;
        var seen = 0;
        if (grid.DataSource is DataTable table && table.Columns.Contains(column.Name))
        {
            foreach (DataRow row in table.Rows)
            {
                var text = FormatRaw(column.Name, row[column.Name]);
                if (text.Length == 0 || text == "—")
                    continue;
                width = Math.Max(width, Measure(text, font, false));
                if (++seen >= 500)
                    break;
            }

            return width;
        }

        for (var i = 0; i < grid.Rows.Count && seen < 500; i++)
        {
            var row = grid.Rows[i];
            if (row.IsNewRow)
                continue;
            var text = FormatRaw(column.Name, row.Cells[column.Index].Value);
            if (text.Length == 0 || text == "—")
                continue;
            width = Math.Max(width, Measure(text, font, false));
            seen++;
        }

        return width;
    }

    private static string FormatRaw(string column, object? value)
    {
        if (value is null || value is DBNull)
            return "";
        if (value is double number)
        {
            var text = number.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
            return column == "Loss %" ? text + "%" : text;
        }

        if (value is DateTime when)
            return when.ToString("MM-dd HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);
        return Convert.ToString(value, System.Globalization.CultureInfo.CurrentCulture) ?? "";
    }

    private static string HeaderText(DataGridViewColumn column)
        => string.IsNullOrEmpty(column.HeaderText) ? column.Name : column.HeaderText;

    private static int Measure(string text, Font font, bool header)
    {
        var size = TextRenderer.MeasureText(text, font);
        return size.Width + (header ? 22 : 16);
    }

    private static void PaintHeader(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex != -1 || e.ColumnIndex < 0 || sender is not DataGridView grid)
            return;
        var column = grid.Columns[e.ColumnIndex];
        var bounds = e.CellBounds;
        var back = column.HeaderCell.Style.BackColor.IsEmpty ? UiTheme.Header : column.HeaderCell.Style.BackColor;
        var fore = column.HeaderCell.Style.ForeColor.IsEmpty ? UiTheme.Ink : column.HeaderCell.Style.ForeColor;
        var font = column.HeaderCell.Style.Font ?? grid.ColumnHeadersDefaultCellStyle.Font ?? UiTheme.UiBold;
        using (var brush = new SolidBrush(back))
            e.Graphics!.FillRectangle(brush, bounds);
        using (var pen = new Pen(UiTheme.Line))
        {
            e.Graphics.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
            e.Graphics.DrawLine(pen, bounds.Right - 1, bounds.Top + 4, bounds.Right - 1, bounds.Bottom - 4);
        }

        var sorted = column.HeaderCell.SortGlyphDirection != SortOrder.None;
        var glyph = sorted ? 16 : 0;
        var align = column.HeaderCell.Style.Alignment;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        flags |= align is DataGridViewContentAlignment.MiddleRight or DataGridViewContentAlignment.TopRight or DataGridViewContentAlignment.BottomRight
            ? TextFormatFlags.Right
            : align is DataGridViewContentAlignment.MiddleCenter or DataGridViewContentAlignment.TopCenter or DataGridViewContentAlignment.BottomCenter
                ? TextFormatFlags.HorizontalCenter
                : TextFormatFlags.Left;
        var textRect = new Rectangle(bounds.X + 8, bounds.Y, Math.Max(0, bounds.Width - 16 - glyph), bounds.Height);
        TextRenderer.DrawText(e.Graphics, HeaderText(column), font, textRect, fore, flags);
        if (sorted)
        {
            var mark = column.HeaderCell.SortGlyphDirection == SortOrder.Ascending ? "▲" : "▼";
            var glyphRect = new Rectangle(bounds.Right - 18, bounds.Y, 14, bounds.Height);
            TextRenderer.DrawText(e.Graphics, mark, font, glyphRect, UiTheme.TealDark, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }

        e.Handled = true;
    }

    private static void ShowFullText(object? sender, DataGridViewCellToolTipTextNeededEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || sender is not DataGridView grid)
            return;
        if (grid.Columns[e.ColumnIndex].Name == "Trend")
            return;
        var text = FormatRaw(grid.Columns[e.ColumnIndex].Name, grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value);
        if (text.Length == 0 || text == "—")
            return;
        e.ToolTipText = text;
    }

    private sealed class GridState
    {
        public bool InReflow;
        public bool Again;
        public bool Queued;
    }

    private sealed record ColumnPlan(ColumnFit Fit, int Preferred, int Floor);
}

internal static class SparklinePainter
{
    public static void Paint(Graphics graphics, Rectangle bounds, IReadOnlyList<long?>? samples)
    {
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var inner = Rectangle.Inflate(bounds, -8, -7);
        if (inner.Width < 8 || inner.Height < 8 || samples is null || samples.Count == 0)
            return;

        long max = 1;
        foreach (var sample in samples)
        {
            if (sample is long value && value > max)
                max = value;
        }

        using var baseline = new Pen(UiTheme.Line);
        graphics.DrawLine(baseline, inner.Left, inner.Bottom, inner.Right, inner.Bottom);
        var step = samples.Count == 1 ? 0 : (inner.Width - 1) / (float)(samples.Count - 1);
        using var pen = new Pen(UiTheme.Teal, 1.7f);
        using var miss = new SolidBrush(Color.FromArgb(220, 38, 38));
        using var dot = new SolidBrush(UiTheme.Teal);
        PointF? previous = null;
        for (var i = 0; i < samples.Count; i++)
        {
            var x = inner.Left + (i * step);
            if (samples[i] is not long rtt)
            {
                graphics.FillEllipse(miss, x - 1.6f, inner.Top + 1, 3.2f, 3.2f);
                previous = null;
                continue;
            }

            var y = inner.Bottom - (float)(rtt / (double)max) * (inner.Height - 3);
            var point = new PointF(x, y);
            if (previous is PointF from)
                graphics.DrawLine(pen, from, point);
            else
                graphics.FillEllipse(dot, point.X - 1.2f, point.Y - 1.2f, 2.4f, 2.4f);
            previous = point;
        }
    }
}

internal sealed class GridFrame : Panel
{
    private readonly GridHeaderBar _header;
    private readonly DataGridView _grid;
    private bool _laying;

    public GridFrame(DataGridView grid)
    {
        _grid = grid;
        _header = new GridHeaderBar(grid) { Margin = new Padding(0) };
        Margin = new Padding(0);
        Padding = new Padding(0);
        BackColor = Color.White;
        Controls.Add(grid);
        Controls.Add(_header);
        _header.BringToFront();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        PlaceChildren();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        PlaceChildren();
    }

    private void PlaceChildren()
    {
        if (_laying)
            return;
        _laying = true;
        try
        {
            var height = Math.Max(34, _header.BarHeight);
            var width = ClientSize.Width;
            _header.SetBounds(0, 0, Math.Max(0, width), height);
            _grid.ColumnHeadersVisible = false;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            if (_grid.ColumnHeadersHeight != 4)
                _grid.ColumnHeadersHeight = 4;
            _grid.SetBounds(0, height, Math.Max(0, width), Math.Max(0, ClientSize.Height - height));
            _header.BringToFront();
        }
        finally
        {
            _laying = false;
        }
    }
}

internal sealed class GridHeaderBar : Control
{
    private readonly DataGridView _grid;
    private int _hover = -1;

    public GridHeaderBar(DataGridView grid)
    {
        _grid = grid;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = UiTheme.UiBold;
        ForeColor = UiTheme.Ink;
        BackColor = UiTheme.Header;
        TabStop = false;
        Height = BarHeight;
        Cursor = Cursors.Default;
        _grid.ColumnWidthChanged += (_, _) => Invalidate();
        _grid.ColumnDisplayIndexChanged += (_, _) => Invalidate();
        _grid.Scroll += (_, _) => Invalidate();
        _grid.Sorted += (_, _) => Invalidate();
        _grid.DataBindingComplete += (_, _) => Invalidate();
    }

    public int BarHeight => Math.Max(34, Font.Height + 16);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Height = BarHeight;
        Parent?.PerformLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.Clear(UiTheme.Header);
        using (var accent = new Pen(UiTheme.Teal, 2f))
            graphics.DrawLine(accent, 0, Height - 1, Width, Height - 1);
        var x = -_grid.HorizontalScrollingOffset;
        foreach (var column in Ordered())
        {
            var rect = new Rectangle(x, 0, column.Width, Math.Max(0, Height - 2));
            if (rect.Right > 0 && rect.Left < Width)
                PaintColumn(graphics, column, rect);
            x += column.Width;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = Hit(e.X);
        if (index == _hover)
            return;
        _hover = index;
        Cursor = index >= 0 && _grid.Columns[index].SortMode != DataGridViewColumnSortMode.NotSortable ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        var index = Hit(e.X);
        if (index < 0)
            return;
        var column = _grid.Columns[index];
        if (column.SortMode == DataGridViewColumnSortMode.NotSortable)
            return;
        var descending = _grid.SortedColumn == column && _grid.SortOrder != SortOrder.Descending;
        _grid.Sort(column, descending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending);
        Invalidate();
    }

    private void PaintColumn(Graphics graphics, DataGridViewColumn column, Rectangle rect)
    {
        if (column.Index == _hover)
        {
            using var hover = new SolidBrush(Color.FromArgb(214, 224, 234));
            graphics.FillRectangle(hover, rect);
        }

        using var line = new Pen(UiTheme.Line);
        graphics.DrawLine(line, rect.Right - 1, 6, rect.Right - 1, rect.Bottom - 6);
        var sorted = column.HeaderCell.SortGlyphDirection != SortOrder.None;
        var align = column.HeaderCell.Style.Alignment;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        flags |= align is DataGridViewContentAlignment.MiddleRight or DataGridViewContentAlignment.TopRight or DataGridViewContentAlignment.BottomRight
            ? TextFormatFlags.Right
            : align is DataGridViewContentAlignment.MiddleCenter or DataGridViewContentAlignment.TopCenter or DataGridViewContentAlignment.BottomCenter
                ? TextFormatFlags.HorizontalCenter
                : TextFormatFlags.Left;
        var textRect = new Rectangle(rect.X + 8, rect.Y, Math.Max(0, rect.Width - 16 - (sorted ? 16 : 0)), rect.Height);
        var title = string.IsNullOrEmpty(column.HeaderText) ? column.Name : column.HeaderText;
        TextRenderer.DrawText(graphics, title, Font, textRect, UiTheme.Ink, flags);
        if (!sorted)
            return;
        var mark = column.HeaderCell.SortGlyphDirection == SortOrder.Ascending ? "▲" : "▼";
        TextRenderer.DrawText(
            graphics,
            mark,
            Font,
            new Rectangle(rect.Right - 18, rect.Y, 14, rect.Height),
            UiTheme.TealDark,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }

    private int Hit(int x)
    {
        var cursor = -_grid.HorizontalScrollingOffset;
        foreach (var column in Ordered())
        {
            if (x >= cursor && x < cursor + column.Width)
                return column.Index;
            cursor += column.Width;
        }

        return -1;
    }

    private IEnumerable<DataGridViewColumn> Ordered()
        => _grid.Columns.Cast<DataGridViewColumn>().Where(column => column.Visible).OrderBy(column => column.DisplayIndex);
}
