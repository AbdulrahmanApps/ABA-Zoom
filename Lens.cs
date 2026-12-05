using System.Windows.Forms;
using Color = System.Drawing.Color;

namespace ABAZoom;

/// <summary>The zoom window: a click-through frame holding the Windows magnifier control.</summary>
sealed class Lens : Form
{
    const int Ring = 3;
    readonly IntPtr magnifier;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    double zoom = 2.5, smoothX, smoothY;
    int size = 340;
    bool circle = true, following;

    public bool Showing { get; private set; }
    public bool Ready => magnifier != IntPtr.Zero;

    public Lens()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(0x0A, 0x7C, 0xF0);
        Text = "ABA Zoom lens";
        Native.SetLayeredWindowAttributes(Handle, 0, 255, 2);
        // WS_CHILD | WS_VISIBLE | MS_SHOWMAGNIFIEDCURSOR
        magnifier = Native.CreateWindowEx(0, "Magnifier", "", 0x40000000 | 0x10000000 | 1, 0, 0, size, size, Handle, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
        if (Ready) Native.MagSetWindowFilterList(magnifier, 0, 1, [Handle]);
        timer.Tick += (_, _) => Follow();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // layered, click-through, always on top, hidden from Alt+Tab, never takes focus
            p.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x08000000;
            return p;
        }
    }

    public bool Apply(Config c)
    {
        zoom = c.Zoom; size = c.Size; circle = c.Circle;
        int inner = size - 2 * Ring;
        Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, size, size, 0x0002 | 0x0004 | 0x0010);
        Native.SetWindowPos(magnifier, IntPtr.Zero, Ring, Ring, inner, inner, 0x0004 | 0x0010);
        Native.SetWindowRgn(Handle, circle ? Native.CreateEllipticRgn(0, 0, size + 1, size + 1) : IntPtr.Zero, true);
        Native.SetWindowRgn(magnifier, circle ? Native.CreateEllipticRgn(0, 0, inner + 1, inner + 1) : IntPtr.Zero, true);
        var f = (float)zoom;
        var t = new Native.Transform { V = [f, 0, 0, 0, f, 0, 0, 0, 1] };
        return Native.MagSetWindowTransform(magnifier, ref t);
    }

    public void Open()
    {
        if (Showing) return;
        Showing = true;
        following = false;
        Follow();
        Show();
        Follow();
        timer.Start();
    }

    public void CloseLens()
    {
        if (!Showing) return;
        Showing = false;
        timer.Stop();
        Hide();
    }

    /// <summary>Follows the pointer, ignoring tiny shakes and catching up faster on big moves.</summary>
    void Follow()
    {
        Native.GetCursorPos(out var p);
        if (!following) { smoothX = p.X; smoothY = p.Y; following = true; }
        double dx = p.X - smoothX, dy = p.Y - smoothY, distance = Math.Sqrt(dx * dx + dy * dy);
        const double dead = 1.75;
        if (distance > dead)
        {
            double k = distance > 120 ? 0.64 : distance > 36 ? 0.36 : 0.22;
            k *= (distance - dead) / distance;
            smoothX += dx * k; smoothY += dy * k;
        }
        int x = (int)Math.Round(smoothX), y = (int)Math.Round(smoothY);
        int source = Math.Max(8, (int)((size - 2 * Ring) / zoom));
        Native.MagSetWindowSource(magnifier, new Native.Rect { Left = x - source / 2, Top = y - source / 2, Right = x - source / 2 + source, Bottom = y - source / 2 + source });
        Native.SetWindowPos(Handle, new IntPtr(-1), x - size / 2, y - size / 2, size, size, 0x0010);
        Native.InvalidateRect(magnifier, IntPtr.Zero, false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
