namespace Ypagoreusi;

/// <summary>Απλό αρχείο καταγραφής δίπλα στο .exe, για διάγνωση προβλημάτων.</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                // Κρατάμε το αρχείο μικρό.
                var file = new FileInfo(AppSettings.LogFile);
                if (file.Exists && file.Length > 1_000_000)
                    file.Delete();

                File.AppendAllText(AppSettings.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Η καταγραφή δεν πρέπει ποτέ να ρίξει την εφαρμογή.
        }
    }

    public static void Write(Exception ex, string context) => Write($"{context}: {ex}");
}
