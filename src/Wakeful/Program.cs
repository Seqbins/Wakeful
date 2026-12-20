using Wakeful.Core;

namespace Wakeful;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // DPI awareness, visual styles and default font, from the project file.
        ApplicationConfiguration.Initialize();

        // Light or dark windows to match the Windows app theme (dark needs Windows 11).
        Application.SetColorMode(SystemColorMode.System);

        var parsed = CommandLineParser.Parse(args);
        if (!parsed.Success)
        {
            MessageBox.Show(parsed.Error + Environment.NewLine + Environment.NewLine + CommandLineParser.Usage,
                "Wakeful", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        var options = parsed.Options!;
        if (options.ShowHelp)
        {
            MessageBox.Show(CommandLineParser.Usage, "Wakeful", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            // Another Wakeful is running: hand it our arguments and leave.
            if (!SingleInstance.SendToFirstInstance(args))
            {
                MessageBox.Show("Wakeful is already running but did not respond.", "Wakeful",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }

            return 0;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "Wakeful error", MessageBoxButtons.OK, MessageBoxIcon.Error);

        var store = new SettingsStore(SettingsStore.DefaultFilePath);
        var saved = store.Load();

        // TrayApp is disposed before the instance guard, so the keep-awake state is cleared first.
        using var app = new TrayApp(store, saved, options, instance);
        Application.Run(app);
        return 0;
    }
}
