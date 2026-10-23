using System.Data;
using System.Globalization;
using PingScope.Core;

namespace PingScope;

internal sealed class PortCheckTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly TextBox _input = new();
    private readonly NumericUpDown _timeout;
    private readonly DataTable _table = new();
    private readonly DataGridView _grid = new();
    private readonly Button _check;
    private CancellationTokenSource? _cts;

    public PortCheckTab(ToolkitSession session)
    {
        _session = session;
        _timeout = UiFactory.Number(100, 30_000, 2000, 90);
        _check = UiFactory.Primary("Check");
        var stop = UiFactory.Quiet("Stop");
        _input.Multiline = true;
        _input.ScrollBars = ScrollBars.Vertical;
        _input.Font = UiTheme.Mono;
        _input.Height = 96;
        _input.Width = 360;
        _input.WordWrap = false;
        _table.Columns.Add("Host", typeof(string));
        _table.Columns.Add("Port", typeof(int));
        _table.Columns.Add("Status", typeof(string));
        _table.Columns.Add("Time (ms)", typeof(long));
        _table.Columns.Add("Detail", typeof(string));
        GridStyler.Apply(_grid);
        _grid.DataSource = _table;
        GridStyler.Bind(_grid, "Host", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "Port", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Status", ColumnFit.Compact, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "Time (ms)", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Detail", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft, preferred: 240);
        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.CellStyle is null || _grid.Columns[e.ColumnIndex].HeaderText != "Status")
                return;
            var status = e.Value as string;
            if (status == "Open")
            {
                e.CellStyle.BackColor = UiTheme.UpBack;
                e.CellStyle.ForeColor = UiTheme.UpFore;
            }
            else if (status is "Closed" or "Timed out" or "Error")
            {
                e.CellStyle.BackColor = UiTheme.DownBack;
                e.CellStyle.ForeColor = UiTheme.DownFore;
            }

            e.CellStyle.SelectionBackColor = e.CellStyle.BackColor;
            e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
        };
        _check.Click += async (_, _) => await RunAsync();
        stop.Click += (_, _) => _cts?.Cancel();
        Tools.Controls.Add(_input);
        Tools.Controls.Add(UiFactory.Pair("Timeout (ms)", _timeout));
        Tools.Controls.Add(_check);
        Tools.Controls.Add(stop);
        AddBody(GridStyler.Present(_grid));
        _input.Text = session.DemoMode
            ? "www.corp.example:443" + Environment.NewLine + "dns1.corp.example:53" + Environment.NewLine + "files.corp.example:445" + Environment.NewLine + "backup.dr.example:81"
            : "example.com:443";
    }

    private async Task RunAsync()
    {
        var parsed = PortTargetParser.Parse(_input.Text);
        if (parsed.Errors.Count > 0)
            MessageBox.Show(FindForm(), string.Join(Environment.NewLine, parsed.Errors.Take(8)), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        if (parsed.Targets.Count == 0)
        {
            Status.Text = "Enter at least one host:port.";
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _table.Rows.Clear();
        _check.Enabled = false;
        Status.Text = _session.DemoMode ? "Checking sample ports — no connections are opened." : "Checking " + parsed.Targets.Count.ToString(CultureInfo.CurrentCulture) + " ports…";
        var progress = new Progress<PortCheckResult>(Add);
        try
        {
            await PortCheckRunner.CheckAsync(parsed.Targets, _session.Tcp, (int)_timeout.Value, 20, progress, token);
            Status.Text = "Checked " + parsed.Targets.Count.ToString(CultureInfo.CurrentCulture) + " ports.";
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Port check stopped.";
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
        finally
        {
            _check.Enabled = true;
        }
    }

    private void Add(PortCheckResult result)
    {
        var row = _table.NewRow();
        row["Host"] = result.Host;
        row["Port"] = result.Port;
        row["Status"] = result.Status;
        row["Time (ms)"] = result.ElapsedMs is long elapsed ? elapsed : DBNull.Value;
        row["Detail"] = result.Error ?? "";
        _table.Rows.Add(row);
    }
}

internal sealed class NetworkInfoTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly DataTable _table = new();
    private readonly DataGridView _grid = new();
    private readonly Label _publicIp = new() { AutoSize = true, ForeColor = UiTheme.Ink, Margin = new Padding(8, 8, 8, 4), MaximumSize = new Size(900, 0) };
    private readonly Label _note = new() { AutoSize = true, ForeColor = UiTheme.Muted, Margin = new Padding(8, 4, 8, 4), MaximumSize = new Size(900, 0) };

    public NetworkInfoTab(ToolkitSession session)
    {
        _session = session;
        var refresh = UiFactory.Primary("Refresh adapters");
        var lookup = UiFactory.Secondary("Look up public IP");
        var flush = UiFactory.Quiet("Flush DNS cache");
        string[] columns = { "Name", "Description", "Type", "Status", "MAC", "IPv4", "IPv6", "Gateway", "DNS" };
        foreach (var column in columns)
            _table.Columns.Add(column, typeof(string));
        GridStyler.Apply(_grid);
        _grid.DataSource = _table;
        foreach (var column in columns)
        {
            var wide = column is "Description" or "DNS" or "IPv6" or "Name";
            GridStyler.Bind(
                _grid,
                column,
                wide ? ColumnFit.Grow : ColumnFit.Compact,
                DataGridViewContentAlignment.MiddleLeft,
                preferred: wide ? 160 : 0);
        }
        refresh.Click += (_, _) => LoadAdapters();
        lookup.Click += async (_, _) => await LookupAsync();
        flush.Click += async (_, _) => await FlushAsync();
        _publicIp.Text = "Public IP: not looked up.";
        _note.Text = "Public IP is optional and is clearly external: it sends one HTTPS request to https://api.ipify.org and shows the address that site sees. "
            + "Flush DNS cache runs ipconfig /flushdns. Windows may require PingScope to be started as Administrator. Flushing only clears the local resolver cache.";
        Tools.Controls.Add(refresh);
        Tools.Controls.Add(lookup);
        Tools.Controls.Add(flush);
        var notes = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            FlowDirection = FlowDirection.TopDown,
            Padding = new Padding(4, 0, 8, 4),
            BackColor = UiTheme.Page
        };
        notes.Controls.Add(_publicIp);
        notes.Controls.Add(_note);
        Controls.Add(notes);
        notes.BringToFront();
        Tools.BringToFront();
        AddBody(GridStyler.Present(_grid));
        LoadAdapters();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        var width = Math.Max(240, ClientSize.Width - 24);
        _publicIp.MaximumSize = new Size(width, 0);
        _note.MaximumSize = new Size(width, 0);
    }

    private void LoadAdapters()
    {
        try
        {
            _table.Rows.Clear();
            foreach (var adapter in _session.Network.GetAdapters())
            {
                var row = _table.NewRow();
                row["Name"] = adapter.Name;
                row["Description"] = adapter.Description;
                row["Type"] = adapter.Type;
                row["Status"] = adapter.Status;
                row["MAC"] = string.IsNullOrWhiteSpace(adapter.MacAddress) ? "—" : adapter.MacAddress;
                row["IPv4"] = Join(adapter.IPv4);
                row["IPv6"] = Join(adapter.IPv6);
                row["Gateway"] = Join(adapter.Gateways);
                row["DNS"] = Join(adapter.DnsServers);
                _table.Rows.Add(row);
            }

            Status.Text = _table.Rows.Count.ToString(CultureInfo.CurrentCulture) + " adapters"
                + (_session.DemoMode ? " · sample data, this PC was not read." : ".");
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
    }

    private async Task LookupAsync()
    {
        Status.Text = _session.DemoMode ? "Using the sample public address…" : "Contacting https://api.ipify.org…";
        try
        {
            var result = await _session.PublicIp.LookupAsync(CancellationToken.None);
            _publicIp.Text = result.Success
                ? "Public IP: " + result.Address + " — " + result.Source
                : "Public IP lookup failed: " + result.Error;
            Status.Text = result.Success ? "Public IP updated." : "Public IP lookup failed.";
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
    }

    private async Task FlushAsync()
    {
        Status.Text = "Running ipconfig /flushdns…";
        try
        {
            var result = await _session.FlushDns.FlushAsync(CancellationToken.None);
            var text = result.Output;
            if (!result.Success && result.PossiblyNeedsAdmin)
                text += Environment.NewLine + "Try running PingScope as Administrator.";
            MessageBox.Show(FindForm(), text, AppInfo.Name, MessageBoxButtons.OK, result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            Status.Text = result.Success ? "DNS cache flushed." : "DNS cache was not flushed.";
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
    }

    private static string Join(IReadOnlyList<string> values)
        => values.Count == 0 ? "—" : string.Join(", ", values);
}
