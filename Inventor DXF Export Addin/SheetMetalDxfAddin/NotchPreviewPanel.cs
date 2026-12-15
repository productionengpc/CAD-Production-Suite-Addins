using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalDxfAddin;

/// <summary>
/// Live GDI+ visual preview of the configured bend-line notch geometry on a sheet metal edge.
/// </summary>
public sealed class NotchPreviewPanel : Panel
{
    private bool _notchesEnabled = true;
    private NotchShape _shape = NotchShape.Triangle;
    private double _widthMm = 2.0;
    private double _depthMm = 1.5;

    public NotchPreviewPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(24, 28, 36);
        BorderStyle = BorderStyle.FixedSingle;
        MinimumSize = new Size(160, 120);
    }

    public void UpdatePreview(bool enabled, NotchShape shape, double widthMm, double depthMm)
    {
        _notchesEnabled = enabled;
        _shape = shape;
        _widthMm = Math.Max(0.1, widthMm);
        _depthMm = Math.Max(0.1, depthMm);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w < 40 || h < 40) return;

        // Subtle CAD grid background
        using (var gridPen = new Pen(Color.FromArgb(35, 42, 54), 1f))
        {
            for (int x = 16; x < w; x += 16) g.DrawLine(gridPen, x, 0, x, h);
            for (int y = 16; y < h; y += 16) g.DrawLine(gridPen, 0, y, w, y);
        }

        float edgeY = h * 0.28f;
        float cx = w * 0.5f;
        float padX = 14f;
        float bottomY = h - 10f;

        // Scale notch proportionally within available preview area
        double effectiveDepthMm = _shape == NotchShape.Circle ? _widthMm * 0.5 : _depthMm;
        float maxDrawW = (w - 2 * padX) * 0.45f;
        float maxDrawD = (bottomY - edgeY) * 0.58f;
        float scale = (float)Math.Min(maxDrawW / _widthMm, maxDrawD / Math.Max(0.1, effectiveDepthMm));
        scale = Math.Clamp(scale, 2f, 45f);

        float drawW = (float)(_widthMm * scale);
        float drawHalfW = drawW * 0.5f;
        float drawD = (float)(effectiveDepthMm * scale);

        // Build closed path representing the sheet metal material below edgeY
        using var sheetPath = new GraphicsPath();
        sheetPath.AddLine(padX, bottomY, padX, edgeY);

        if (!_notchesEnabled)
        {
            sheetPath.AddLine(padX, edgeY, w - padX, edgeY);
        }
        else
        {
            sheetPath.AddLine(padX, edgeY, cx - drawHalfW, edgeY);

            switch (_shape)
            {
                case NotchShape.Triangle:
                    sheetPath.AddLine(cx - drawHalfW, edgeY, cx, edgeY + drawD);
                    sheetPath.AddLine(cx, edgeY + drawD, cx + drawHalfW, edgeY);
                    break;

                case NotchShape.Circle:
                    float r = drawHalfW;
                    sheetPath.AddArc(cx - r, edgeY - r, 2 * r, 2 * r, 180f, -180f);
                    break;

                case NotchShape.USlot:
                    float ur = drawHalfW;
                    float straight = Math.Max(0f, drawD - ur);
                    if (straight > 0.5f)
                    {
                        sheetPath.AddLine(cx - ur, edgeY, cx - ur, edgeY + straight);
                    }
                    sheetPath.AddArc(cx - ur, edgeY + straight - ur, 2 * ur, 2 * ur, 180f, -180f);
                    if (straight > 0.5f)
                    {
                        sheetPath.AddLine(cx + ur, edgeY + straight, cx + ur, edgeY);
                    }
                    break;

                case NotchShape.Rectangle:
                    sheetPath.AddLine(cx - drawHalfW, edgeY, cx - drawHalfW, edgeY + drawD);
                    sheetPath.AddLine(cx - drawHalfW, edgeY + drawD, cx + drawHalfW, edgeY + drawD);
                    sheetPath.AddLine(cx + drawHalfW, edgeY + drawD, cx + drawHalfW, edgeY);
                    break;
            }

            sheetPath.AddLine(cx + drawHalfW, edgeY, w - padX, edgeY);
        }

        sheetPath.AddLine(w - padX, edgeY, w - padX, bottomY);
        sheetPath.CloseFigure();

        using (var fillBrush = new LinearGradientBrush(
            new RectangleF(padX, edgeY, w - 2 * padX, bottomY - edgeY),
            Color.FromArgb(140, 56, 118, 178),
            Color.FromArgb(80, 32, 70, 115),
            LinearGradientMode.Vertical))
        {
            g.FillPath(fillBrush, sheetPath);
        }

        // Draw outer cut profile in bright laser green
        using (var cutPen = new Pen(_notchesEnabled ? Color.FromArgb(72, 230, 145) : Color.FromArgb(140, 165, 190), 2f))
        {
            g.DrawPath(cutPen, sheetPath);
        }

        // Draw bend line (dashed yellow) down the center
        using (var bendPen = new Pen(Color.FromArgb(255, 208, 70), 1.5f) { DashStyle = DashStyle.Dash })
        {
            float bendStartY = _notchesEnabled ? edgeY + drawD + 3f : edgeY + 3f;
            if (bendStartY < bottomY - 4f)
            {
                g.DrawLine(bendPen, cx, bendStartY, cx, bottomY - 3f);
            }
        }

        using var labelFont = new Font("Barlow", 8.5f);
        using var dimBrush = new SolidBrush(Color.FromArgb(225, 232, 242));
        using var dimPen = new Pen(Color.FromArgb(180, 200, 220), 1f);

        if (!_notchesEnabled)
        {
            string disabledText = "Notches Disabled";
            SizeF sz = g.MeasureString(disabledText, labelFont);
            g.DrawString(disabledText, labelFont, dimBrush, (w - sz.Width) * 0.5f, 6f);
            return;
        }

        // Width dimension above edge
        float dimY = Math.Max(14f, edgeY - 12f);
        g.DrawLine(dimPen, cx - drawHalfW, dimY, cx + drawHalfW, dimY);
        g.DrawLine(dimPen, cx - drawHalfW, dimY - 3f, cx - drawHalfW, edgeY - 2f);
        g.DrawLine(dimPen, cx + drawHalfW, dimY - 3f, cx + drawHalfW, edgeY - 2f);

        string wLabel = string.Format(CultureInfo.InvariantCulture, "W={0:0.##}mm", _widthMm);
        SizeF wSz = g.MeasureString(wLabel, labelFont);
        g.DrawString(wLabel, labelFont, dimBrush, cx - wSz.Width * 0.5f, Math.Max(1f, dimY - wSz.Height));

        // Depth dimension to right of notch
        float dimX = Math.Min(w - padX - 4f, cx + drawHalfW + 10f);
        g.DrawLine(dimPen, dimX, edgeY, dimX, edgeY + drawD);
        g.DrawLine(dimPen, dimX - 3f, edgeY, dimX + 3f, edgeY);
        g.DrawLine(dimPen, dimX - 3f, edgeY + drawD, dimX + 3f, edgeY + drawD);

        string dLabel = string.Format(CultureInfo.InvariantCulture, "D={0:0.##}mm", effectiveDepthMm);
        SizeF dSz = g.MeasureString(dLabel, labelFont);
        float dTextX = Math.Min(w - dSz.Width - 3f, dimX + 4f);
        float dTextY = edgeY + (drawD - dSz.Height) * 0.5f;
        g.DrawString(dLabel, labelFont, dimBrush, dTextX, dTextY);
    }
}
