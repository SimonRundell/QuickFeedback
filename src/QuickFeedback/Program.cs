using System.Windows.Forms;

namespace QuickFeedback;

/// <summary>
/// Entry point. Enforces a single running copy per Windows user (DESIGN.md section 6.1) and
/// starts the tray application with no main form.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Matches app.manifest's dpiAwareness, per DESIGN.md section 7.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string userName = Environment.UserName;
        string mutexName = $"Local\\QuickFeedback.{userName}";
        string eventName = $"Local\\QuickFeedback.{userName}.ShowPopup";

        using var instanceMutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            SignalExistingInstance(eventName);
            return;
        }

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        var configService = new ConfigService();
        using var context = new TrayApplicationContext(configService, showEvent);
        Application.Run(context);
    }

    /// <summary>Tells an already-running copy to show its popup, so a second launch is a no-op rather than a second tray icon.</summary>
    private static void SignalExistingInstance(string eventName)
    {
        try
        {
            using var existingEvent = EventWaitHandle.OpenExisting(eventName);
            existingEvent.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The other instance is still starting up and hasn't created the event yet; nothing more we can do.
        }
    }
}
