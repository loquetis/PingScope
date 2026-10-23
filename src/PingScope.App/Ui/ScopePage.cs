namespace PingScope;

internal class ScopePage : UserControl
{
    private int _fittedWidth;

    protected ScopePage()
    {
        AutoScaleMode = AutoScaleMode.Inherit;
        BackColor = UiTheme.Page;
        Font = UiTheme.Ui;
        Tools.Dock = DockStyle.Top;
        Tools.AutoSize = true;
        Tools.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Tools.WrapContents = true;
        Tools.Padding = new Padding(6, 6, 6, 2);
        Tools.Margin = new Padding(0);
        Tools.BackColor = UiTheme.Page;
        Status.Dock = DockStyle.Bottom;
        Status.AutoSize = true;
        Status.Padding = new Padding(8, 8, 8, 6);
        Status.ForeColor = UiTheme.Muted;
        Status.Text = "Ready";
        Controls.Add(Status);
        Controls.Add(Tools);
    }

    protected FlowLayoutPanel Tools { get; } = new();

    protected Label Status { get; } = new();

    protected void AddBody(Control body)
    {
        body.Dock = DockStyle.Fill;
        body.Margin = new Padding(0);
        Controls.Add(body);
        // Fill is laid out last when it is in front, so the toolbar and status keep their strips.
        body.BringToFront();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        var width = Math.Max(240, ClientSize.Width - 4);
        if (width == _fittedWidth)
            return;
        _fittedWidth = width;
        Tools.MaximumSize = new Size(width, 0);
        Status.MaximumSize = new Size(width, 0);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Refit(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Refit(this);
    }

    private static void Refit(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is DataGridView grid)
                GridStyler.Fit(grid);
            Refit(child);
        }
    }
}
