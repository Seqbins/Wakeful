using Wakeful.Core;

namespace Wakeful;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // DPI awareness, visual styles and default font, from the project file.
        ApplicationConfiguration.Initialize();

        // Before SetColorMode: in dark mode that can create a control, when another Wakeful window
        // such as the help is open, and the exception mode can't be set after that.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "Wakeful error", MessageBoxButtons.OK, MessageBoxIcon.Error);

        // Light or dark windows to match the Windows app theme (dark needs Windows 11).
        Application.SetColorMode(SystemColorMode.System);

        var parsed = CommandLineParser.Parse(args);
        if (!parsed.Success)
        {
            Application.Run(new HelpForm(parsed.Error));
            return 2;
        }

        var options = parsed.Options!;
        if (options.ShowHelp)
        {
            Application.Run(new HelpForm());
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

        var store = new SettingsStore(SettingsStore.DefaultFilePath);
        var saved = store.Load();

        // TrayApp is disposed before the instance guard, so the keep-awake state is cleared first.
        using var app = new TrayApp(store, saved, options, instance);
        Application.Run(app);
        return 0;
    }
}
