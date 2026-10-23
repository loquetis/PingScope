using PingScope.Core;

namespace PingScope;

internal sealed class SinglePingTab : ScopePage
{
    private readonly ToolkitSession _session;
    private readonly TextBox _host = UiFactory.Box(240, "host or IP");
    private readonly NumericUpDown _count;
    private readonly NumericUpDown _size;
    private readonly NumericUpDown _ttl;
    private readonly NumericUpDown _timeout;
    private readonly CheckBox _df = UiFactory.Check("Don't fragment");
    private readonly TextBox _output = new();
    private readonly Button _start;
    private readonly Button _stop;
    private CancellationTokenSource? _cts;

    public SinglePingTab(ToolkitSession session)
    {
        _session = session;
        _count = UiFactory.Number(0, 100_000, 4, 80);
        _size = UiFactory.Number(0, 65_500, 32, 80);
        _ttl = UiFactory.Number(1, 255, 128, 70);
        _timeout = UiFactory.Number(100, 30_000, 2000, 90);
        _start = UiFactory.Primary("Start");
        _stop = UiFactory.Quiet("Stop");
        _output.Multiline = true;
        _output.ReadOnly = true;
        _output.ScrollBars = ScrollBars.Both;
        _output.Font = UiTheme.Mono;
        _output.BackColor = Color.White;
        _output.BorderStyle = BorderStyle.None;
        _output.WordWrap = false;
        _start.Click += async (_, _) => await RunAsync();
        _stop.Click += (_, _) => _cts?.Cancel();
        _stop.Enabled = false;

        Tools.Controls.Add(UiFactory.Pair("Host", _host));
        Tools.Controls.Add(UiFactory.Pair("Count (0 = until stop)", _count));
        Tools.Controls.Add(UiFactory.Pair("Size", _size));
        Tools.Controls.Add(UiFactory.Pair("TTL", _ttl));
        Tools.Controls.Add(UiFactory.Pair("Timeout (ms)", _timeout));
        Tools.Controls.Add(_df);
        Tools.Controls.Add(_start);
        Tools.Controls.Add(_stop);
        AddBody(_output);
        if (session.DemoMode)
            _host.Text = "dns1.corp.example";
    }

    private async Task RunAsync()
    {
        var host = _host.Text.Trim();
        if (!HostListParser.TryNormalize(host, out host, out var hostError))
        {
            Status.Text = hostError ?? "Enter a host.";
            return;
        }

        var options = new ProbeOptions((int)_timeout.Value, (int)_size.Value, (int)_ttl.Value, _df.Checked);
        var errors = ProbeOptionsValidator.ValidateProbe(options).Concat(ProbeOptionsValidator.ValidateCount((int)_count.Value)).ToList();
        if (errors.Count > 0)
        {
            Status.Text = errors[0];
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var count = (int)_count.Value;
        _start.Enabled = false;
        _stop.Enabled = true;
        _output.Clear();
        Append(PingTextFormatter.SessionHeader(host, options.PayloadSize));
        var calc = new PingStatsCalculator();
        var sent = 0;
        try
        {
            while (!token.IsCancellationRequested && (count == 0 || sent < count))
            {
                sent++;
                var result = await _session.Ping.ProbeAsync(host, options, token);
                calc.Record(new PingSample(DateTimeOffset.Now, result.Success, result.RoundtripMs, result.ResolvedIp, result.Success ? null : result.StatusText));
                Append(PingTextFormatter.ReplyLine(result, options.PayloadSize));
                Status.Text = result.Success ? "Reply " + result.RoundtripMs + " ms" : result.StatusText;
                if (count == 0 || sent < count)
                    await Task.Delay(1000, token);
            }
        }
        catch (OperationCanceledException)
        {
            Append("Stopped.");
        }
        catch (Exception ex)
        {
            Append(ex.Message);
        }
        finally
        {
            Append("");
            Append(PingTextFormatter.Statistics(host, calc.Snapshot()));
            _start.Enabled = true;
            _stop.Enabled = false;
            Status.Text = "Finished " + sent.ToString(System.Globalization.CultureInfo.CurrentCulture) + " probes" + (_session.DemoMode ? " (demo, no packets)." : ".");
        }
    }

    private void Append(string line)
    {
        if (_output.TextLength > 200_000)
            _output.Clear();
        _output.AppendText(line + Environment.NewLine);
    }
}
