using System.Drawing.Drawing2D;

namespace Ypagoreusi;

/// <summary>
/// Στρογγυλό κουμπί μικροφώνου, πάντα πάνω από τα άλλα παράθυρα.
/// Το κλικ του ΔΕΝ παίρνει την εστίαση από το πρόγραμμα όπου γράφετε,
/// οπότε το κείμενο μπαίνει κανονικά εκεί που είναι ο κέρσορας.
/// Αριστερό κλικ: έναρξη/τέλος. Σύρσιμο: μετακίνηση. Δεξί κλικ: μενού.
/// </summary>
internal sealed class FloatingButton : Form
{
    public enum Look { Loading, Idle, Recording, Working, Error }

    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TOOLWINDOW = 0x00000080; // όχι στη γραμμή εργασιών ούτε στο Alt+Tab
    private const int WS_EX_NOACTIVATE = 0x08000000; // δεν παίρνει ποτέ την εστίαση
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private const int DragThreshold = 5;

    private readonly ToolTip _toolTip = new();
    private Look _look = Look.Loading;
    private string _caption = "";
    private bool _pressed;
    private bool _dragging;
    private Point _downScreen;
    private Point _downLocation;

    /// <summary>Απλό κλικ (χωρίς σύρσιμο).</summary>
    public event EventHandler? ToggleRequested;

    /// <summary>Δεξί κλικ: θέση οθόνης για το μενού.</summary>
    public event EventHandler<Point>? MenuRequested;

    /// <summary>Τέλος μετακίνησης: νέα θέση, για αποθήκευση.</summary>
    public event EventHandler<Point>? MovedByUser;

    public FloatingButton(int size, int x, int y)
    {
        size = Math.Clamp(size, 40, 200);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Color.Black;
        Opacity = 0.92;
        ClientSize = new Size(size, size);
        Cursor = Cursors.Hand;

        using (var path = new GraphicsPath())
        {
            path.AddEllipse(0, 0, size, size);
            Region = new Region(path);
        }

        Location = IsOnScreen(new Rectangle(x, y, size, size))
            ? new Point(x, y)
            : DefaultLocation(size);
    }

    /// <summary>Αλλάζει χρώμα/σύμβολο. caption: μικρό κείμενο (π.χ. χρόνος ηχογράφησης).</summary>
    public void SetLook(Look look, string tooltip, string caption = "")
    {
        _look = look;
        _caption = caption;
        _toolTip.SetToolTip(this, tooltip);
        Invalidate();
    }

    // ------------------------------------------------------------- χωρίς εστίαση

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE)
        {
            m.Result = MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    // ------------------------------------------------------------- ποντίκι

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;

        _pressed = true;
        _dragging = false;
        _downScreen = Cursor.Position;
        _downLocation = Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed)
            return;

        var now = Cursor.Position;
        var dx = now.X - _downScreen.X;
        var dy = now.Y - _downScreen.Y;

        if (!_dragging && (Math.Abs(dx) > DragThreshold || Math.Abs(dy) > DragThreshold))
            _dragging = true;

        if (_dragging)
            Location = new Point(_downLocation.X + dx, _downLocation.Y + dy);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button == MouseButtons.Right)
        {
            MenuRequested?.Invoke(this, Cursor.Position);
            return;
        }

        if (e.Button != MouseButtons.Left || !_pressed)
            return;

        _pressed = false;
        Capture = false;

        if (_dragging)
        {
            _dragging = false;
            MovedByUser?.Invoke(this, Location);
        }
        else
        {
            ToggleRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    // ------------------------------------------------------------- σχεδίαση

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        var size = ClientSize.Width;
        var color = _look switch
        {
            Look.Idle => Color.FromArgb(55, 65, 80),
            Look.Recording => Color.FromArgb(215, 35, 35),
            Look.Working => Color.FromArgb(230, 140, 15),
            Look.Error => Color.FromArgb(110, 0, 150),
            _ => Color.FromArgb(120, 120, 120),
        };

        g.Clear(Color.Black);
        using (var fill = new SolidBrush(color))
            g.FillEllipse(fill, 1, 1, size - 3, size - 3);
        using (var rim = new Pen(Color.FromArgb(200, 255, 255, 255), Math.Max(1.5f, size / 40f)))
            g.DrawEllipse(rim, 2, 2, size - 5, size - 5);

        var s = size / 64f; // κλίμακα σε σχέση με κουμπί 64 px
        var cx = size / 2f;
        var hasCaption = _caption.Length > 0;
        var top = hasCaption ? 10 * s : 14 * s;

        using var white = new SolidBrush(Color.White);
        using var pen = new Pen(Color.White, 3.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        if (_look is Look.Working or Look.Loading)
        {
            // Τρεις τελείες: «επεξεργάζομαι»
            var r = 4.5f * s;
            var y = size / 2f - r - (hasCaption ? 5 * s : 0);
            for (var i = -1; i <= 1; i++)
                g.FillEllipse(white, cx + i * 12 * s - r, y, 2 * r, 2 * r);
        }
        else
        {
            // Μικρόφωνο
            var w = 12 * s;
            var h = 20 * s;
            using (var capsule = RoundedRect(cx - w / 2, top, w, h, w / 2))
                g.FillPath(white, capsule);
            g.DrawArc(pen, cx - 11 * s, top + 4 * s, 22 * s, 22 * s, 0, 180);
            g.DrawLine(pen, cx, top + 26 * s, cx, top + 32 * s);
        }

        if (hasCaption)
        {
            using var font = new Font("Segoe UI", Math.Max(7f, 9.5f * s), FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(_caption, font, white, new RectangleF(0, size * 0.70f, size, size * 0.2f), fmt);
        }
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        var d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ------------------------------------------------------------- θέση

    // Αν αλλάξουν οθόνες/ανάλυση, η αποθηκευμένη θέση μπορεί να βρίσκεται εκτός οθόνης.
    private static bool IsOnScreen(Rectangle r)
    {
        var center = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        return Screen.AllScreens.Any(s => s.WorkingArea.Contains(center));
    }

    private static Point DefaultLocation(int size)
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        return new Point(area.Right - size - 24, area.Bottom - size - 24);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _toolTip.Dispose();
        base.Dispose(disposing);
    }
}
