using System.Text;
using System.Text.RegularExpressions;
using Whisper.net;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

namespace Ypagoreusi;

/// <summary>
/// Φόρτωση του μοντέλου Whisper και μετατροπή ήχου σε κείμενο. Όλα τοπικά, χωρίς internet
/// (εκτός από το πρώτο κατέβασμα του μοντέλου).
/// </summary>
internal sealed class Transcriber : IDisposable
{
    private readonly AppSettings _settings;
    private WhisperFactory? _factory;
    private WhisperProcessor? _processor;

    public Transcriber(AppSettings settings) => _settings = settings;

    public bool IsLoaded => _processor is not null;

    /// <summary>Πού τρέχει: Cpu, Cuda12, Vulkan κ.λπ.</summary>
    public string RuntimeName => RuntimeOptions.LoadedLibrary?.ToString() ?? "—";

    public async Task LoadAsync(IProgress<string> status, CancellationToken ct = default)
    {
        var path = _settings.ResolveModelPath();

        if (!File.Exists(path))
            await DownloadModelAsync(path, status, ct);

        status.Report("Φόρτωση μοντέλου…");
        ApplyRuntimeOrder();

        await Task.Run(() =>
        {
            // Γράφεται ΠΡΙΝ από τη φόρτωση της μηχανής: αν η εφαρμογή κλείσει απότομα εδώ,
            // το log δείχνει ότι έφτασε ως αυτό το σημείο.
            Log.Write($"Φόρτωση μοντέλου: {path} ({new FileInfo(path).Length / (1 << 20)} MB), " +
                      $"σειρά μηχανών: {string.Join(", ", RuntimeOptions.RuntimeLibraryOrder)}");
            _factory = WhisperFactory.FromPath(path);
            Log.Write($"Η μηχανή φορτώθηκε: {RuntimeName}");

            var builder = _factory.CreateBuilder()
                .WithLanguage(_settings.Language);

            if (_settings.Threads > 0)
                builder = builder.WithThreads(_settings.Threads);

            if (!string.IsNullOrWhiteSpace(_settings.Prompt))
                builder = builder.WithPrompt(_settings.Prompt);

            _processor = builder.Build();
        }, ct);
    }

    private void ApplyRuntimeOrder()
    {
        if (_settings.Runtimes.Count == 0)
            return;

        var order = new List<RuntimeLibrary>();
        foreach (var name in _settings.Runtimes)
        {
            if (Enum.TryParse<RuntimeLibrary>(name, ignoreCase: true, out var runtime))
                order.Add(runtime);
            else
                Log.Write($"Άγνωστη μηχανή στο \"Runtimes\": {name} (επιτρέπονται: {string.Join(", ", Enum.GetNames<RuntimeLibrary>())})");
        }

        if (order.Count > 0)
            RuntimeOptions.RuntimeLibraryOrder = order;
    }

    private async Task DownloadModelAsync(string path, IProgress<string> status, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = path + ".part";

        status.Report($"Κατέβασμα μοντέλου {_settings.Model} (μία φορά, μπορεί να πάρει λίγα λεπτά)…");

        await using (var source = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(
                         _settings.GetGgmlType(), _settings.GetQuantization(), ct))
        await using (var target = File.Create(partial))
        {
            var buffer = new byte[1 << 20];
            long total = 0;
            long lastReport = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                total += read;
                if (total - lastReport > 50L << 20) // κάθε ~50 MB
                {
                    lastReport = total;
                    status.Report($"Κατέβασμα μοντέλου… {total >> 20} MB");
                }
            }
        }

        File.Move(partial, path, overwrite: true);
    }

    // Μία μεταγραφή κάθε φορά (υπαγόρευση ή αρχείο).
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>True όσο τρέχει κάποια μεταγραφή.</summary>
    public bool IsBusy => _gate.CurrentCount == 0;

    /// <summary>
    /// Μεταγράφει WAV 16 kHz mono. Το onPiece καλείται για κάθε κομμάτι κειμένου μόλις βγει
    /// και το onProgress με το σημείο του ήχου που έφτασε η μεταγραφή
    /// (και τα δύο στο νήμα του καλούντος, π.χ. του UI).
    /// </summary>
    public async Task<string> TranscribeAsync(
        Stream wav,
        CancellationToken ct = default,
        Action<string>? onPiece = null,
        Action<TimeSpan>? onProgress = null)
    {
        if (_processor is null)
            throw new InvalidOperationException("Το μοντέλο δεν έχει φορτωθεί ακόμα.");

        if (!await _gate.WaitAsync(0, ct))
            throw new InvalidOperationException("Γίνεται ήδη άλλη μεταγραφή. Περιμένετε να τελειώσει.");

        try
        {
            var text = new StringBuilder();

            await foreach (var segment in _processor.ProcessAsync(wav, ct))
            {
                onProgress?.Invoke(segment.End);

                if (segment.NoSpeechProbability > _settings.NoSpeechThreshold)
                    continue;

                var piece = segment.Text.Trim();
                if (piece.Length == 0 || IsHallucination(piece))
                    continue;

                if (text.Length > 0)
                    text.Append(' ');
                text.Append(piece);
                onPiece?.Invoke(piece);
            }

            return ApplyReplacements(text.ToString());
        }
        finally
        {
            _gate.Release();
        }
    }

    // Σε σιωπή ή θόρυβο το Whisper μερικές φορές «γράφει» φράσεις από υπότιτλους βίντεο.
    private bool IsHallucination(string piece)
    {
        // Ήχοι σε αγκύλες: [Μουσική], (γέλια) κ.λπ.
        if (Regex.IsMatch(piece, @"^[\[\(].*[\]\)]$"))
            return true;

        var normalized = Normalize(piece);
        return _settings.IgnorePhrases.Any(p => Normalize(p) == normalized);
    }

    private static string Normalize(string s) =>
        s.Trim().TrimEnd('.', '!', ';', '…', ',', ' ').ToLowerInvariant();

    private string ApplyReplacements(string text)
    {
        foreach (var (from, to) in _settings.Replacements)
        {
            if (string.IsNullOrEmpty(from))
                continue;
            text = Regex.Replace(text, Regex.Escape(from), to.Replace("$", "$$"), RegexOptions.IgnoreCase);
        }
        return text;
    }

    public void Dispose()
    {
        try { _processor?.Dispose(); } catch { /* κλείσιμο ενώ τρέχει μεταγραφή */ }
        _factory?.Dispose();
    }
}
