using System.Runtime.ExceptionServices;

namespace Wakeful.Tests;

/// <summary>Runs WinForms code on its own single-threaded-apartment thread, as a UI thread would.</summary>
internal static class StaThread
{
    // As in the real app: without it, buttons and boxes are drawn in the old Windows style.
    static StaThread() => Application.EnableVisualStyles();

    public static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
#pragma warning disable CA1031 // Rethrown on the test thread below.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The UI test did not finish within 30 seconds.");
        }

        failure?.Throw();
    }
}
