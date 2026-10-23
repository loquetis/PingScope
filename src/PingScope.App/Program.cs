using PingScope.Core;

namespace PingScope;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var demo = args.Any(arg => string.Equals(arg, "--demo", StringComparison.OrdinalIgnoreCase));
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        }
        catch (Exception)
        {
            // Older hosts still run; the manifest requests PerMonitorV2.
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, eventArgs) => Report(eventArgs.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
        {
            if (eventArgs.ExceptionObject is Exception exception)
                Report(exception);
        };

        Application.Run(new MainForm(ToolkitSession.Create(demo)));
    }

    private static void Report(Exception exception)
    {
        try
        {
            MessageBox.Show(exception.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception)
        {
            // The UI may already be tearing down.
        }
    }
}
