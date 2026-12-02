using NAudio.Utils;
using NAudio.Wave;

namespace Ypagoreusi;

/// <summary>
/// Ηχογράφηση από το μικρόφωνο σε WAV 16 kHz / 16-bit / mono στη μνήμη,
/// που είναι η μορφή που περιμένει το Whisper. Δεν σταματά ποτέ μόνη της στις παύσεις.
/// </summary>
internal sealed class AudioRecorder : IDisposable
{
    private static readonly WaveFormat Format = new(16000, 16, 1);

    private WaveInEvent? _waveIn;
    private WaveFileWriter? _writer;
    private MemoryStream? _buffer;
    private TaskCompletionSource? _stopped;
    private Exception? _error;

    public bool IsRecording { get; private set; }

    /// <summary>Λίστα μικροφώνων: (αριθμός, όνομα).</summary>
    public static IEnumerable<(int Number, string Name)> GetDevices()
    {
        for (var i = 0; i < WaveInEvent.DeviceCount; i++)
            yield return (i, WaveInEvent.GetCapabilities(i).ProductName);
    }

    public void Start(int deviceNumber)
    {
        if (IsRecording)
            return;

        _error = null;
        _buffer = new MemoryStream();
        // IgnoreDisposeStream: ώστε το κλείσιμο του writer να μην κλείσει και τη μνήμη.
        _writer = new WaveFileWriter(new IgnoreDisposeStream(_buffer), Format);
        _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _waveIn = new WaveInEvent
        {
            DeviceNumber = deviceNumber, // -1 = προεπιλεγμένο μικρόφωνο των Windows
            WaveFormat = Format,
            BufferMilliseconds = 100,
        };

        _waveIn.DataAvailable += (_, e) => _writer?.Write(e.Buffer, 0, e.BytesRecorded);
        _waveIn.RecordingStopped += (_, e) =>
        {
            _error = e.Exception;
            _stopped?.TrySetResult();
        };

        _waveIn.StartRecording();
        IsRecording = true;
    }

    /// <summary>Σταματά και επιστρέφει το WAV (έτοιμο για ανάγνωση) και τη διάρκειά του.</summary>
    public async Task<(MemoryStream Wav, TimeSpan Duration)> StopAsync()
    {
        if (!IsRecording || _waveIn is null || _writer is null || _buffer is null || _stopped is null)
            throw new InvalidOperationException("Δεν γίνεται ηχογράφηση.");

        TimeSpan duration;
        try
        {
            _waveIn.StopRecording();
            // Περιμένουμε να έρθουν και τα τελευταία δεδομένα.
            await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
        }
        finally
        {
            // Ό,τι κι αν συμβεί, η επόμενη ηχογράφηση πρέπει να μπορεί να ξεκινήσει.
            IsRecording = false;
            duration = _writer.TotalTime;
            _writer.Dispose(); // γράφει τη σωστή κεφαλίδα WAV
            _writer = null;
            _waveIn.Dispose();
            _waveIn = null;
        }

        if (_error is not null)
            throw new IOException("Σφάλμα μικροφώνου: " + _error.Message, _error);

        var wav = _buffer;
        _buffer = null;
        wav.Position = 0;
        return (wav, duration);
    }

    public void Dispose()
    {
        try { _waveIn?.StopRecording(); } catch { /* αγνοείται στο κλείσιμο */ }
        _waveIn?.Dispose();
        _writer?.Dispose();
        _buffer?.Dispose();
    }
}
