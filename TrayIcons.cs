using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Ypagoreusi;

/// <summary>Απλά χρωματιστά εικονίδια για την περιοχή ειδοποιήσεων, χωρίς εξωτερικά αρχεία.</summary>
internal static class TrayIcons
{
    public static readonly Icon Idle = Make(Color.FromArgb(90, 90, 90), mic: true);
    public static readonly Icon Recording = Make(Color.FromArgb(220, 40, 40), mic: true);
    public static readonly Icon Working = Make(Color.FromArgb(235, 150, 20), mic: false);
    public static readonly Icon Error = Make(Color.FromArgb(120, 0, 160), mic: false);

    /// <summary>Το εικονίδιο της εφαρμογής (app.ico, ενσωματωμένο στο .exe).</summary>
    public static readonly Icon App = LoadAppIcon();

    private static Icon LoadAppIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Idle;
        }
        catch
        {
            return Idle;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Icon Make(Color color, bool mic)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, 1, 1, size - 2, size - 2);

            using var white = new SolidBrush(Color.White);
            using var pen = new Pen(Color.White, 2.5f);
            if (mic)
            {
                // Μικρόφωνο: κάψουλα, βάση και στέλεχος
                g.FillRectangle(white, 13, 7, 6, 12);
                g.FillEllipse(white, 13, 5, 6, 5);
                g.FillEllipse(white, 13, 16, 6, 5);
                g.DrawArc(pen, 9, 11, 14, 12, 0, 180);
                g.DrawLine(pen, 16, 23, 16, 27);
            }
            else
            {
                // Τρεις τελείες: «επεξεργάζομαι»
                g.FillEllipse(white, 7, 14, 5, 5);
                g.FillEllipse(white, 14, 14, 5, 5);
                g.FillEllipse(white, 21, 14, 5, 5);
            }
        }

        var handle = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        DestroyIcon(handle);
        return icon;
    }
}
