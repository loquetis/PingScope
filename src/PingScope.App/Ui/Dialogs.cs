using PingScope.Core;

namespace PingScope;

internal sealed class PasteHostsForm : Form
{
    private readonly TextBox _box = new();

    public PasteHostsForm()
    {
        Text = "Paste hosts";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = UiTheme.Ui;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(480, 360);
        Size = new Size(560, 480);
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        BackColor = Color.White;

        var intro = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            Padding = new Padding(12, 12, 12, 4),
            ForeColor = UiTheme.Ink,
            Text = "One host per line, or separated by commas or semicolons. Lines starting with # are ignored. A host:port pair keeps the host."
        };
        _box.Dock = DockStyle.Fill;
        _box.Multiline = true;
        _box.ScrollBars = ScrollBars.Both;
        _box.AcceptsReturn = true;
        _box.Font = UiTheme.Mono;
        _box.WordWrap = false;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
            WrapContents = false
        };
        var add = UiFactory.Primary("Add hosts");
        var cancel = UiFactory.Quiet("Cancel");
        add.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        buttons.Controls.Add(add);
        buttons.Controls.Add(cancel);
        Controls.Add(_box);
        Controls.Add(buttons);
        Controls.Add(intro);
        AcceptButton = add;
        CancelButton = cancel;
    }

    public string HostText => _box.Text;

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        foreach (Control control in Controls)
        {
            if (control is Label label)
                label.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 8), 0);
        }
    }
}

internal sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "About " + AppInfo.Name;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = UiTheme.Ui;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(460, 380);
        Size = new Size(520, 460);
        MaximizeBox = false;
        MinimizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        BackColor = Color.White;

        var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = UiTheme.Navy };
        var title = new Label
        {
            Text = AppInfo.Name,
            AutoSize = true,
            Font = UiTheme.Title,
            ForeColor = Color.White,
            Location = new Point(16, 12),
            BackColor = Color.Transparent
        };
        var version = new Label
        {
            Text = "Version " + AppInfo.Version,
            AutoSize = true,
            ForeColor = UiTheme.Tagline,
            Location = new Point(18, 44),
            BackColor = Color.Transparent
        };
        header.Controls.Add(title);
        header.Controls.Add(version);

        var body = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Padding = new Padding(16),
            ForeColor = UiTheme.Ink,
            Text = AppInfo.Tagline + " for day-to-day network checks."
                + Environment.NewLine + Environment.NewLine
                + "Multi-host ping, single ping, traceroute, DNS lookup, side-by-side DNS compare, TCP port checks, and local adapter details."
                + Environment.NewLine + Environment.NewLine
                + "Part of the Scope family alongside FolderScope, NetScope, and ADScope."
                + Environment.NewLine + Environment.NewLine
                + "Built with .NET 8 and DnsClient.NET. ICMP ping and traceroute use the Windows ping API. "
                + "Flush DNS cache runs ipconfig /flushdns and may require an elevated process."
                + Environment.NewLine + Environment.NewLine
                + "Start with --demo to show fictional sample data without sending traffic."
        };
        var close = UiFactory.Primary("Close");
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(12) };
        close.Click += (_, _) => Close();
        footer.Controls.Add(close);
        footer.Resize += (_, _) => close.Location = new Point(footer.ClientSize.Width - close.Width - 8, 8);
        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);
        AcceptButton = close;
        CancelButton = close;
    }
}
