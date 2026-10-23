using PingScope.Core;

namespace PingScope;

internal sealed class MainForm : Form
{
    private readonly MultiPingTab _multi;

    public MainForm(ToolkitSession session)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = UiTheme.Ui;
        Text = AppInfo.Name;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1024, 680);
        Size = new Size(1280, 800);
        BackColor = UiTheme.Page;
        Icon = AppImages.Icon;

        var header = BuildHeader();
        var accent = new Panel { Dock = DockStyle.Top, Height = 4, BackColor = UiTheme.Teal };
        _banner = session.DemoMode ? BuildBanner() : null;
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = UiTheme.Ui,
            Padding = new Point(12, 6),
            Multiline = true,
            SizeMode = TabSizeMode.Normal
        };
        _multi = new MultiPingTab(session);
        AddPage(tabs, "Multi-Ping", _multi);
        AddPage(tabs, "Ping", new SinglePingTab(session));
        AddPage(tabs, "Traceroute", new TracerouteTab(session));
        AddPage(tabs, "DNS Lookup", new DnsLookupTab(session));
        AddPage(tabs, "DNS Compare", new DnsCompareTab(session));
        AddPage(tabs, "Port Check", new PortCheckTab(session));
        AddPage(tabs, "Network Info", new NetworkInfoTab(session));

        Controls.Add(tabs);
        if (_banner is not null)
            Controls.Add(_banner);
        Controls.Add(accent);
        Controls.Add(header);
        ResumeLayout(true);
    }

    private readonly Label? _banner;

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_banner is not null)
            _banner.MaximumSize = new Size(Math.Max(200, ClientSize.Width), 0);
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        await _multi.ShutdownAsync();
        base.OnFormClosing(e);
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = UiTheme.Navy,
            Padding = new Padding(18, 12, 16, 10)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var titles = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        titles.Controls.Add(new Label
        {
            Text = AppInfo.Name,
            AutoSize = true,
            Font = UiTheme.Title,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 0)
        }, 0, 0);
        titles.Controls.Add(new Label
        {
            Text = AppInfo.Tagline,
            AutoSize = true,
            Font = UiTheme.Tag,
            ForeColor = UiTheme.Tagline,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        }, 0, 1);
        var side = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(12, 0, 0, 0),
            Anchor = AnchorStyles.Right
        };
        side.Controls.Add(new Label
        {
            Text = "v" + AppInfo.Version,
            AutoSize = true,
            Font = UiTheme.UiBold,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 2),
            TextAlign = ContentAlignment.MiddleRight
        });
        var about = new Button
        {
            Text = "About",
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
            Margin = new Padding(0),
            Padding = new Padding(8, 2, 8, 2)
        };
        about.FlatAppearance.BorderSize = 0;
        about.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 255, 255, 255);
        about.Click += (_, _) =>
        {
            using var dialog = new AboutForm();
            dialog.ShowDialog(this);
        };
        side.Controls.Add(about);
        header.Controls.Add(titles, 0, 0);
        header.Controls.Add(side, 1, 0);

        header.Dock = DockStyle.Top;
        return header;
    }

    private static Label BuildBanner()
    {
        return new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(16, 8, 16, 8),
            BackColor = UiTheme.BannerBack,
            ForeColor = UiTheme.BannerInk,
            MaximumSize = new Size(4000, 0),
            Text = "Demo mode — fictional sample data. PingScope is not sending ping, DNS, traceroute, or HTTP traffic."
        };
    }

    private static void AddPage(TabControl tabs, string title, Control page)
    {
        var tab = new TabPage(title)
        {
            BackColor = UiTheme.Page,
            Padding = new Padding(4),
            UseVisualStyleBackColor = false
        };
        page.Dock = DockStyle.Fill;
        tab.Controls.Add(page);
        tabs.TabPages.Add(tab);
    }
}
