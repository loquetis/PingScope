using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Media;
using PingScope.Core;

namespace PingScope;

internal sealed class MultiPingTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly DataTable _table = new();
    private readonly DataGridView _grid = new();
    private readonly ConcurrentDictionary<string, HostMonitor> _monitors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<long?>> _sparks = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PingLogEvent> _events = new();
    private readonly SemaphoreSlim _gate = new(MonitorLimits.MaxParallelProbes);
    private readonly NotifyIcon _notify;
    private readonly TextBox _host = UiFactory.Box(220, "host or IP");
    private readonly NumericUpDown _interval;
    private readonly Button _start;
    private readonly Button _pause;
    private readonly Button _resume;
    private readonly Button _stop;
    private readonly CheckBox _sound = UiFactory.Check("Sound");
    private readonly CheckBox _tray = UiFactory.Check("Tray alerts");
    private CancellationTokenSource? _sessionCts;
    private readonly List<Task> _loops = new();
    private int _intervalMs = MonitorLimits.DefaultIntervalMs;
    private volatile bool _paused;
    private volatile bool _soundOn;
    private volatile bool _trayOn;

    public MultiPingTab(ToolkitSession session)
    {
        _session = session;
        _interval = UiFactory.Number(500, 300_000, MonitorLimits.DefaultIntervalMs, 90);
        _start = UiFactory.Primary("Start");
        _pause = UiFactory.Secondary("Pause");
        _resume = UiFactory.Secondary("Resume");
        _stop = UiFactory.Quiet("Stop");
        _notify = new NotifyIcon { Icon = AppImages.Icon, Text = AppInfo.Name, Visible = false };

        BuildTable();
        BuildToolbar();
        GridStyler.Apply(_grid);
        _grid.DataSource = _table;
        var trend = new DataGridViewTextBoxColumn
        {
            Name = "Trend",
            HeaderText = "Trend",
            SortMode = DataGridViewColumnSortMode.NotSortable,
            ReadOnly = true
        };
        _grid.Columns.Insert(0, trend);
        BindColumns();
        _grid.CellFormatting += OnFormat;
        _grid.CellPainting += OnPaint;
        _grid.DataError += (_, args) => args.ThrowException = false;
        AddBody(GridStyler.Present(_grid));

        _start.Click += async (_, _) => await StartAsync();
        _pause.Click += (_, _) => { _paused = true; SetRunning(true); Status.Text = "Paused. Stats are kept."; };
        _resume.Click += (_, _) => { _paused = false; SetRunning(true); Status.Text = "Monitoring resumed."; };
        _stop.Click += async (_, _) => await StopAsync();
        _interval.ValueChanged += (_, _) => _intervalMs = (int)_interval.Value;
        _sound.CheckedChanged += (_, _) => _soundOn = _sound.Checked;
        _tray.CheckedChanged += (_, _) =>
        {
            _trayOn = _tray.Checked;
            _notify.Visible = _tray.Checked;
        };
        _host.KeyDown += async (_, args) =>
        {
            if (args.KeyCode != Keys.Enter)
                return;
            args.SuppressKeyPress = true;
            AddHosts(_host.Text);
            _host.Clear();
            await Task.CompletedTask;
        };

        if (session.DemoHosts.Count > 0)
            Seed(session.DemoHosts);
        SetRunning(false);
    }

    public void AddHosts(string text)
    {
        var parsed = HostListParser.Parse(text);
        AddParsed(parsed);
    }

    public void Import()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import hosts",
            Filter = "Host lists (*.csv;*.txt;*.json)|*.csv;*.txt;*.json|All files (*.*)|*.*"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        try
        {
            var content = File.ReadAllText(dialog.FileName);
            AddParsed(HostListParser.ParseFile(dialog.FileName, content));
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void SaveList()
    {
        var hosts = Hosts().ToList();
        if (hosts.Count == 0)
        {
            Status.Text = "There are no hosts to save.";
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Save host list",
            Filter = "Host list (*.json)|*.json|Text (*.txt)|*.txt",
            FileName = "hosts.json"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var extension = Path.GetExtension(dialog.FileName);
        var text = extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            ? string.Join(Environment.NewLine, hosts) + Environment.NewLine
            : HostListFile.Serialize(new HostListDocument(Path.GetFileNameWithoutExtension(dialog.FileName), hosts));
        File.WriteAllText(dialog.FileName, text);
        Status.Text = "Saved " + hosts.Count.ToString(CultureInfo.CurrentCulture) + " hosts.";
    }

    public async Task LoadListAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Load host list",
            Filter = "Host lists (*.json;*.txt;*.csv)|*.json;*.txt;*.csv|All files (*.*)|*.*"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        if (_table.Rows.Count > 0 && MessageBox.Show(FindForm(), "Replace the current host list?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        try
        {
            await StopAsync();
            ClearRows();
            var content = File.ReadAllText(dialog.FileName);
            AddParsed(HostListParser.ParseFile(dialog.FileName, content));
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void ExportLog()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export log CSV",
            Filter = "CSV (*.csv)|*.csv",
            FileName = "pingscope-log.csv"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;
        var csv = PingLogFormatter.Export(SnapshotRows().ToList(), _events.ToList());
        File.WriteAllText(dialog.FileName, csv);
        Status.Text = _events.Count > 0
            ? "Exported " + _events.Count.ToString(CultureInfo.CurrentCulture) + " log rows."
            : "Exported the current monitor view.";
    }

    public async Task ShutdownAsync()
    {
        await StopAsync();
        _notify.Visible = false;
        _notify.Dispose();
    }

    private void BuildTable()
    {
        string[] names = { "Host", "IP", "Status", "Last (ms)", "Avg", "Min", "Max", "Loss %", "Sent", "Received", "Last change" };
        Type[] types = { typeof(string), typeof(string), typeof(string), typeof(long), typeof(double), typeof(long), typeof(long), typeof(double), typeof(int), typeof(int), typeof(DateTime) };
        for (var i = 0; i < names.Length; i++)
        {
            var column = _table.Columns.Add(names[i], types[i]);
            column.AllowDBNull = true;
        }
    }

    private void BuildToolbar()
    {
        var add = UiFactory.Primary("Add");
        var paste = UiFactory.Secondary("Paste list");
        var import = UiFactory.Secondary("Import");
        var remove = UiFactory.Quiet("Remove");
        var clear = UiFactory.Quiet("Clear");
        var export = UiFactory.Secondary("Export log CSV");
        var save = UiFactory.Secondary("Save list");
        var load = UiFactory.Secondary("Load list");
        add.Click += (_, _) =>
        {
            AddHosts(_host.Text);
            _host.Clear();
        };
        paste.Click += (_, _) =>
        {
            using var dialog = new PasteHostsForm();
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                AddHosts(dialog.HostText);
        };
        import.Click += (_, _) => Import();
        remove.Click += (_, _) => RemoveSelected();
        clear.Click += async (_, _) =>
        {
            if (_table.Rows.Count == 0)
                return;
            if (MessageBox.Show(FindForm(), "Remove all hosts and their stats?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            await StopAsync();
            ClearRows();
            Status.Text = "Cleared.";
        };
        export.Click += (_, _) => ExportLog();
        save.Click += (_, _) => SaveList();
        load.Click += async (_, _) => await LoadListAsync();

        Tools.Controls.Add(UiFactory.Pair("Host", _host));
        Tools.Controls.Add(add);
        Tools.Controls.Add(paste);
        Tools.Controls.Add(import);
        Tools.Controls.Add(remove);
        Tools.Controls.Add(clear);
        Tools.Controls.Add(UiFactory.Pair("Interval (ms)", _interval));
        Tools.Controls.Add(_start);
        Tools.Controls.Add(_pause);
        Tools.Controls.Add(_resume);
        Tools.Controls.Add(_stop);
        Tools.Controls.Add(_sound);
        Tools.Controls.Add(_tray);
        Tools.Controls.Add(export);
        Tools.Controls.Add(save);
        Tools.Controls.Add(load);
    }

    private void BindColumns()
    {
        GridStyler.Bind(_grid, "Trend", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft, sortable: false, preferred: 150, floor: 112);
        GridStyler.Bind(_grid, "Host", ColumnFit.Grow, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "IP", ColumnFit.Compact, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Bind(_grid, "Status", ColumnFit.Compact, DataGridViewContentAlignment.MiddleCenter);
        GridStyler.Bind(_grid, "Last (ms)", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Avg", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Min", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Max", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Loss %", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Sent", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Received", ColumnFit.Compact, DataGridViewContentAlignment.MiddleRight);
        GridStyler.Bind(_grid, "Last change", ColumnFit.Compact, DataGridViewContentAlignment.MiddleLeft);
        GridStyler.Reflow(_grid);
    }

    private void Seed(IReadOnlyList<DemoHost> hosts)
    {
        foreach (var host in hosts)
        {
            var monitor = new HostMonitor(host.Host);
            // Replay is unnecessary: the snapshot is already complete. Mirror it into the grid.
            _monitors[host.Host] = monitor;
            _sparks[host.Host] = host.Stats.Sparkline;
            var row = _table.NewRow();
            Fill(row, host.Host, host.Ip, host.Stats);
            _table.Rows.Add(row);
        }

        GridStyler.Reflow(_grid);
        Status.Text = Summary() + " · sample data, no packets sent.";
    }

    private void AddParsed(HostParseResult parsed)
    {
        var added = 0;
        var skipped = 0;
        foreach (var host in parsed.Hosts)
        {
            if (_table.Rows.Count >= MonitorLimits.MaxHosts)
            {
                skipped++;
                continue;
            }

            if (_monitors.ContainsKey(host))
            {
                skipped++;
                continue;
            }

            _monitors[host] = new HostMonitor(host);
            _sparks[host] = Array.Empty<long?>();
            var row = _table.NewRow();
            row["Host"] = host;
            row["Status"] = "—";
            row["Sent"] = 0;
            row["Received"] = 0;
            row["Loss %"] = 0d;
            _table.Rows.Add(row);
            added++;
            if (_sessionCts is not null)
                _loops.Add(RunHostAsync(host, _sessionCts.Token));
        }

        GridStyler.Reflow(_grid);

        if (parsed.Errors.Count > 0)
        {
            var preview = string.Join(Environment.NewLine, parsed.Errors.Take(8));
            MessageBox.Show(FindForm(), preview, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        Status.Text = added == 0
            ? "No new hosts added."
            : "Added " + added.ToString(CultureInfo.CurrentCulture) + (skipped > 0 ? ", skipped " + skipped.ToString(CultureInfo.CurrentCulture) + "." : ".");
    }

    private async Task StartAsync()
    {
        if (_sessionCts is not null)
            return;
        if (_table.Rows.Count == 0)
        {
            Status.Text = "Add at least one host.";
            return;
        }

        var errors = ProbeOptionsValidator.ValidateInterval(_intervalMs);
        if (errors.Count > 0)
        {
            Status.Text = errors[0];
            return;
        }

        _sessionCts = new CancellationTokenSource();
        _paused = false;
        SetRunning(true);
        var token = _sessionCts.Token;
        foreach (var host in Hosts())
            _loops.Add(RunHostAsync(host, token));
        Status.Text = _session.DemoMode
            ? "Demo monitor running — no packets are sent."
            : "Monitoring " + _table.Rows.Count.ToString(CultureInfo.CurrentCulture) + " hosts.";
        await Task.CompletedTask;
    }

    private async Task StopAsync()
    {
        var cts = _sessionCts;
        _sessionCts = null;
        _paused = false;
        if (cts is not null)
        {
            cts.Cancel();
            try
            {
                await Task.WhenAll(_loops);
            }
            catch (OperationCanceledException)
            {
                // The loops unwind on cancel.
            }

            cts.Dispose();
        }

        _loops.Clear();
        SetRunning(false);
        if (_table.Rows.Count > 0)
            Status.Text = "Stopped. " + Summary();
    }

    private async Task RunHostAsync(string host, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            if (!_monitors.ContainsKey(host))
                return;
            var started = Environment.TickCount64;
            if (!_paused)
            {
                ProbeResult result;
                try
                {
                    await _gate.WaitAsync(token);
                    try
                    {
                        result = await _session.Ping.ProbeAsync(host, ProbeOptions.Default, token);
                    }
                    finally
                    {
                        _gate.Release();
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    result = new ProbeResult(false, null, null, null, ex.Message);
                }

                if (!IsHandleCreated || IsDisposed)
                    return;
                try
                {
                    BeginInvoke(() => Apply(host, result));
                }
                catch (InvalidOperationException)
                {
                    return;
                }
            }

            var elapsed = Environment.TickCount64 - started;
            var wait = Math.Max(0, _intervalMs - (int)Math.Min(int.MaxValue, Math.Max(0, elapsed)));
            try
            {
                await Task.Delay(wait, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Apply(string host, ProbeResult result)
    {
        if (!_monitors.TryGetValue(host, out var monitor))
            return;
        var now = DateTimeOffset.Now;
        monitor.Apply(result, now, _soundOn, _trayOn);
        var snapshot = monitor.Stats.Snapshot();
        _sparks[host] = snapshot.Sparkline;
        var row = FindRow(host);
        if (row is null)
            return;
        Fill(row, host, monitor.LastIp, snapshot);
        if (_events.Count >= MonitorLimits.MaxLogEvents)
            _events.RemoveAt(0);
        _events.Add(new PingLogEvent(now, host, monitor.LastIp, snapshot.Status.ToString(), result.RoundtripMs, result.Success ? null : result.StatusText));
        if (monitor.LastAlert is StatusAlert alert)
            Notify(alert);
        Status.Text = Summary();
        if (_grid.Columns.Contains("Trend"))
            _grid.InvalidateColumn(_grid.Columns["Trend"]!.Index);
    }

    private static void Fill(DataRow row, string host, string? ip, PingStatsSnapshot snapshot)
    {
        row["Host"] = host;
        row["IP"] = string.IsNullOrWhiteSpace(ip) ? DBNull.Value : ip;
        row["Status"] = snapshot.Status switch
        {
            Reachability.Up => "Up",
            Reachability.Down => "Down",
            _ => "—"
        };
        row["Last (ms)"] = snapshot.LastMs is long last ? last : DBNull.Value;
        row["Avg"] = snapshot.AverageMs is double average ? Math.Round(average, 1) : DBNull.Value;
        row["Min"] = snapshot.MinMs is long min ? min : DBNull.Value;
        row["Max"] = snapshot.MaxMs is long max ? max : DBNull.Value;
        row["Loss %"] = Math.Round(snapshot.LossPercent, 1);
        row["Sent"] = snapshot.Sent;
        row["Received"] = snapshot.Received;
        row["Last change"] = snapshot.LastChange is DateTimeOffset change ? change.LocalDateTime : DBNull.Value;
    }

    private void Notify(StatusAlert alert)
    {
        var down = alert.Kind == AlertKind.HostDown;
        var text = alert.Host + (down ? " is down" : " is up");
        if (_soundOn)
        {
            if (down)
                SystemSounds.Hand.Play();
            else
                SystemSounds.Asterisk.Play();
        }

        if (_trayOn)
        {
            _notify.Visible = true;
            _notify.BalloonTipTitle = AppInfo.Name;
            _notify.BalloonTipText = text;
            _notify.ShowBalloonTip(4000);
        }
    }

    private void RemoveSelected()
    {
        if (_grid.CurrentRow?.Cells["Host"].Value is not string host)
            return;
        _monitors.TryRemove(host, out _);
        _sparks.Remove(host);
        var row = FindRow(host);
        if (row is not null)
            _table.Rows.Remove(row);
        Status.Text = "Removed " + host + ".";
    }

    private void ClearRows()
    {
        _monitors.Clear();
        _sparks.Clear();
        _events.Clear();
        _table.Rows.Clear();
    }

    private DataRow? FindRow(string host)
    {
        foreach (DataRow row in _table.Rows)
        {
            if (string.Equals(row["Host"] as string, host, StringComparison.OrdinalIgnoreCase))
                return row;
        }

        return null;
    }

    private IEnumerable<string> Hosts()
    {
        foreach (DataRow row in _table.Rows)
        {
            if (row["Host"] is string host && host.Length > 0)
                yield return host;
        }
    }

    private IEnumerable<MonitorSnapshotRow> SnapshotRows()
    {
        foreach (DataRow row in _table.Rows)
        {
            yield return new MonitorSnapshotRow(
                row["Host"] as string ?? "",
                row["IP"] as string,
                row["Status"] as string ?? "",
                LongOrNull(row["Last (ms)"]),
                row["Avg"] is double average ? average : null,
                LongOrNull(row["Min"]),
                LongOrNull(row["Max"]),
                row["Loss %"] is double loss ? loss : 0,
                row["Sent"] is int sent ? sent : 0,
                row["Received"] is int received ? received : 0,
                row["Last change"] is DateTime change ? new DateTimeOffset(change) : null);
        }
    }

    private string Summary()
    {
        var up = 0;
        var down = 0;
        foreach (DataRow row in _table.Rows)
        {
            var status = row["Status"] as string;
            if (status == "Up")
                up++;
            else if (status == "Down")
                down++;
        }

        return _table.Rows.Count.ToString(CultureInfo.CurrentCulture) + " hosts · " + up.ToString(CultureInfo.CurrentCulture) + " up · " + down.ToString(CultureInfo.CurrentCulture) + " down";
    }

    private void SetRunning(bool running)
    {
        var paused = running && _paused;
        _start.Enabled = !running;
        _pause.Enabled = running && !paused;
        _resume.Enabled = paused;
        _stop.Enabled = running;
        _host.Enabled = true;
    }

    private void OnFormat(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
            return;
        var column = _grid.Columns[e.ColumnIndex].HeaderText;
        if (e.Value is DBNull)
        {
            e.Value = "—";
            e.FormattingApplied = true;
        }
        else if (column == "Avg" && e.Value is double average)
        {
            e.Value = average.ToString("0.0", CultureInfo.CurrentCulture);
            e.FormattingApplied = true;
        }
        else if (column == "Loss %" && e.Value is double loss)
        {
            e.Value = loss.ToString("0.0", CultureInfo.CurrentCulture) + "%";
            e.FormattingApplied = true;
        }
        else if (column == "Last change" && e.Value is DateTime when)
        {
            e.Value = when.ToString("MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
            e.FormattingApplied = true;
        }

        if (column != "Status" || e.CellStyle is null)
            return;
        var text = Convert.ToString(e.Value, CultureInfo.CurrentCulture);
        if (text == "Up")
        {
            e.CellStyle.BackColor = UiTheme.UpBack;
            e.CellStyle.ForeColor = UiTheme.UpFore;
        }
        else if (text == "Down")
        {
            e.CellStyle.BackColor = UiTheme.DownBack;
            e.CellStyle.ForeColor = UiTheme.DownFore;
        }

        e.CellStyle.SelectionBackColor = e.CellStyle.BackColor;
        e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
    }

    private void OnPaint(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex].Name != "Trend")
            return;
        e.PaintBackground(e.ClipBounds, true);
        var host = _grid.Rows[e.RowIndex].Cells["Host"].Value as string;
        if (host is not null && _sparks.TryGetValue(host, out var samples))
            SparklinePainter.Paint(e.Graphics!, e.CellBounds, samples);
        e.Handled = true;
    }

    private static long? LongOrNull(object value)
    {
        if (value is long number)
            return number;
        if (value is int integer)
            return integer;
        return null;
    }
}
