using System.Diagnostics;
using Microsoft.Win32;

namespace Ypagoreusi;

/// <summary>
/// Η καρδιά της εφαρμογής: εικονίδιο δίπλα στο ρολόι, αιωρούμενο κουμπί, καθολικό πλήκτρο
/// και η ροή πατάω → μιλάω → ξαναπατάω → γράφεται το κείμενο εκεί που είναι ο κέρσορας.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private enum State { Loading, Idle, Recording, Transcribing, Error }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Ypagoreusi";

    private readonly AppSettings _settings;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _micMenu;
    private readonly ToolStripMenuItem _cancelItem;
    private readonly ToolStripMenuItem _copyLastItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _floatingItem;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _elapsedTimer = new() { Interval = 500 };
    private FloatingButton? _floating;
    private FileTranscribeForm? _fileForm;
    private DateTime _recordingStarted;
    private readonly GlobalHotkey _hotkey = new();
    private readonly AudioRecorder _recorder = new();
    private readonly Transcriber _transcriber;
    private readonly System.Windows.Forms.Timer _maxLengthTimer = new();
    private readonly CancellationTokenSource _shutdown = new();

    private State _state = State.Loading;
    private string _lastText = "";

    public TrayApp()
    {
        _settings = LoadSettingsOrDefaults();
        _transcriber = new Transcriber(_settings);

        _statusItem = new ToolStripMenuItem("Φόρτωση…") { Enabled = false };
        _micMenu = new ToolStripMenuItem("Μικρόφωνο");
        _cancelItem = new ToolStripMenuItem("Ακύρωση ηχογράφησης", null, async (_, _) => await CancelRecordingAsync()) { Visible = false };
        _copyLastItem = new ToolStripMenuItem("Αντιγραφή τελευταίου κειμένου", null, (_, _) => CopyLast()) { Enabled = false };
        _startupItem = new ToolStripMenuItem("Εκκίνηση με τα Windows", null, (_, _) => ToggleStartup()) { Checked = IsStartupEnabled() };

        _floatingItem = new ToolStripMenuItem("Αιωρούμενο κουμπί", null, (_, _) => ToggleFloating()) { Checked = _settings.ShowFloatingButton };

        var menu = _menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_cancelItem);
        menu.Items.Add(_copyLastItem);
        menu.Items.Add(new ToolStripMenuItem("Μεταγραφή αρχείου ήχου…", null, (_, _) => ShowFileWindow()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_micMenu);
        menu.Items.Add(_floatingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Ρυθμίσεις (settings.json)…", null, (_, _) => OpenSettings()));
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripMenuItem("Επανεκκίνηση", null, (_, _) => Restart()));
        menu.Items.Add(new ToolStripMenuItem("Έξοδος", null, (_, _) => ExitThread()));
        menu.Opening += (_, _) => BuildMicMenu();

        _tray = new NotifyIcon
        {
            Icon = TrayIcons.Working,
            Text = "Υπαγόρευση — φόρτωση…",
            ContextMenuStrip = menu,
            Visible = true,
        };
        // Αριστερό κλικ στο εικονίδιο = ίδιο με το πλήκτρο.
        // Με κλικ το εικονίδιο «κλέβει» την εστίαση από το πρόγραμμα όπου γράφετε,
        // οπότε τότε το κείμενο μπαίνει μόνο στο πρόχειρο, για επικόλληση με Ctrl+V.
        _tray.MouseClick += async (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                await ToggleAsync(fromTrayClick: true);
        };

        _maxLengthTimer.Tick += async (_, _) =>
        {
            _maxLengthTimer.Stop();
            if (_state == State.Recording)
            {
                Notify("Έφτασε το μέγιστο όριο ηχογράφησης· γίνεται μεταγραφή.", ToolTipIcon.Info);
                await ToggleAsync(fromTrayClick: false);
            }
        };

        _hotkey.Pressed += async (_, _) => await ToggleAsync(fromTrayClick: false);

        _elapsedTimer.Tick += (_, _) => UpdateElapsed();

        if (_settings.ShowFloatingButton)
            CreateFloating();

        _ = InitializeAsync();
    }

    // ------------------------------------------------------------------ εκκίνηση

    private static AppSettings LoadSettingsOrDefaults()
    {
        try
        {
            return AppSettings.Load();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "settings.json");
            MessageBox.Show(
                "Το settings.json έχει λάθος και αγνοήθηκε (χρησιμοποιούνται οι προεπιλογές).\n\n" + ex.Message,
                "Υπαγόρευση", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return new AppSettings();
        }
    }

    private async Task InitializeAsync()
    {
        Log.Write($"Εκκίνηση {Application.ProductVersion}, Windows {Environment.OSVersion.Version}");
        try
        {
            _hotkey.Register(_settings.Hotkey);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "hotkey");
            Notify(ex.Message + " Αλλάξτε το \"Hotkey\" στις ρυθμίσεις. Μέχρι τότε, κάντε κλικ στο εικονίδιο.", ToolTipIcon.Warning);
        }

        // Οι αναφορές προόδου έρχονται στο νήμα του UI, γιατί το Progress δημιουργείται εδώ.
        var progress = new Progress<string>(msg =>
        {
            SetStatus(msg);
            if (msg.StartsWith("Κατέβασμα μοντέλου ") && !msg.Contains("MB"))
                Notify(msg, ToolTipIcon.Info);
        });

        try
        {
            await _transcriber.LoadAsync(progress, _shutdown.Token);
            SetState(State.Idle);
            Log.Write($"Έτοιμο. Μοντέλο: {_settings.ResolveModelPath()}, runtime: {_transcriber.RuntimeName}");
            Notify($"Έτοιμο. Πατήστε {_settings.Hotkey} για υπαγόρευση.", ToolTipIcon.Info);
        }
        catch (OperationCanceledException)
        {
            // κλείσιμο κατά τη φόρτωση
        }
        catch (Exception ex)
        {
            Log.Write(ex, "model load");
            SetState(State.Error, "Αποτυχία φόρτωσης μοντέλου");
            Notify("Δεν φορτώθηκε το μοντέλο: " + ex.Message, ToolTipIcon.Error);
        }
    }

    // ------------------------------------------------------------------ κύρια ροή

    private async Task ToggleAsync(bool fromTrayClick)
    {
        switch (_state)
        {
            case State.Idle:
                StartRecording();
                break;

            case State.Recording:
                await StopAndTranscribeAsync(pasteIntoActiveWindow: !fromTrayClick);
                break;

            case State.Loading:
                Notify("Το μοντέλο φορτώνει ακόμα, περιμένετε λίγο.", ToolTipIcon.Info);
                break;

            case State.Transcribing:
                // Αγνοείται: τελειώνει πρώτα η τρέχουσα μεταγραφή.
                break;

            case State.Error:
                Notify("Η εφαρμογή δεν είναι έτοιμη. Δείτε το ypagoreusi.log.", ToolTipIcon.Error);
                break;
        }
    }

    private void StartRecording()
    {
        if (_transcriber.IsBusy)
        {
            Notify("Γίνεται μεταγραφή αρχείου. Η υπαγόρευση θα είναι διαθέσιμη μόλις τελειώσει.", ToolTipIcon.Info);
            return;
        }

        try
        {
            _recorder.Start(_settings.MicrophoneDevice);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "start recording");
            Notify("Δεν άνοιξε το μικρόφωνο: " + ex.Message, ToolTipIcon.Error);
            return;
        }

        Beep(880);
        _recordingStarted = DateTime.Now;
        SetState(State.Recording);
        _elapsedTimer.Start();

        if (_settings.MaxRecordingMinutes > 0)
        {
            _maxLengthTimer.Interval = _settings.MaxRecordingMinutes * 60_000;
            _maxLengthTimer.Start();
        }
    }

    private async Task StopAndTranscribeAsync(bool pasteIntoActiveWindow)
    {
        _maxLengthTimer.Stop();
        _elapsedTimer.Stop();
        SetState(State.Transcribing);
        Beep(520);

        MemoryStream? wav = null;
        try
        {
            (wav, var duration) = await _recorder.StopAsync();

            if (duration < TimeSpan.FromMilliseconds(600))
            {
                SetState(State.Idle);
                return; // πολύ σύντομο: μάλλον πατήθηκε κατά λάθος
            }

            var sw = Stopwatch.StartNew();
            var text = await _transcriber.TranscribeAsync(wav, _shutdown.Token);
            Log.Write($"Ήχος {duration.TotalSeconds:F1}s → μεταγραφή σε {sw.Elapsed.TotalSeconds:F1}s, {text.Length} χαρακτήρες");

            if (string.IsNullOrWhiteSpace(text))
            {
                Notify("Δεν αναγνωρίστηκε ομιλία.", ToolTipIcon.Info);
            }
            else
            {
                _lastText = text;
                _copyLastItem.Enabled = true;

                if (pasteIntoActiveWindow)
                {
                    await TextInjector.InsertAsync(text + " ", _settings.InsertMode, _settings.RestoreClipboard);
                }
                else
                {
                    Clipboard.SetText(text, TextDataFormat.UnicodeText);
                    Notify("Το κείμενο είναι στο πρόχειρο — επικολλήστε με Ctrl+V.", ToolTipIcon.Info);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // κλείσιμο εφαρμογής
        }
        catch (Exception ex)
        {
            Log.Write(ex, "transcribe");
            Notify("Σφάλμα: " + ex.Message, ToolTipIcon.Error);
        }
        finally
        {
            wav?.Dispose();
            if (!_shutdown.IsCancellationRequested)
                SetState(State.Idle);
        }
    }

    private async Task CancelRecordingAsync()
    {
        if (_state != State.Recording)
            return;

        _maxLengthTimer.Stop();
        _elapsedTimer.Stop();
        try
        {
            var (wav, _) = await _recorder.StopAsync();
            wav.Dispose();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "cancel");
        }
        SetState(State.Idle);
    }

    // ------------------------------------------------------------------ εμφάνιση

    private void SetState(State state, string? detail = null)
    {
        _state = state;
        var hotkey = _settings.Hotkey;

        (_tray.Icon, var status) = state switch
        {
            State.Idle => (TrayIcons.Idle, $"Έτοιμο ({hotkey})"),
            State.Recording => (TrayIcons.Recording, $"Ηχογράφηση… ({hotkey} για τέλος)"),
            State.Transcribing => (TrayIcons.Working, "Μεταγραφή…"),
            State.Error => (TrayIcons.Error, detail ?? "Σφάλμα"),
            _ => (TrayIcons.Working, detail ?? "Φόρτωση…"),
        };

        SetStatus(status);
        _cancelItem.Visible = state == State.Recording;

        var look = state switch
        {
            State.Idle => FloatingButton.Look.Idle,
            State.Recording => FloatingButton.Look.Recording,
            State.Transcribing => FloatingButton.Look.Working,
            State.Error => FloatingButton.Look.Error,
            _ => FloatingButton.Look.Loading,
        };
        _floating?.SetLook(look, status, state == State.Recording ? "0:00" : "");
    }

    private void UpdateElapsed()
    {
        if (_state != State.Recording)
            return;
        var t = DateTime.Now - _recordingStarted;
        _floating?.SetLook(FloatingButton.Look.Recording, _statusItem.Text ?? "", $"{(int)t.TotalMinutes}:{t.Seconds:00}");
    }

    // ------------------------------------------------------------------ αιωρούμενο κουμπί

    private void CreateFloating()
    {
        _floating = new FloatingButton(_settings.FloatingButtonSize, _settings.FloatingButtonX, _settings.FloatingButtonY);
        _floating.ToggleRequested += async (_, _) => await ToggleAsync(fromTrayClick: false);
        _floating.MenuRequested += (_, point) => _menu.Show(point);
        _floating.MovedByUser += (_, point) =>
        {
            _settings.FloatingButtonX = point.X;
            _settings.FloatingButtonY = point.Y;
            TrySaveSettings();
        };
        SetState(_state, _state == State.Loading ? _statusItem.Text : null);
        _floating.Show();
    }

    private void ToggleFloating()
    {
        if (_floating is null)
        {
            CreateFloating();
        }
        else
        {
            _floating.Close();
            _floating.Dispose();
            _floating = null;
        }

        _settings.ShowFloatingButton = _floating is not null;
        _floatingItem.Checked = _settings.ShowFloatingButton;
        TrySaveSettings();
    }

    // ------------------------------------------------------------------ μεταγραφή αρχείου

    private void ShowFileWindow()
    {
        if (_fileForm is null || _fileForm.IsDisposed)
        {
            _fileForm = new FileTranscribeForm(_transcriber);
            _fileForm.FormClosed += (_, _) => _fileForm = null;
        }

        _fileForm.Show();
        if (_fileForm.WindowState == FormWindowState.Minimized)
            _fileForm.WindowState = FormWindowState.Normal;
        _fileForm.Activate();
    }

    private void SetStatus(string status)
    {
        _statusItem.Text = status;
        var tip = "Υπαγόρευση — " + status;
        _tray.Text = tip.Length > 127 ? tip[..127] : tip; // όριο των Windows
    }

    private void Notify(string message, ToolTipIcon icon) =>
        _tray.ShowBalloonTip(4000, "Υπαγόρευση", message, icon);

    private void Beep(int frequency)
    {
        if (!_settings.PlaySounds)
            return;
        // Σε άλλο νήμα, ώστε να μην καθυστερεί η ηχογράφηση.
        _ = Task.Run(() =>
        {
            try { Console.Beep(frequency, 90); } catch { /* χωρίς ήχο */ }
        });
    }

    // ------------------------------------------------------------------ μενού

    private void BuildMicMenu()
    {
        _micMenu.DropDownItems.Clear();
        AddMic(-1, "Προεπιλογή των Windows");
        try
        {
            foreach (var (number, name) in AudioRecorder.GetDevices())
                AddMic(number, name);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "list devices");
        }

        void AddMic(int number, string name)
        {
            var item = new ToolStripMenuItem(name) { Checked = _settings.MicrophoneDevice == number };
            item.Click += (_, _) =>
            {
                _settings.MicrophoneDevice = number;
                TrySaveSettings();
            };
            _micMenu.DropDownItems.Add(item);
        }
    }

    private void CopyLast()
    {
        if (_lastText.Length > 0)
            Clipboard.SetText(_lastText, TextDataFormat.UnicodeText);
    }

    private void OpenSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppSettings.SettingsFile}\"") { UseShellExecute = true });
            Notify("Μετά τις αλλαγές, επιλέξτε «Επανεκκίνηση» από το μενού.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "open settings");
        }
    }

    private void TrySaveSettings()
    {
        try { _settings.Save(); }
        catch (Exception ex) { Log.Write(ex, "save settings"); }
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(RunValueName) is string;
    }

    private void ToggleStartup()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (IsStartupEnabled())
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        else
            key.SetValue(RunValueName, $"\"{Application.ExecutablePath}\"");

        _startupItem.Checked = IsStartupEnabled();
    }

    private void Restart()
    {
        Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true });
        ExitThread();
    }

    // ------------------------------------------------------------------ κλείσιμο

    protected override void ExitThreadCore()
    {
        _shutdown.Cancel();
        _tray.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _maxLengthTimer.Dispose();
            _elapsedTimer.Dispose();
            _floating?.Dispose();
            _fileForm?.Dispose();
            _menu.Dispose();
            _hotkey.Dispose();
            _recorder.Dispose();
            _transcriber.Dispose();
            _tray.Dispose();
            _shutdown.Dispose();
        }
        base.Dispose(disposing);
    }
}
