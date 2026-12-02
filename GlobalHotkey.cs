using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Ypagoreusi;

/// <summary>
/// Καθολικό πλήκτρο συστήματος: λειτουργεί όποιο πρόγραμμα κι αν είναι μπροστά.
/// Χρησιμοποιεί το RegisterHotKey των Windows μέσω ενός αόρατου παραθύρου.
/// </summary>
internal sealed class GlobalHotkey : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x5150;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000; // να μην επαναλαμβάνεται αν κρατηθεί πατημένο

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private bool _registered;

    public event EventHandler? Pressed;

    public GlobalHotkey()
    {
        CreateHandle(new CreateParams());
    }

    /// <summary>Καταχωρεί συνδυασμό όπως "Ctrl+Alt+D".</summary>
    public void Register(string hotkey)
    {
        Unregister();
        var (modifiers, key) = Parse(hotkey);

        if (!RegisterHotKey(Handle, HotkeyId, modifiers | MOD_NOREPEAT, (uint)key))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                $"Ο συνδυασμός «{hotkey}» χρησιμοποιείται ήδη από άλλο πρόγραμμα.");
        }

        _registered = true;
    }

    public void Unregister()
    {
        if (_registered)
        {
            UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            Pressed?.Invoke(this, EventArgs.Empty);

        base.WndProc(ref m);
    }

    internal static (uint Modifiers, Keys Key) Parse(string hotkey)
    {
        uint modifiers = 0;
        Keys? key = null;

        foreach (var raw in hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= MOD_CONTROL;
                    break;
                case "alt":
                    modifiers |= MOD_ALT;
                    break;
                case "shift":
                    modifiers |= MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                    modifiers |= MOD_WIN;
                    break;
                default:
                    // Ψηφία: "1" -> D1
                    var name = raw.Length == 1 && char.IsDigit(raw[0]) ? "D" + raw : raw;
                    if (!Enum.TryParse<Keys>(name, ignoreCase: true, out var parsed))
                        throw new FormatException($"Άγνωστο πλήκτρο «{raw}» στο «{hotkey}».");
                    key = parsed;
                    break;
            }
        }

        if (key is null)
            throw new FormatException($"Ο συνδυασμός «{hotkey}» δεν έχει κύριο πλήκτρο.");

        return (modifiers, key.Value);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}
