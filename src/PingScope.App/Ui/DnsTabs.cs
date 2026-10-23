using System.Data;
using System.Globalization;
using System.Net;
using PingScope.Core;

namespace PingScope;

internal sealed class DnsLookupTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly TextBox _name = UiFactory.Box(240, "name or IP for PTR");
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, Margin = new Padding(0, 4, 0, 0) };
    private readonly ComboBox _server = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Margin = new Padding(0, 4, 0, 0) };
    private readonly TextBox _custom = UiFactory.Box(140, "DNS server IP");
    private readonly DataTable _table = new();
    private readonly DataGridView _grid = new();
    private readonly Button _query;

    public DnsLookupTab(ToolkitSession session)
    {
        _session = session;
        _query = UiFactory.Primary("Query");
        foreach (var kind in DnsRecordKinds.All)
            _type.Items.Add(kind.ToString());
        _type.SelectedItem = DnsRecordKind.A.ToString();
        foreach (var choice in DnsServerCatalog.Build(session.DemoMode ? new[] { "192.0.2.53", "192.0.2.54" } : SafeDns(session)))
            _server.Items.Add(choice);
        _server.DisplayMember = nameof(DnsServerChoice.Label);
        _server.SelectedIndex = 0;
        _custom.Enabled = false;
        _server.SelectedIndexChanged += (_, _) => _custom.Enabled = SelectedServer()?.IsCustom == true;
        _table.Columns.Add("Name", typeof(string));
        _table.Columns.Add("Type", typeof(string));
        _table.Columns.Add("TTL", typeof(int));
        _table.Columns.Add("Data", typeof(string));
        GridStyler.Apply(_grid);
        _grid.DataSource = _table;
        GridStyler.Bind(_grid, "Name", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "Type", ColumnFit.Compact, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "TTL", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Data", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft, preferred: 280);
        _query.Click += async (_, _) => await QueryAsync();
        Tools.Controls.Add(UiFactory.Pair("Name", _name));
        Tools.Controls.Add(UiFactory.Pair("Type", _type));
        Tools.Controls.Add(UiFactory.Pair("Server", _server));
        Tools.Controls.Add(UiFactory.Pair("Custom", _custom));
        Tools.Controls.Add(_query);
        AddBody(GridStyler.Present(_grid));
        if (session.DemoMode)
            _name.Text = "www.corp.example";
    }

    private async Task QueryAsync()
    {
        var kind = Enum.Parse<DnsRecordKind>(_type.SelectedItem?.ToString() ?? "A");
        var choice = SelectedServer();
        string? server = null;
        var label = choice?.Label ?? "System resolver";
        if (choice?.IsCustom == true)
        {
            server = _custom.Text.Trim();
            label = server.Length == 0 ? "Custom" : server;
        }
        else if (choice is { IsSystem: false, Address: not null })
        {
            server = choice.Address;
        }

        var nameError = DnsQueryValidator.Validate(_name.Text, kind);
        if (nameError is not null)
        {
            Status.Text = nameError;
            return;
        }

        _query.Enabled = false;
        Status.Text = _session.DemoMode ? "Resolving sample data…" : "Querying…";
        try
        {
            var result = await _session.Dns.QueryAsync(new DnsQueryRequest(_name.Text.Trim(), kind, server, label), CancellationToken.None);
            _table.Rows.Clear();
            foreach (var answer in result.Answers)
            {
                var row = _table.NewRow();
                row["Name"] = answer.Name;
                row["Type"] = answer.Type;
                row["TTL"] = answer.TtlSeconds;
                row["Data"] = answer.Data;
                _table.Rows.Add(row);
            }

            var code = DnsStatusText.Describe(result.Status);
            Status.Text = code + " · " + result.ElapsedMs.ToString(CultureInfo.CurrentCulture) + " ms · "
                + result.Answers.Count.ToString(CultureInfo.CurrentCulture) + " answer(s)"
                + (result.Error is null ? "" : " · " + result.Error)
                + (_session.DemoMode ? " · demo, no query sent" : "");
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
        finally
        {
            _query.Enabled = true;
        }
    }

    private DnsServerChoice? SelectedServer() => _server.SelectedItem as DnsServerChoice;

    private static IReadOnlyList<string> SafeDns(ToolkitSession session)
    {
        try
        {
            return session.Network.GetDnsServers();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}

internal sealed class DnsCompareTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly TextBox _name = UiFactory.Box(240, "name to compare");
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, Margin = new Padding(0, 4, 0, 0) };
    private readonly FlowLayoutPanel _checks = new() { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Margin = new Padding(0) };
    private readonly CheckBox _customCheck = UiFactory.Check("Custom");
    private readonly TextBox _custom = UiFactory.Box(140, "DNS server IP");
    private readonly DataTable _table = new();
    private readonly DataGridView _grid = new();
    private readonly Button _compare;

    public DnsCompareTab(ToolkitSession session)
    {
        _session = session;
        _compare = UiFactory.Primary("Compare");
        foreach (var kind in DnsRecordKinds.All)
            _type.Items.Add(kind.ToString());
        _type.SelectedItem = DnsRecordKind.A.ToString();
        var choices = DnsServerCatalog.Build(session.DemoMode ? new[] { "192.0.2.53" } : Array.Empty<string>());
        foreach (var choice in choices.Where(choice => !choice.IsCustom))
        {
            var box = UiFactory.Check(choice.Label, choice.IsSystem || choice.Address is "1.1.1.1" or "8.8.8.8" or "9.9.9.9");
            box.Tag = choice;
            _checks.Controls.Add(box);
        }

        _table.Columns.Add("Server", typeof(string));
        _table.Columns.Add("Time (ms)", typeof(int));
        _table.Columns.Add("Status", typeof(string));
        _table.Columns.Add("Records", typeof(string));
        GridStyler.Apply(_grid);
        _grid.DataSource = _table;
        GridStyler.Bind(_grid, "Server", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "Time (ms)", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Status", ColumnFit.Compact, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "Records", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft, preferred: 320);
        _grid.CellFormatting += OnFormat;
        _compare.Click += async (_, _) => await CompareAsync();
        _custom.Enabled = false;
        _customCheck.CheckedChanged += (_, _) => _custom.Enabled = _customCheck.Checked;
        Tools.Controls.Add(UiFactory.Pair("Name", _name));
        Tools.Controls.Add(UiFactory.Pair("Type", _type));
        Tools.Controls.Add(_compare);
        var serverRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(8, 0, 8, 4),
            BackColor = UiTheme.Page
        };
        serverRow.Controls.Add(_checks);
        serverRow.Controls.Add(_customCheck);
        serverRow.Controls.Add(_custom);
        Controls.Add(serverRow);
        serverRow.BringToFront();
        Tools.BringToFront();
        AddBody(GridStyler.Present(_grid));
        if (session.DemoMode)
            _name.Text = "www.corp.example";
    }

    private async Task CompareAsync()
    {
        var kind = Enum.Parse<DnsRecordKind>(_type.SelectedItem?.ToString() ?? "A");
        var nameError = DnsQueryValidator.Validate(_name.Text, kind);
        if (nameError is not null)
        {
            Status.Text = nameError;
            return;
        }

        var selected = new List<DnsServerChoice>();
        foreach (var box in _checks.Controls.OfType<CheckBox>().Where(box => box.Checked))
        {
            if (box.Tag is DnsServerChoice choice)
                selected.Add(choice);
        }

        if (_customCheck.Checked)
        {
            var ip = _custom.Text.Trim();
            if (!IPAddress.TryParse(ip, out _))
            {
                Status.Text = "Enter the custom DNS server as an IPv4 or IPv6 address.";
                return;
            }

            selected.Add(new DnsServerChoice("custom", ip, ip, false, true));
        }

        if (selected.Count == 0)
        {
            Status.Text = "Choose at least one DNS server.";
            return;
        }

        _compare.Enabled = false;
        Status.Text = _session.DemoMode ? "Comparing sample answers…" : "Comparing " + selected.Count.ToString(CultureInfo.CurrentCulture) + " servers…";
        try
        {
            var tasks = selected.Select(choice =>
            {
                var server = choice.IsSystem ? null : choice.Address;
                return _session.Dns.QueryAsync(new DnsQueryRequest(_name.Text.Trim(), kind, server, choice.Label), CancellationToken.None);
            });
            var results = await Task.WhenAll(tasks);
            var columns = results.Select(result => new DnsServerColumn(result.ServerLabel, result.TransportOk, result.Status, result.ElapsedMs, result.Answers, result.Error)).ToList();
            var comparison = DnsCompareEngine.Compare(columns);
            _table.Rows.Clear();
            foreach (var rowResult in comparison.Rows)
            {
                var row = _table.NewRow();
                row["Server"] = rowResult.ServerLabel;
                row["Time (ms)"] = rowResult.ElapsedMs is int elapsed ? elapsed : DBNull.Value;
                row["Status"] = rowResult.Status;
                row["Records"] = rowResult.Records;
                _table.Rows.Add(row);
            }

            Status.Text = comparison.Summary + (_session.DemoMode ? " Demo data only." : "");
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
        finally
        {
            _compare.Enabled = true;
        }
    }

    private void OnFormat(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.CellStyle is null)
            return;
        var status = _grid.Rows[e.RowIndex].Cells["Status"].Value as string;
        if (status is "Mismatch" or "Failed")
        {
            e.CellStyle.BackColor = UiTheme.WarnBack;
            e.CellStyle.ForeColor = UiTheme.WarnFore;
            e.CellStyle.SelectionBackColor = UiTheme.WarnBack;
            e.CellStyle.SelectionForeColor = UiTheme.WarnFore;
        }
    }
}
