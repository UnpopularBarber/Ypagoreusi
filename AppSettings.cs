using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Whisper.net.Ggml;

namespace Ypagoreusi;

/// <summary>
/// Ρυθμίσεις της εφαρμογής, από το settings.json δίπλα στο .exe.
/// </summary>
internal sealed class AppSettings
{
    /// <summary>Συνδυασμός πλήκτρων, π.χ. "Ctrl+Alt+D", "Ctrl+Shift+Space", "F9".</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+D";

    /// <summary>Κωδικός γλώσσας για το Whisper ("el" για ελληνικά, "auto" για αυτόματη ανίχνευση).</summary>
    public string Language { get; set; } = "el";

    /// <summary>Μοντέλο Whisper: Tiny, Base, Small, Medium, LargeV3, LargeV3Turbo.</summary>
    public string Model { get; set; } = "LargeV3Turbo";

    /// <summary>Συμπίεση μοντέλου: NoQuantization, Q8_0, Q5_0 κ.λπ. Το Q5_0 είναι περίπου 3 φορές μικρότερο.</summary>
    public string Quantization { get; set; } = "Q5_0";

    /// <summary>Προαιρετικά: πλήρης διαδρομή σε δικό σας αρχείο μοντέλου .bin.</summary>
    public string ModelPath { get; set; } = "";

    /// <summary>
    /// Ποιες μηχανές να δοκιμαστούν και με ποια σειρά: Cuda12, Cuda, Vulkan, Cpu, CpuNoAvx.
    /// Κενό = αυτόματα. Π.χ. ["CpuNoAvx"] για να μη χρησιμοποιηθεί καθόλου κάρτα γραφικών.
    /// </summary>
    public List<string> Runtimes { get; set; } = new();

    /// <summary>Αριθμός νημάτων για τον επεξεργαστή. 0 = αυτόματα.</summary>
    public int Threads { get; set; }

    /// <summary>Μικρόφωνο: -1 = προεπιλεγμένο των Windows, αλλιώς ο αριθμός της συσκευής.</summary>
    public int MicrophoneDevice { get; set; } = -1;

    public bool PlaySounds { get; set; } = true;

    /// <summary>Εμφάνιση του αιωρούμενου κουμπιού μικροφώνου.</summary>
    public bool ShowFloatingButton { get; set; } = true;

    /// <summary>Διάμετρος του κουμπιού σε pixels (40–200).</summary>
    public int FloatingButtonSize { get; set; } = 72;

    /// <summary>Θέση του κουμπιού (αποθηκεύεται αυτόματα όταν το μετακινείτε).</summary>
    public int FloatingButtonX { get; set; } = -100000;
    public int FloatingButtonY { get; set; } = -100000;

    /// <summary>Τρόπος εισαγωγής: "Paste" (πρόχειρο + Ctrl+V) ή "Type" («πληκτρολόγηση» χωρίς πρόχειρο).</summary>
    public string InsertMode { get; set; } = "Paste";

    /// <summary>Επαναφορά του προηγούμενου περιεχομένου του πρόχειρου μετά την επικόλληση.</summary>
    public bool RestoreClipboard { get; set; } = true;

    public int MaxRecordingMinutes { get; set; } = 10;

    /// <summary>Κείμενο-υπόδειξη για το Whisper: λεξιλόγιο και ύφος που περιμένουμε.</summary>
    public string Prompt { get; set; } =
        "Καλημέρα σας. Αυτό είναι ένα κείμενο στα ελληνικά, με σωστή ορθογραφία, τονισμό και στίξη.";

    /// <summary>Τμήματα με πιθανότητα «μη ομιλίας» πάνω από αυτό το όριο απορρίπτονται (0–1).</summary>
    public float NoSpeechThreshold { get; set; } = 0.8f;

    /// <summary>Διορθώσεις κειμένου μετά τη μεταγραφή: "λάθος" → "σωστό".</summary>
    public Dictionary<string, string> Replacements { get; set; } = new();

    /// <summary>Φράσεις που το Whisper «φαντάζεται» σε σιωπή και πρέπει να αγνοούνται.</summary>
    public List<string> IgnorePhrases { get; set; } =
    [
        "Υπότιτλοι AUTHORWAVE",
        "Ευχαριστώ για την παρακολούθηση",
        "Ευχαριστούμε για την παρακολούθηση",
        "Ευχαριστώ πολύ για την προσοχή σας",
        "Ευχαριστώ που παρακολουθήσατε",
    ];

    // ------------------------------------------------------------------

    public static string AppFolder => AppContext.BaseDirectory;
    public static string SettingsFile => Path.Combine(AppFolder, "settings.json");
    public static string ModelsFolder => Path.Combine(AppFolder, "models");
    public static string LogFile => Path.Combine(AppFolder, "ypagoreusi.log");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        // Ώστε τα ελληνικά να γράφονται ως ελληνικά και όχι ως α...
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public static AppSettings Load()
    {
        if (!File.Exists(SettingsFile))
        {
            var defaults = new AppSettings();
            defaults.Save();
            return defaults;
        }

        var json = File.ReadAllText(SettingsFile);
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

        // Ξαναγράφουμε το αρχείο ώστε να εμφανίζονται και οι ρυθμίσεις νεότερων εκδόσεων.
        try { settings.Save(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return settings;
    }

    public void Save() => File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, JsonOptions));

    public GgmlType GetGgmlType() =>
        Enum.TryParse<GgmlType>(Model, ignoreCase: true, out var t) ? t : GgmlType.LargeV3Turbo;

    public QuantizationType GetQuantization() =>
        Enum.TryParse<QuantizationType>(Quantization, ignoreCase: true, out var q) ? q : QuantizationType.NoQuantization;

    /// <summary>Πού βρίσκεται (ή θα κατέβει) το αρχείο του μοντέλου.</summary>
    public string ResolveModelPath()
    {
        if (!string.IsNullOrWhiteSpace(ModelPath))
            return ModelPath;

        var quant = GetQuantization();
        var suffix = quant == QuantizationType.NoQuantization ? "" : "-" + quant.ToString().ToLowerInvariant();
        return Path.Combine(ModelsFolder, $"ggml-{GetGgmlType().ToString().ToLowerInvariant()}{suffix}.bin");
    }
}
