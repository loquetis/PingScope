using System.Data;
using System.Globalization;
using PingScope.Core;

namespace PingScope;

internal sealed class TracerouteTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly TextBox _host = UiFactory.Box(240, "host or IP");
    private readonly NumericUpDown _hops;
    private readonly NumericUpDown _timeout;
    private readonly DataTable _table = new();
    private readonly DataGridView _grid = new();
    private readonly Button _start;
    private readonly Button _stop;
    private CancellationTokenSource? _cts;

    public TracerouteTab(ToolkitSession session)
    {
        _session = session;
        _hops = UiFactory.Number(1, 64, 30, 70);
        _timeout = UiFactory.Number(100, 30_000, 2000, 90);
        _start = UiFactory.Primary("Start");
        _stop = UiFactory.Quiet("Stop");
        foreach (var (name, type) in new (string, Type)[]
        {
            ("Hop", typeof(int)),
            ("Address", typeof(string)),
            ("Hostname", typeof(string)),
            ("Probe 1", typeof(string)),
            ("Probe 2", typeof(string)),
            ("Probe 3", typeof(string)),
            ("Avg", typeof(string))
        })
        {
            _table.Columns.Add(name, type);
        }

        GridStyler.Apply(_grid);
        _grid.DataSource = _table;
        GridStyler.Bind(_grid, "Hop", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Address", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft, preferred: 140);
        GridStyler.Bind(_grid, "Hostname", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft, preferred: 220);
        GridStyler.Bind(_grid, "Probe 1", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Probe 2", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Probe 3", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Avg", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        _start.Click += async (_, _) => await RunAsync();
        _stop.Click += (_, _) => _cts?.Cancel();
        _stop.Enabled = false;
        Tools.Controls.Add(UiFactory.Pair("Host", _host));
        Tools.Controls.Add(UiFactory.Pair("Max hops", _hops));
        Tools.Controls.Add(UiFactory.Pair("Timeout (ms)", _timeout));
        Tools.Controls.Add(_start);
        Tools.Controls.Add(_stop);
        AddBody(GridStyler.Present(_grid));
        if (session.DemoMode)
            _host.Text = "www.corp.example";
    }

    private async Task RunAsync()
    {
        var host = _host.Text.Trim();
        if (!HostListParser.TryNormalize(host, out host, out var error))
        {
            Status.Text = error ?? "Enter a host.";
            return;
        }

        var errors = ProbeOptionsValidator.ValidateTrace((int)_hops.Value, (int)_timeout.Value);
        if (errors.Count > 0)
        {
            Status.Text = errors[0];
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _table.Rows.Clear();
        _start.Enabled = false;
        _stop.Enabled = true;
        Status.Text = _session.DemoMode ? "Tracing with sample hops — no packets are sent." : "Tracing " + host + "…";
        var engine = new TracerouteEngine(_session.Hops, _session.Reverse);
        try
        {
            await foreach (var hop in engine.TraceAsync(host, (int)_hops.Value, (int)_timeout.Value, 3, token))
            {
                var row = _table.NewRow();
                row["Hop"] = hop.Hop;
                row["Address"] = hop.Address ?? "*";
                row["Hostname"] = string.IsNullOrWhiteSpace(hop.ReverseDns) ? "*" : hop.ReverseDns;
                for (var i = 0; i < 3; i++)
                    row["Probe " + (i + 1).ToString(CultureInfo.InvariantCulture)] = FormatProbe(hop.ProbeRtts, i);
                row["Avg"] = hop.AverageMs is double average ? average.ToString("0.0", CultureInfo.CurrentCulture) + " ms" : "*";
                _table.Rows.Add(row);
                Status.Text = "Hop " + hop.Hop.ToString(CultureInfo.CurrentCulture) + (hop.ReachedDestination ? " reached the target." : "");
            }
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Trace stopped.";
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
        finally
        {
            _start.Enabled = true;
            _stop.Enabled = false;
        }
    }

    private static string FormatProbe(IReadOnlyList<long?> probes, int index)
    {
        if (index >= probes.Count || probes[index] is not long value)
            return "*";
        return value.ToString(CultureInfo.CurrentCulture) + " ms";
    }
}
