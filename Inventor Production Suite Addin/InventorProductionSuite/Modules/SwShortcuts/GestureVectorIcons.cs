using System.Drawing;
using System.Drawing.Drawing2D;
using Color = System.Drawing.Color;

namespace InventorProductionSuite.Modules.SwShortcuts;

/// <summary>
/// Crisp vector mini-icons (16x16..20x20) drawn inside each sector of the SolidWorks-style
/// Mouse Gesture Wheel so all 12 directions are instantly recognizable without overlapping text.
/// </summary>
public static class GestureVectorIcons
{
    public static void DrawIcon(Graphics g, string labelOrCmd, float cx, float cy, float r, bool active)
    {
        string key = (labelOrCmd ?? "").ToLowerInvariant();
        Color primary = active ? Color.White : Color.FromArgb(255, 27, 54, 93);
        Color accent = active ? Color.FromArgb(255, 254, 240, 138) : Color.FromArgb(255, 2, 132, 199);
        Color warm = active ? Color.FromArgb(255, 254, 215, 170) : Color.FromArgb(255, 234, 88, 12);

        using var pen = new Pen(primary, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var accPen = new Pen(accent, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var warmPen = new Pen(warm, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fillAcc = new SolidBrush(accent);
        using var fillWarm = new SolidBrush(warm);

        if (key.Contains("circle"))
        {
            g.DrawEllipse(accPen, cx - r * 0.72f, cy - r * 0.72f, r * 1.44f, r * 1.44f);
            g.FillEllipse(fillWarm, cx - 1.6f, cy - 1.6f, 3.2f, 3.2f);
        }
        else if (key.Contains("line") && !key.Contains("linear"))
        {
            g.DrawLine(accPen, cx - r * 0.7f, cy + r * 0.65f, cx + r * 0.7f, cy - r * 0.65f);
            g.FillRectangle(fillWarm, cx - r * 0.7f - 1.5f, cy + r * 0.65f - 1.5f, 3f, 3f);
            g.FillRectangle(fillWarm, cx + r * 0.7f - 1.5f, cy - r * 0.65f - 1.5f, 3f, 3f);
        }
        else if (key.Contains("dim") || key.Contains("model item"))
        {
            g.DrawLine(pen, cx - r * 0.75f, cy - r * 0.4f, cx - r * 0.75f, cy + r * 0.55f);
            g.DrawLine(pen, cx + r * 0.75f, cy - r * 0.4f, cx + r * 0.75f, cy + r * 0.55f);
            g.DrawLine(accPen, cx - r * 0.68f, cy + r * 0.1f, cx + r * 0.68f, cy + r * 0.1f);
            g.DrawLine(accPen, cx - r * 0.68f, cy + r * 0.1f, cx - r * 0.35f, cy - r * 0.18f);
            g.DrawLine(accPen, cx + r * 0.68f, cy + r * 0.1f, cx + r * 0.35f, cy - r * 0.18f);
        }
        else if (key.Contains("center rect"))
        {
            g.DrawRectangle(accPen, cx - r * 0.72f, cy - r * 0.52f, r * 1.44f, r * 1.04f);
            g.FillEllipse(fillWarm, cx - 1.8f, cy - 1.8f, 3.6f, 3.6f);
        }
        else if (key.Contains("rect"))
        {
            g.DrawRectangle(accPen, cx - r * 0.72f, cy - r * 0.52f, r * 1.44f, r * 1.04f);
            g.FillRectangle(fillWarm, cx - r * 0.72f - 1.5f, cy + r * 0.52f - 1.5f, 3f, 3f);
            g.FillRectangle(fillWarm, cx + r * 0.72f - 1.5f, cy - r * 0.52f - 1.5f, 3f, 3f);
        }
        else if (key.Contains("trim"))
        {
            g.DrawLine(accPen, cx - r * 0.7f, cy - r * 0.6f, cx + r * 0.7f, cy + r * 0.6f);
            g.DrawLine(warmPen, cx - r * 0.7f, cy + r * 0.6f, cx + r * 0.7f, cy - r * 0.6f);
        }
        else if (key.Contains("offset"))
        {
            g.DrawLines(pen, new[] { new PointF(cx - r * 0.7f, cy - r * 0.6f), new PointF(cx - r * 0.7f, cy + r * 0.6f), new PointF(cx + r * 0.7f, cy + r * 0.6f) });
            g.DrawLines(accPen, new[] { new PointF(cx - r * 0.22f, cy - r * 0.6f), new PointF(cx - r * 0.22f, cy + r * 0.15f), new PointF(cx + r * 0.7f, cy + r * 0.15f) });
        }
        else if (key.Contains("spline"))
        {
            g.DrawBezier(accPen,
                new PointF(cx - r * 0.75f, cy + r * 0.55f),
                new PointF(cx - r * 0.2f, cy - r * 1.1f),
                new PointF(cx + r * 0.2f, cy + r * 1.1f),
                new PointF(cx + r * 0.75f, cy - r * 0.55f));
        }
        else if (key.Contains("measure"))
        {
            g.DrawRectangle(warmPen, cx - r * 0.7f, cy - r * 0.35f, r * 1.4f, r * 0.75f);
            g.DrawLine(pen, cx - r * 0.35f, cy - r * 0.35f, cx - r * 0.35f, cy + r * 0.05f);
            g.DrawLine(pen, cx, cy - r * 0.35f, cx, cy + r * 0.15f);
            g.DrawLine(pen, cx + r * 0.35f, cy - r * 0.35f, cx + r * 0.35f, cy + r * 0.05f);
        }
        else if (key.Contains("normal") || key.Contains("look"))
        {
            g.DrawRectangle(accPen, cx - r * 0.52f, cy - r * 0.65f, r * 1.04f, r * 1.3f);
            using var dash = new Pen(warm, 1.3f) { DashStyle = DashStyle.Dash };
            g.DrawLine(dash, cx, cy - r * 0.8f, cx, cy + r * 0.8f);
        }
        else if (key.Contains("iso") || key.Contains("home"))
        {
            PointF[] hex =
            {
                new(cx, cy - r * 0.75f), new(cx + r * 0.68f, cy - r * 0.36f),
                new(cx + r * 0.68f, cy + r * 0.38f), new(cx, cy + r * 0.76f),
                new(cx - r * 0.68f, cy + r * 0.38f), new(cx - r * 0.68f, cy - r * 0.36f)
            };
            g.DrawPolygon(pen, hex);
            g.DrawLine(accPen, cx, cy, cx, cy + r * 0.75f);
            g.DrawLine(accPen, cx, cy, cx + r * 0.68f, cy - r * 0.36f);
            g.DrawLine(accPen, cx, cy, cx - r * 0.68f, cy - r * 0.36f);
        }
        else if (key.Contains("flange") || key.Contains("flatten"))
        {
            g.DrawLines(warmPen, new[]
            {
                new PointF(cx - r * 0.65f, cy - r * 0.65f),
                new PointF(cx - r * 0.65f, cy + r * 0.55f),
                new PointF(cx + r * 0.7f, cy + r * 0.55f)
            });
            g.DrawLine(accPen, cx - r * 0.2f, cy - r * 0.25f, cx + r * 0.55f, cy - r * 0.25f);
        }
        else if (key.Contains("extrude"))
        {
            g.DrawRectangle(pen, cx - r * 0.62f, cy - r * 0.1f, r * 1.24f, r * 0.72f);
            g.DrawLine(warmPen, cx, cy + r * 0.1f, cx, cy - r * 0.75f);
            g.DrawLine(warmPen, cx - r * 0.32f, cy - r * 0.42f, cx, cy - r * 0.75f);
            g.DrawLine(warmPen, cx + r * 0.32f, cy - r * 0.42f, cx, cy - r * 0.75f);
        }
        else if (key.Contains("fillet"))
        {
            g.DrawLine(pen, cx - r * 0.7f, cy + r * 0.65f, cx - r * 0.7f, cy - r * 0.1f);
            g.DrawLine(pen, cx + r * 0.1f, cy - r * 0.7f, cx + r * 0.7f, cy - r * 0.7f);
            g.DrawArc(accPen, cx - r * 0.7f, cy - r * 0.7f, r * 1.4f, r * 1.4f, 180, 90);
        }
        else if (key.Contains("chamfer"))
        {
            g.DrawLines(pen, new[]
            {
                new PointF(cx - r * 0.7f, cy + r * 0.65f),
                new PointF(cx - r * 0.7f, cy - r * 0.15f),
                new PointF(cx - r * 0.15f, cy - r * 0.7f),
                new PointF(cx + r * 0.7f, cy - r * 0.7f)
            });
            g.DrawLine(warmPen, cx - r * 0.7f, cy - r * 0.15f, cx - r * 0.15f, cy - r * 0.7f);
        }
        else if (key.Contains("zoom") || key.Contains("fit") || key.Contains("inspect"))
        {
            g.DrawEllipse(accPen, cx - r * 0.65f, cy - r * 0.65f, r * 1.0f, r * 1.0f);
            g.DrawLine(pen, cx + r * 0.22f, cy + r * 0.22f, cx + r * 0.72f, cy + r * 0.72f);
        }
        else if (key.Contains("linear") || key.Contains("circular") || key.Contains("pat"))
        {
            float d = r * 0.42f;
            g.FillRectangle(fillAcc, cx - d * 1.4f, cy - d * 1.4f, d, d);
            g.FillRectangle(fillAcc, cx + d * 0.4f, cy - d * 1.4f, d, d);
            g.FillRectangle(fillAcc, cx - d * 1.4f, cy + d * 0.4f, d, d);
            g.FillRectangle(fillWarm, cx + d * 0.4f, cy + d * 0.4f, d, d);
        }
        else if (key.Contains("mirror"))
        {
            using var dash = new Pen(primary, 1.2f) { DashStyle = DashStyle.Dash };
            g.DrawLine(dash, cx, cy - r * 0.75f, cx, cy + r * 0.75f);
            g.DrawPolygon(accPen, new[] { new PointF(cx - r * 0.2f, cy - r * 0.5f), new PointF(cx - r * 0.75f, cy), new PointF(cx - r * 0.2f, cy + r * 0.5f) });
            g.DrawPolygon(warmPen, new[] { new PointF(cx + r * 0.2f, cy - r * 0.5f), new PointF(cx + r * 0.75f, cy), new PointF(cx + r * 0.2f, cy + r * 0.5f) });
        }
        else if (key.Contains("mate") || key.Contains("constr") || key.Contains("joint"))
        {
            // Paperclip / link symbol
            g.DrawArc(accPen, cx - r * 0.6f, cy - r * 0.4f, r * 0.75f, r * 0.8f, 90, 180);
            g.DrawArc(warmPen, cx - r * 0.15f, cy - r * 0.4f, r * 0.75f, r * 0.8f, 270, 180);
            g.DrawLine(pen, cx - r * 0.2f, cy, cx + r * 0.2f, cy);
        }
        else if (key.Contains("centermark"))
        {
            g.DrawEllipse(accPen, cx - r * 0.45f, cy - r * 0.45f, r * 0.9f, r * 0.9f);
            g.DrawLine(pen, cx - r * 0.75f, cy, cx + r * 0.75f, cy);
            g.DrawLine(pen, cx, cy - r * 0.75f, cx, cy + r * 0.75f);
        }
        else if (key.Contains("section"))
        {
            g.DrawLine(pen, cx, cy - r * 0.72f, cx, cy + r * 0.72f);
            g.DrawLine(warmPen, cx, cy - r * 0.55f, cx + r * 0.55f, cy - r * 0.55f);
            g.DrawLine(warmPen, cx, cy + r * 0.55f, cx + r * 0.55f, cy + r * 0.55f);
        }
        else if (key.Contains("finish") || key.Contains("sketch"))
        {
            g.DrawLines(accPen, new[] { new PointF(cx - r * 0.65f, cy + r * 0.05f), new PointF(cx - r * 0.15f, cy + r * 0.55f), new PointF(cx + r * 0.68f, cy - r * 0.52f) });
        }
        else if (key.Contains("rebuild"))
        {
            g.DrawArc(accPen, cx - r * 0.62f, cy - r * 0.62f, r * 1.24f, r * 1.24f, 30, 300);
            g.FillEllipse(fillWarm, cx + r * 0.32f, cy - r * 0.45f, 3.6f, 3.6f);
        }
        else if (key.Contains("rotate"))
        {
            g.DrawArc(accPen, cx - r * 0.62f, cy - r * 0.62f, r * 1.24f, r * 1.24f, 45, 270);
        }
        else if (key.Contains("note"))
        {
            using var f = new Font("Barlow", Math.Max(7.5f, r * 1.15f), FontStyle.Bold);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var br = new SolidBrush(primary);
            g.DrawString("A", f, br, new RectangleF(cx - r, cy - r, r * 2, r * 2), sf);
        }
        else if (key.Contains("bom") || key.Contains("list"))
        {
            g.DrawRectangle(pen, cx - r * 0.65f, cy - r * 0.55f, r * 1.3f, r * 1.1f);
            g.DrawLine(accPen, cx - r * 0.65f, cy - r * 0.15f, cx + r * 0.65f, cy - r * 0.15f);
            g.DrawLine(pen, cx - r * 0.15f, cy - r * 0.55f, cx - r * 0.15f, cy + r * 0.55f);
        }
        else
        {
            // Clean default command glyph (box + accent dot)
            g.DrawRectangle(pen, cx - r * 0.58f, cy - r * 0.52f, r * 1.16f, r * 1.04f);
            g.FillEllipse(fillAcc, cx - 2.2f, cy - 2.2f, 4.4f, 4.4f);
        }
    }
}
