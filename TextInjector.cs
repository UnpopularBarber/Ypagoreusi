using System.Runtime.InteropServices;

namespace Ypagoreusi;

/// <summary>
/// Γράφει το κείμενο εκεί που βρίσκεται ο κέρσορας, σε οποιοδήποτε πρόγραμμα, με δύο τρόπους:
/// "Paste": πρόχειρο + Ctrl+V (γρήγορο, κρατά τη μορφοποίηση του σημείου)
/// "Type": «πληκτρολόγηση» Unicode χαρακτήρα-χαρακτήρα (χωρίς πρόχειρο).
/// Πρέπει να καλείται από το νήμα του UI (STA), όπως κάνει το TrayApp.
/// </summary>
internal static class TextInjector
{
    /// <summary>Εισάγει το κείμενο με τον τρόπο που ορίζει η ρύθμιση InsertMode.</summary>
    public static async Task InsertAsync(string text, string insertMode, bool restoreClipboard)
    {
        if (string.IsNullOrEmpty(text))
            return;

        // Αν ο χρήστης κρατά ακόμα Ctrl/Alt από το πλήκτρο υπαγόρευσης,
        // το Ctrl+V θα γινόταν Ctrl+Alt+V. Περιμένουμε να τα αφήσει.
        await WaitForModifiersReleasedAsync(TimeSpan.FromSeconds(2));

        Log.Write($"Εισαγωγή ({insertMode}) στο παράθυρο: «{ForegroundWindowDescription()}»");

        if (string.Equals(insertMode, "Type", StringComparison.OrdinalIgnoreCase))
            TypeText(text);
        else
            await PasteAsync(text, restoreClipboard);
    }

    private static async Task PasteAsync(string text, bool restoreClipboard)
    {
        string? previous = null;
        if (restoreClipboard)
        {
            try
            {
                if (Clipboard.ContainsText())
                    previous = Clipboard.GetText();
            }
            catch (ExternalException) { /* το πρόχειρο το κρατά άλλο πρόγραμμα */ }
        }

        SetClipboardWithRetry(text);
        SendCtrlV();

        // Δίνουμε άνετο χρόνο στο άλλο πρόγραμμα να διαβάσει το πρόχειρο.
        // Αν το πρόχειρο ήταν άδειο, το αφήνουμε με το κείμενο της υπαγόρευσης,
        // ώστε να μπορεί πάντα να γίνει και χειροκίνητο Ctrl+V.
        if (restoreClipboard && previous is not null)
        {
            await Task.Delay(1500);
            try { SetClipboardWithRetry(previous); }
            catch (ExternalException) { }
        }
    }

    /// <summary>
    /// «Πληκτρολογεί» το κείμενο χαρακτήρα-χαρακτήρα (Unicode), χωρίς πρόχειρο.
    /// Δουλεύει και όπου η επικόλληση αποτυγχάνει.
    /// </summary>
    private static void TypeText(string text)
    {
        var inputs = new List<INPUT>(text.Length * 2);
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            if (ch == '\n')
            {
                inputs.Add(Key(VK_RETURN, down: true));
                inputs.Add(Key(VK_RETURN, down: false));
                continue;
            }
            inputs.Add(Unicode(ch, down: true));
            inputs.Add(Unicode(ch, down: false));
        }

        // Σε πακέτα, για να μη γεμίσει η ουρά μηνυμάτων του άλλου προγράμματος.
        const int batch = 200;
        for (var i = 0; i < inputs.Count; i += batch)
        {
            var chunk = inputs.Skip(i).Take(batch).ToArray();
            Send(chunk);
            Thread.Sleep(10);
        }
    }

    private static void SetClipboardWithRetry(string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetText(text, TextDataFormat.UnicodeText);
                return;
            }
            catch (ExternalException) when (attempt < 5)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static async Task WaitForModifiersReleasedAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && AnyModifierDown())
            await Task.Delay(30);
    }

    private static bool AnyModifierDown() =>
        IsDown(VK_CONTROL) || IsDown(VK_MENU) || IsDown(VK_SHIFT) || IsDown(VK_LWIN) || IsDown(VK_RWIN);

    private static bool IsDown(ushort vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void SendCtrlV()
    {
        var inputs = new[]
        {
            Key(VK_CONTROL, down: true),
            Key(VK_V, down: true),
            Key(VK_V, down: false),
            Key(VK_CONTROL, down: false),
        };
        Send(inputs);
    }

    private static void Send(INPUT[] inputs)
    {
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
            Log.Write($"SendInput: στάλθηκαν {sent}/{inputs.Length}, σφάλμα Win32 {Marshal.GetLastWin32Error()} " +
                      "(αν το άλλο πρόγραμμα τρέχει ως διαχειριστής, τρέξτε και την Υπαγόρευση ως διαχειριστής)");
    }

    private static INPUT Unicode(char ch, bool down) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = KEYEVENTF_UNICODE | (down ? 0u : KEYEVENTF_KEYUP) },
        },
    };

    private static string ForegroundWindowDescription()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return "(κανένα)";

        var title = new System.Text.StringBuilder(256);
        GetWindowText(hwnd, title, title.Capacity);
        GetWindowThreadProcessId(hwnd, out var pid);
        string process;
        try { process = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch { process = "?"; }
        return $"{title} [{process}]";
    }

    private static INPUT Key(ushort vk, bool down) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT { wVk = vk, dwFlags = down ? 0u : KEYEVENTF_KEYUP },
        },
    };

    // ---------------- Win32 ----------------

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const ushort VK_RETURN = 0x0D;
    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12; // Alt
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_V = 0x56;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    // Η ένωση πρέπει να έχει το μέγεθος του μεγαλύτερου μέλους (MOUSEINPUT),
    // αλλιώς το SendInput απορρίπτει τα δεδομένα στα 64-bit.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
}
