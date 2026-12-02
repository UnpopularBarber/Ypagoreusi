using NAudio.Utils;
using NAudio.Wave;

namespace Ypagoreusi;

/// <summary>
/// Μετατρέπει οποιοδήποτε αρχείο ήχου/βίντεο που ανοίγουν τα Windows
/// (mp3, wav, m4a, wma, aac, mp4…) σε WAV 16 kHz / 16-bit / mono στη μνήμη, για το Whisper.
/// Χρησιμοποιεί τους αποκωδικοποιητές των ίδιων των Windows (Media Foundation).
/// </summary>
internal static class AudioFileDecoder
{
    public static readonly string[] Extensions =
        [".mp3", ".wav", ".m4a", ".wma", ".aac", ".mp4", ".flac", ".ogg", ".opus", ".webm", ".3gp", ".amr"];

    public static string DialogFilter =>
        "Αρχεία ήχου|" + string.Join(";", Extensions.Select(e => "*" + e)) + "|Όλα τα αρχεία|*.*";

    /// <summary>Αργή λειτουργία για μεγάλα αρχεία: καλέστε τη μέσα σε Task.Run.</summary>
    public static (MemoryStream Wav, TimeSpan Duration) ToWhisperWav(string path, CancellationToken ct = default)
    {
        using var reader = new MediaFoundationReader(path);
        var duration = reader.TotalTime;
        var target = new WaveFormat(16000, 16, 1);

        using var resampler = new MediaFoundationResampler(reader, target) { ResamplerQuality = 60 };

        var output = new MemoryStream();
        using (var writer = new WaveFileWriter(new IgnoreDisposeStream(output), target))
        {
            var buffer = new byte[target.AverageBytesPerSecond]; // 1 δευτερόλεπτο κάθε φορά
            int read;
            while ((read = resampler.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                writer.Write(buffer, 0, read);
            }
        }

        output.Position = 0;
        return (output, duration);
    }
}
