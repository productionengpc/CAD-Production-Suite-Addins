using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;

namespace InventorProductionSuite.Modules.SwShortcuts;

/// <summary>
/// True Per-Pixel Alpha Layered Window (UpdateLayeredWindow + 32-bit premultiplied ARGB)
/// SolidWorks-style 4/8/12-Direction Radial Mouse Gesture Wheel with zero jagged edges,
/// zero chroma-key halo, soft drop shadow, frosted CAD glass ring, mini vector icons, and Barlow font.
/// </summary>
public sealed class GestureWheelOverlayForm : Form
{
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopMost = 0x00000008;
    private const int WsExTransparent = 0x00000020;

    private const int SwShowNoActivate = 4;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const int UlwAlpha = 0x00000002;
    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoSize = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinSize { public int CX; public int CY; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd, IntPtr hdcDst, ref WinPoint pptDst, ref WinSize psize,
        IntPtr hdcSrc, ref WinPoint pptSrc, int crKey, ref BlendFunction pblend, int dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private GestureContext _context;
    private int _directionCount = 12;
    private int _wheelRadius = 112;
    private int _cancelRadius = 18;
    private List<GestureSlot> _activeSlots = new();
    private int _hoveredSector = -1;
    private Point _centerScreen;
    private Point _cursorScreen;

    public GestureWheelOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(280, 280);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExLayered | WsExNoActivate | WsExToolWindow | WsExTopMost | WsExTransparent;
            return cp;
        }
    }

    public void ShowWheel(Point centerScreen, Point cursorScreen, GestureContext context, ShortcutProfile profile)
    {
        _context = context;
        _directionCount = profile.DirectionCount is 4 or 8 or 12 ? profile.DirectionCount : 12;
        _wheelRadius = Math.Clamp(profile.WheelRadiusPx, 82, 165);
        _cancelRadius = Math.Max(16, profile.DragThresholdPx);
        _centerScreen = centerScreen;
        _cursorScreen = cursorScreen;

        _activeSlots = new List<GestureSlot>(_directionCount);
        for (int i = 0; i < _directionCount; i++)
        {
            GestureSlot? slot = profile.GetSlotForActiveSector(context, i);
            _activeSlots.Add(slot ?? new GestureSlot { SectorIndex = i, DisplayLabel = "" });
        }

        int totalSize = (_wheelRadius + 24) * 2;
        if (Width != totalSize || Height != totalSize)
        {
            Size = new Size(totalSize, totalSize);
        }

        double dx = cursorScreen.X - centerScreen.X;
        double dy = cursorScreen.Y - centerScreen.Y;
        _hoveredSector = ShortcutProfile.ComputeSectorIndex(dx, dy, _directionCount, _cancelRadius);

        RenderLayeredBitmap();

        int left = centerScreen.X - Width / 2;
        int top = centerScreen.Y - Height / 2;
        if (!Visible)
        {
            ShowWindow(Handle, SwShowNoActivate);
            SetWindowPos(Handle, HwndTopMost, left, top, 0, 0, SwpNoActivate | SwpNoSize | SwpShowWindow);
        }
    }

    public int UpdateCursor(Point cursorScreen)
    {
        _cursorScreen = cursorScreen;
        double dx = cursorScreen.X - _centerScreen.X;
        double dy = cursorScreen.Y - _centerScreen.Y;
        int sector = ShortcutProfile.ComputeSectorIndex(dx, dy, _directionCount, _cancelRadius);
        if (sector != _hoveredSector)
        {
            _hoveredSector = sector;
            if (Visible) RenderLayeredBitmap();
        }
        return _hoveredSector;
    }

    public void HideWheel()
    {
        _hoveredSector = -1;
        if (Visible) Hide();
    }

    private void RenderLayeredBitmap()
    {
        int w = Math.Max(64, Width);
        int h = Math.Max(64, Height);

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            DrawSleekWheel(g, w, h);
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBmp = IntPtr.Zero;

        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBmp = SelectObject(memDc, hBitmap);

            var topPos = new WinPoint { X = _centerScreen.X - w / 2, Y = _centerScreen.Y - h / 2 };
            var size = new WinSize { CX = w, CY = h };
            var srcPt = new WinPoint { X = 0, Y = 0 };
            var blend = new BlendFunction
            {
                BlendOp = AcSrcOver,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha
            };

            UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memDc, ref srcPt, 0, ref blend, UlwAlpha);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
            if (hBitmap != IntPtr.Zero)
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(hBitmap);
            }
            DeleteDC(memDc);
        }
    }

    private void DrawSleekWheel(Graphics g, int w, int h)
    {
        float cx = w / 2f;
        float cy = h / 2f;
        float outerR = _wheelRadius;
        float innerR = Math.Clamp(_wheelRadius * 0.43f, 38f, 58f);
        float sliceDeg = 360f / _directionCount;

        // 1. Soft multi-ring ambient drop shadow (true alpha, zero halo!)
        for (int s = 6; s >= 1; s--)
        {
            float sr = outerR + s * 1.8f;
            using var shBrush = new SolidBrush(Color.FromArgb(14, 15, 23, 42));
            g.FillEllipse(shBrush, cx - sr, cy - sr + 2f, sr * 2, sr * 2);
        }

        // 2. Sleek SolidWorks-style frosted-light CAD ring body
        using (var ringBg = new LinearGradientBrush(
            new RectangleF(cx - outerR, cy - outerR, outerR * 2, outerR * 2),
            Color.FromArgb(242, 252, 253, 255),
            Color.FromArgb(242, 236, 242, 249),
            LinearGradientMode.Vertical))
        {
            g.FillEllipse(ringBg, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
        }

        // 3. Highlight active hovered wedge in crisp CAD Sky Blue gradient + subtle spoke dividers
        for (int i = 0; i < _directionCount; i++)
        {
            float startDeg = -90f + i * sliceDeg - sliceDeg * 0.5f;
            if (i == _hoveredSector)
            {
                using var path = new GraphicsPath();
                path.AddPie(cx - outerR + 1f, cy - outerR + 1f, (outerR - 1f) * 2, (outerR - 1f) * 2, startDeg, sliceDeg);
                using var hotBrush = new LinearGradientBrush(
                    new RectangleF(cx - outerR, cy - outerR, outerR * 2, outerR * 2),
                    Color.FromArgb(245, 14, 165, 233),
                    Color.FromArgb(245, 2, 108, 178),
                    LinearGradientMode.ForwardDiagonal);
                g.FillPath(hotBrush, path);

                // Crisp outer arc accent on hovered sector
                using var arcPen = new Pen(Color.FromArgb(255, 3, 105, 161), 2.5f);
                g.DrawArc(arcPen, cx - outerR + 1f, cy - outerR + 1f, (outerR - 1f) * 2, (outerR - 1f) * 2, startDeg, sliceDeg);
            }

            // Ultra-fine subtle spoke line
            double rad = startDeg * Math.PI / 180.0;
            using var divPen = new Pen(Color.FromArgb(95, 148, 163, 184), 0.9f);
            g.DrawLine(divPen,
                cx + (float)(innerR * Math.Cos(rad)), cy + (float)(innerR * Math.Sin(rad)),
                cx + (float)((outerR - 1f) * Math.Cos(rad)), cy + (float)((outerR - 1f) * Math.Sin(rad)));
        }

        // Crisp thin outer rim
        using (var outerRim = new Pen(Color.FromArgb(220, 148, 163, 184), 1.4f))
        {
            g.DrawEllipse(outerRim, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
        }

        // 4. Crisp Mini Vector CAD Icon + Tiny Barlow micro-label inside each sector (ZERO overlap!)
        float midRingR = (innerR + outerR) * 0.5f;
        float iconSize = _directionCount == 12 ? Math.Clamp((outerR - innerR) * 0.24f, 6.5f, 9.5f) : 10f;
        using var microFont = new Font("Barlow", _directionCount == 12 ? 6.6f : 7.6f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        for (int i = 0; i < _directionCount; i++)
        {
            double midRad = (-90.0 + i * sliceDeg) * Math.PI / 180.0;
            float sx = cx + (float)(midRingR * Math.Cos(midRad));
            float sy = cy + (float)(midRingR * Math.Sin(midRad));

            string lbl = i < _activeSlots.Count ? _activeSlots[i].DisplayLabel : "";
            string cmd = i < _activeSlots.Count ? _activeSlots[i].CommandInternalName : "";
            bool isHot = (i == _hoveredSector);

            // Vector icon slightly above micro-label
            GestureVectorIcons.DrawIcon(g, $"{lbl} {cmd}", sx, sy - 4.5f, iconSize, isHot);

            if (!string.IsNullOrWhiteSpace(lbl))
            {
                string shortLbl = lbl.Length > 8 ? lbl[..8] : lbl;
                using var tb = new SolidBrush(isHot ? Color.White : Color.FromArgb(235, 30, 41, 59));
                g.DrawString(shortLbl, microFont, tb, new RectangleF(sx - 23f, sy + iconSize * 0.55f, 46f, 12f), sf);
            }
        }

        // 5. Sleek Center Hub (Deep Slate-Navy glass circle showing FULL hovered command name in crisp Barlow!)
        using (var hubBg = new LinearGradientBrush(
            new RectangleF(cx - innerR, cy - innerR, innerR * 2, innerR * 2),
            Color.FromArgb(248, 255, 255, 255),
            Color.FromArgb(248, 241, 245, 249),
            LinearGradientMode.Vertical))
        {
            g.FillEllipse(hubBg, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
        }

        using (var hubBorder = new Pen(_hoveredSector >= 0 ? Color.FromArgb(255, 2, 132, 199) : Color.FromArgb(220, 148, 163, 184), _hoveredSector >= 0 ? 2.2f : 1.4f))
        {
            g.DrawEllipse(hubBorder, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
        }

        // Subtle directional pointer dot on the inner hub rim pointing toward active wedge
        if (_hoveredSector >= 0)
        {
            double midRad = (-90.0 + _hoveredSector * sliceDeg) * Math.PI / 180.0;
            float dotX = cx + (float)((innerR - 1f) * Math.Cos(midRad));
            float dotY = cy + (float)((innerR - 1f) * Math.Sin(midRad));
            using var dotBrush = new SolidBrush(Color.FromArgb(255, 2, 132, 199));
            g.FillEllipse(dotBrush, dotX - 4f, dotY - 4f, 8f, 8f);
            g.DrawEllipse(Pens.White, dotX - 4f, dotY - 4f, 8f, 8f);
        }

        using var ctxFont = new Font("Barlow", 7.0f, FontStyle.Bold);
        using var cmdFont = new Font("Barlow", 8.8f, FontStyle.Bold);
        using var sfWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        string ctxTag = _context.ToString().ToUpperInvariant();
        if (_hoveredSector >= 0 && _hoveredSector < _activeSlots.Count && !string.IsNullOrWhiteSpace(_activeSlots[_hoveredSector].DisplayLabel))
        {
            using var ctxBrush = new SolidBrush(Color.FromArgb(190, 100, 116, 139));
            using var cmdBrush = new SolidBrush(Color.FromArgb(255, 15, 23, 42));
            g.DrawString(ctxTag, ctxFont, ctxBrush, new RectangleF(cx - innerR + 6, cy - innerR + 10, (innerR - 6) * 2, 14), sf);
            g.DrawString(_activeSlots[_hoveredSector].DisplayLabel, cmdFont, cmdBrush, new RectangleF(cx - innerR + 5, cy - 10, (innerR - 5) * 2, 32), sfWrap);
        }
        else
        {
            using var titleBrush = new SolidBrush(Color.FromArgb(255, 27, 54, 93));
            using var subBrush = new SolidBrush(Color.FromArgb(180, 100, 116, 139));
            g.DrawString(ctxTag, cmdFont, titleBrush, new RectangleF(cx - innerR + 4, cy - 14, (innerR - 4) * 2, 18), sf);
            g.DrawString("Cancel", ctxFont, subBrush, new RectangleF(cx - innerR + 4, cy + 4, (innerR - 4) * 2, 14), sf);
        }
    }
}
