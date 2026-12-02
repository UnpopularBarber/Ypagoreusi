namespace Ypagoreusi;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Μόνο ένα αντίγραφο της εφαρμογής κάθε φορά.
        // Η αναμονή λίγων δευτερολέπτων επιτρέπει την «Επανεκκίνηση» από το μενού.
        using var mutex = new Mutex(initiallyOwned: false, @"Local\Ypagoreusi-SingleInstance");
        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.FromSeconds(5));
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }

        if (!owned)
        {
            MessageBox.Show("Η Υπαγόρευση τρέχει ήδη (δείτε το εικονίδιο δίπλα στο ρολόι).",
                "Υπαγόρευση", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.ThreadException += (_, e) => Log.Write(e.Exception, "UI exception");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write(e.ExceptionObject.ToString() ?? "?");

        ApplicationConfiguration.Initialize();

        try
        {
            using var app = new TrayApp();
            Application.Run(app);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
