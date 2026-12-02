using System.Diagnostics;
using System.Text;

namespace Ypagoreusi;

/// <summary>
/// Παράθυρο για μεταγραφή έτοιμου αρχείου ήχου: σύρετε ένα αρχείο μέσα ή πατήστε «Άνοιγμα».
/// Το κείμενο εμφανίζεται σταδιακά και μπορεί να διορθωθεί, αντιγραφεί ή αποθηκευτεί.
/// </summary>
internal sealed class FileTranscribeForm : Form
{
    private readonly Transcriber _transcriber;
    private readonly Button _openButton;
    private readonly Button _cancelButton;
    private readonly Button _copyButton;
    private readonly Button _saveButton;
    private readonly TextBox _textBox;
    private readonly Label _status;
    private readonly ProgressBar _progress;

    private CancellationTokenSource? _cts;
    private string? _currentFile;
    private bool _busy;
    private bool _closeAfterCancel;

    public FileTranscribeForm(Transcriber transcriber)
    {
        _transcriber = transcriber;

        Text = "Υπαγόρευση — μεταγραφή αρχείου";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(520, 360);
        Font = new Font("Segoe UI", 10f);
        AllowDrop = true;
        Icon = TrayIcons.App;

        _openButton = MakeButton("Άνοιγμα αρχείου…", async (_, _) => await OpenFileAsync());
        _cancelButton = MakeButton("Διακοπή", (_, _) => _cts?.Cancel());
        _copyButton = MakeButton("Αντιγραφή κειμένου", (_, _) => CopyText());
        _saveButton = MakeButton("Αποθήκευση .txt…", (_, _) => SaveText());
        _cancelButton.Enabled = false;

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(8, 8, 8, 4),
            WrapContents = false,
        };
        toolbar.Controls.AddRange([_openButton, _cancelButton, _copyButton, _saveButton]);

        _textBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Segoe UI", 12f),
            AcceptsReturn = true,
            AllowDrop = true,
            PlaceholderText = "Σύρετε εδώ ένα αρχείο ήχου (mp3, wav, m4a…) ή πατήστε «Άνοιγμα αρχείου…».\r\n\r\n" +
                              "Μετά τη μεταγραφή μπορείτε να διορθώσετε το κείμενο εδώ, πριν το αντιγράψετε ή το αποθηκεύσετε.",
        };

        _progress = new ProgressBar { Dock = DockStyle.Right, Width = 220, Visible = false };
        _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "Έτοιμο." };

        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(8, 4, 8, 4) };
        statusBar.Controls.Add(_status);
        statusBar.Controls.Add(_progress);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4) };
        body.Controls.Add(_textBox);

        Controls.Add(body);
        Controls.Add(statusBar);
        Controls.Add(toolbar);

        // Σύρσιμο αρχείου πάνω στο παράθυρο ή στο πλαίσιο κειμένου.
        DragEnter += OnDragEnter;
        DragDrop += async (_, e) => await OnDragDropAsync(e);
        _textBox.DragEnter += OnDragEnter;
        _textBox.DragDrop += async (_, e) => await OnDragDropAsync(e);

        UpdateButtons();
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 0, 8, 0) };
        b.Click += onClick;
        return b;
    }

    // ------------------------------------------------------------- αρχεία

    private async Task OpenFileAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Επιλογή αρχείου ήχου",
            Filter = AudioFileDecoder.DialogFilter,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            await TranscribeFileAsync(dialog.FileName);
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = !_busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async Task OnDragDropAsync(DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            await TranscribeFileAsync(files[0]);
    }

    public async Task TranscribeFileAsync(string path)
    {
        if (_busy)
            return;

        if (!_transcriber.IsLoaded)
        {
            MessageBox.Show(this, "Το μοντέλο φορτώνει ακόμα. Δοκιμάστε σε λίγο.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_transcriber.IsBusy)
        {
            MessageBox.Show(this, "Γίνεται ήδη μεταγραφή (π.χ. υπαγόρευση). Δοκιμάστε μόλις τελειώσει.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _busy = true;
        _currentFile = path;
        _cts = new CancellationTokenSource();
        _textBox.Clear();
        _textBox.ReadOnly = true;
        _progress.Value = 0;
        _progress.Visible = true;
        UpdateButtons();

        var name = Path.GetFileName(path);
        Text = $"Υπαγόρευση — {name}";
        MemoryStream? wav = null;

        try
        {
            _status.Text = $"Ανάγνωση του «{name}»…";
            var token = _cts.Token;
            (wav, var duration) = await Task.Run(() => AudioFileDecoder.ToWhisperWav(path, token), token);

            _status.Text = $"Μεταγραφή ({FormatTime(duration)} ήχου)…";
            var sw = Stopwatch.StartNew();
            var live = new StringBuilder();

            var text = await _transcriber.TranscribeAsync(
                wav,
                token,
                onPiece: piece =>
                {
                    if (live.Length > 0)
                        live.Append(' ');
                    live.Append(piece);
                    _textBox.Text = live.ToString();
                    _textBox.SelectionStart = _textBox.TextLength;
                    _textBox.ScrollToCaret();
                },
                onProgress: reached =>
                {
                    if (duration.TotalSeconds > 0)
                    {
                        var pct = (int)Math.Clamp(reached.TotalSeconds / duration.TotalSeconds * 100, 0, 100);
                        _progress.Value = pct;
                        _status.Text = $"Μεταγραφή… {FormatTime(reached)} / {FormatTime(duration)}";
                    }
                });

            _textBox.Text = text; // τελικό κείμενο, με τις διορθώσεις (Replacements)
            _progress.Value = 100;
            _status.Text = $"Ολοκληρώθηκε: {FormatTime(duration)} ήχου σε {sw.Elapsed.TotalSeconds:F0} δευτερόλεπτα, {text.Length} χαρακτήρες.";
            Log.Write($"Αρχείο «{name}»: {duration.TotalSeconds:F0}s ήχου → {sw.Elapsed.TotalSeconds:F1}s, {text.Length} χαρακτήρες");
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Διακόπηκε. Το κείμενο μέχρι εκεί έχει κρατηθεί.";
        }
        catch (Exception ex)
        {
            Log.Write(ex, $"file transcription «{name}»");
            _status.Text = "Σφάλμα: " + ex.Message;
            MessageBox.Show(this,
                $"Δεν έγινε η μεταγραφή του «{name}».\n\n{ex.Message}\n\n" +
                "Αν το αρχείο είναι σε σπάνια μορφή, μετατρέψτε το πρώτα σε mp3 ή wav.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            wav?.Dispose();
            _cts.Dispose();
            _cts = null;
            _busy = false;
            _textBox.ReadOnly = false;
            _progress.Visible = false;
            UpdateButtons();

            if (_closeAfterCancel)
                BeginInvoke(new Action(Close));
        }
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // ------------------------------------------------------------- κείμενο

    private void CopyText()
    {
        if (_textBox.TextLength == 0)
            return;
        Clipboard.SetText(_textBox.Text, TextDataFormat.UnicodeText);
        _status.Text = "Το κείμενο αντιγράφηκε στο πρόχειρο.";
    }

    private void SaveText()
    {
        if (_textBox.TextLength == 0)
            return;

        using var dialog = new SaveFileDialog
        {
            Title = "Αποθήκευση κειμένου",
            Filter = "Κείμενο|*.txt",
            FileName = _currentFile is null ? "μεταγραφή.txt" : Path.GetFileNameWithoutExtension(_currentFile) + ".txt",
            InitialDirectory = _currentFile is null ? "" : Path.GetDirectoryName(_currentFile),
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        // UTF-8 με BOM: ανοίγει σωστά με ελληνικά σε Σημειωματάριο και Word.
        File.WriteAllText(dialog.FileName, _textBox.Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        _status.Text = $"Αποθηκεύτηκε: {dialog.FileName}";
    }

    private void UpdateButtons()
    {
        _openButton.Enabled = !_busy;
        _cancelButton.Enabled = _busy;
        _copyButton.Enabled = !_busy;
        _saveButton.Enabled = !_busy;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy)
        {
            var answer = MessageBox.Show(this, "Η μεταγραφή δεν έχει τελειώσει. Να διακοπεί;", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            // Το παράθυρο κλείνει μόλις σταματήσει πραγματικά η μεταγραφή.
            e.Cancel = true;
            if (answer == DialogResult.Yes)
            {
                _closeAfterCancel = true;
                _status.Text = "Διακοπή…";
                _cts?.Cancel();
            }
            return;
        }
        base.OnFormClosing(e);
    }
}
