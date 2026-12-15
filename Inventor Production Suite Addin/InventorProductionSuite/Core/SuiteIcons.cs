using System.Drawing;
using System.Drawing.Drawing2D;

namespace InventorProductionSuite.Core;

/// <summary>
/// Procedural 32-bit transparent vector icon generator for the new Design &amp; Production Suite buttons.
/// Uses SheetMetalDxfAddin.PictureDispConverter for HICON -> IPictureDisp conversion.
/// </summary>
public static class SuiteIcons
{
    public static object? TryToIPictureDisp(Func<Bitmap> factory)
    {
        try
        {
            using Bitmap bmp = factory();
            return SheetMetalDxfAddin.PictureDispConverter.ToIPictureDisp(bmp);
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"Icon creation failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Green shield with checkmark for DFM &amp; Design Check.</summary>
    public static Bitmap CreateDfmIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        PointF[] shield =
        {
            new(16 * s, 2.5f * s),
            new(27.5f * s, 6.5f * s),
            new(26.5f * s, 17.5f * s),
            new(16 * s, 29.5f * s),
            new(5.5f * s, 17.5f * s),
            new(4.5f * s, 6.5f * s)
        };

        using var fill = new LinearGradientBrush(new RectangleF(4 * s, 2 * s, 24 * s, 28 * s),
            Color.FromArgb(255, 34, 197, 94), Color.FromArgb(255, 21, 128, 61), LinearGradientMode.Vertical);
        using var border = new Pen(Color.FromArgb(255, 14, 78, 38), Math.Max(1.2f, 1.8f * s)) { LineJoin = LineJoin.Round };
        using var check = new Pen(Color.White, Math.Max(1.8f, 3.0f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        g.FillPolygon(fill, shield);
        g.DrawPolygon(border, shield);
        g.DrawLines(check, new[] { new PointF(10.5f * s, 15.8f * s), new PointF(14.5f * s, 20.0f * s), new PointF(22.0f * s, 11.2f * s) });
        return bmp;
    }

    /// <summary>Grid / table icon for Bulk iProperties &amp; Routing Manager.</summary>
    public static Bitmap CreatePropertiesIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        var rect = new RectangleF(3.5f * s, 4.5f * s, 25 * s, 23 * s);
        using var bg = new SolidBrush(Color.White);
        using var hdr = new SolidBrush(Color.FromArgb(255, 37, 99, 235));
        using var stripe = new SolidBrush(Color.FromArgb(255, 219, 234, 254));
        using var border = new Pen(Color.FromArgb(255, 30, 58, 138), Math.Max(1.2f, 1.6f * s));
        using var grid = new Pen(Color.FromArgb(255, 147, 197, 253), Math.Max(0.8f, 1.0f * s));

        g.FillRectangle(bg, rect);
        g.FillRectangle(hdr, rect.X, rect.Y, rect.Width, 6.5f * s);
        g.FillRectangle(stripe, rect.X, rect.Y + 12.5f * s, rect.Width, 5.5f * s);
        g.DrawLine(grid, rect.X + 9 * s, rect.Y + 6.5f * s, rect.X + 9 * s, rect.Bottom);
        g.DrawLine(grid, rect.X + 18 * s, rect.Y + 6.5f * s, rect.X + 18 * s, rect.Bottom);
        g.DrawLine(grid, rect.X, rect.Y + 12.5f * s, rect.Right, rect.Y + 12.5f * s);
        g.DrawLine(grid, rect.X, rect.Y + 18 * s, rect.Right, rect.Y + 18 * s);
        g.DrawRectangle(border, rect.X, rect.Y, rect.Width, rect.Height);
        return bmp;
    }

    /// <summary>Spreadsheet + dollar badge icon for Production BOM &amp; Costing.</summary>
    public static Bitmap CreateBomIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        var doc = new RectangleF(4 * s, 3 * s, 19 * s, 25 * s);
        using var bg = new SolidBrush(Color.White);
        using var hdr = new SolidBrush(Color.FromArgb(255, 15, 118, 110));
        using var border = new Pen(Color.FromArgb(255, 19, 78, 74), Math.Max(1.2f, 1.5f * s));
        using var linePen = new Pen(Color.FromArgb(255, 148, 163, 184), Math.Max(1.0f, 1.5f * s));

        g.FillRectangle(bg, doc);
        g.FillRectangle(hdr, doc.X, doc.Y, doc.Width, 5.5f * s);
        g.DrawLine(linePen, 7 * s, 12 * s, 20 * s, 12 * s);
        g.DrawLine(linePen, 7 * s, 16.5f * s, 20 * s, 16.5f * s);
        g.DrawLine(linePen, 7 * s, 21 * s, 15 * s, 21 * s);
        g.DrawRectangle(border, doc.X, doc.Y, doc.Width, doc.Height);

        // Gold coin badge
        var coin = new RectangleF(16.5f * s, 16.5f * s, 13 * s, 13 * s);
        using var coinBrush = new LinearGradientBrush(coin, Color.FromArgb(255, 250, 204, 21), Color.FromArgb(255, 202, 138, 4), LinearGradientMode.Vertical);
        using var coinBorder = new Pen(Color.FromArgb(255, 133, 77, 14), Math.Max(1.0f, 1.4f * s));
        g.FillEllipse(coinBrush, coin);
        g.DrawEllipse(coinBorder, coin);

        using var fnt = new Font("Barlow", Math.Max(6f, 8.5f * s), FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("$", fnt, Brushes.White, coin, sf);
        return bmp;
    }

    /// <summary>Nested rectangles on raw sheet icon for 2D Sheet Nesting.</summary>
    public static Bitmap CreateNestingIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        var sheet = new RectangleF(2.5f * s, 5.5f * s, 27 * s, 21 * s);
        using var sheetBg = new SolidBrush(Color.FromArgb(255, 226, 232, 240));
        using var sheetBorder = new Pen(Color.FromArgb(255, 51, 65, 85), Math.Max(1.2f, 1.6f * s));
        g.FillRectangle(sheetBg, sheet);

        using var b1 = new SolidBrush(Color.FromArgb(255, 59, 130, 246));
        using var b2 = new SolidBrush(Color.FromArgb(255, 16, 185, 129));
        using var b3 = new SolidBrush(Color.FromArgb(255, 245, 158, 11));
        using var b4 = new SolidBrush(Color.FromArgb(255, 139, 92, 246));
        using var pPen = new Pen(Color.FromArgb(255, 30, 41, 59), Math.Max(0.8f, 1.0f * s));

        void DrawPart(Brush b, float x, float y, float w, float h)
        {
            g.FillRectangle(b, x * s, y * s, w * s, h * s);
            g.DrawRectangle(pPen, x * s, y * s, w * s, h * s);
        }

        DrawPart(b1, 4.5f, 7.5f, 12.5f, 9f);
        DrawPart(b2, 18.2f, 7.5f, 9.3f, 9f);
        DrawPart(b3, 4.5f, 17.8f, 8.5f, 6.8f);
        DrawPart(b4, 14.2f, 17.8f, 13.3f, 6.8f);
        g.DrawRectangle(sheetBorder, sheet.X, sheet.Y, sheet.Width, sheet.Height);
        return bmp;
    }

    /// <summary>Structural tube + bolt icon for Weldment &amp; Hardware Kitting.</summary>
    public static Bitmap CreateWeldmentKitIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        // Angled structural hollow section
        PointF[] tube =
        {
            new(3.5f * s, 21f * s),
            new(18f * s, 5.5f * s),
            new(26.5f * s, 5.5f * s),
            new(12f * s, 21f * s)
        };
        using var tubeBrush = new LinearGradientBrush(new RectangleF(3 * s, 5 * s, 24 * s, 17 * s),
            Color.FromArgb(255, 100, 116, 139), Color.FromArgb(255, 51, 65, 85), LinearGradientMode.ForwardDiagonal);
        using var tubePen = new Pen(Color.FromArgb(255, 15, 23, 42), Math.Max(1.1f, 1.5f * s)) { LineJoin = LineJoin.Round };
        g.FillPolygon(tubeBrush, tube);
        g.DrawPolygon(tubePen, tube);

        // Orange hex nut/bolt badge in bottom right
        PointF[] hex = new PointF[6];
        float cx = 22.5f * s, cy = 22f * s, r = 6.8f * s;
        for (int i = 0; i < 6; i++)
        {
            double ang = (Math.PI / 3.0) * i - Math.PI / 6.0;
            hex[i] = new PointF(cx + (float)(r * Math.Cos(ang)), cy + (float)(r * Math.Sin(ang)));
        }
        using var hexBrush = new SolidBrush(Color.FromArgb(255, 234, 88, 12));
        using var hexPen = new Pen(Color.FromArgb(255, 124, 45, 18), Math.Max(1.0f, 1.3f * s));
        g.FillPolygon(hexBrush, hex);
        g.DrawPolygon(hexPen, hex);
        g.FillEllipse(Brushes.White, cx - 2.3f * s, cy - 2.3f * s, 4.6f * s, 4.6f * s);
        return bmp;
    }

    /// <summary>Rocket / package box icon for One-Click Production Release Packager.</summary>
    public static Bitmap CreateReleasePackIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        // Isometric production box
        PointF[] top = { new(16 * s, 3 * s), new(28 * s, 9.5f * s), new(16 * s, 16 * s), new(4 * s, 9.5f * s) };
        PointF[] left = { new(4 * s, 9.5f * s), new(16 * s, 16 * s), new(16 * s, 29 * s), new(4 * s, 22.5f * s) };
        PointF[] right = { new(28 * s, 9.5f * s), new(16 * s, 16 * s), new(16 * s, 29 * s), new(28 * s, 22.5f * s) };

        using var topB = new SolidBrush(Color.FromArgb(255, 96, 165, 250));
        using var leftB = new SolidBrush(Color.FromArgb(255, 37, 99, 235));
        using var rightB = new SolidBrush(Color.FromArgb(255, 29, 78, 216));
        using var pen = new Pen(Color.FromArgb(255, 15, 23, 42), Math.Max(1.1f, 1.5f * s)) { LineJoin = LineJoin.Round };

        g.FillPolygon(topB, top);
        g.FillPolygon(leftB, left);
        g.FillPolygon(rightB, right);
        g.DrawPolygon(pen, top);
        g.DrawPolygon(pen, left);
        g.DrawPolygon(pen, right);

        // Bright green launch/check arrow on top
        using var accent = new Pen(Color.FromArgb(255, 74, 222, 128), Math.Max(1.6f, 2.6f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(accent, 11 * s, 9.5f * s, 21 * s, 9.5f * s);
        g.DrawLine(accent, 17.5f * s, 6.5f * s, 21 * s, 9.5f * s);
        g.DrawLine(accent, 17.5f * s, 12.5f * s, 21 * s, 9.5f * s);
        return bmp;
    }

    /// <summary>Red/Green diff arrows for ECO / Revision Diff &amp; Delta Release.</summary>
    public static Bitmap CreateEcoDiffIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var oldDoc = new SolidBrush(Color.FromArgb(255, 226, 232, 240));
        using var newDoc = new SolidBrush(Color.White);
        using var pen = new Pen(Color.FromArgb(255, 30, 41, 59), Math.Max(1.1f, 1.4f * s));
        g.FillRectangle(oldDoc, 3 * s, 3 * s, 15 * s, 19 * s);
        g.DrawRectangle(pen, 3 * s, 3 * s, 15 * s, 19 * s);
        g.FillRectangle(newDoc, 13 * s, 10 * s, 16 * s, 19 * s);
        g.DrawRectangle(pen, 13 * s, 10 * s, 16 * s, 19 * s);

        using var plusPen = new Pen(Color.FromArgb(255, 22, 163, 74), Math.Max(1.5f, 2.2f * s));
        g.DrawLine(plusPen, 17 * s, 17 * s, 25 * s, 17 * s);
        g.DrawLine(plusPen, 21 * s, 13 * s, 21 * s, 21 * s);
        using var minusPen = new Pen(Color.FromArgb(255, 220, 38, 38), Math.Max(1.5f, 2.2f * s));
        g.DrawLine(minusPen, 17 * s, 24.5f * s, 25 * s, 24.5f * s);
        return bmp;
    }

    /// <summary>Laser beam etching text on plate for DXF Etch Marker.</summary>
    public static Bitmap CreateEtchMarkIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var plate = new SolidBrush(Color.FromArgb(255, 71, 85, 105));
        using var border = new Pen(Color.FromArgb(255, 15, 23, 42), Math.Max(1.1f, 1.4f * s));
        g.FillRectangle(plate, 3 * s, 13 * s, 26 * s, 15 * s);
        g.DrawRectangle(border, 3 * s, 13 * s, 26 * s, 15 * s);

        using var beam = new Pen(Color.FromArgb(255, 239, 68, 68), Math.Max(1.4f, 2.0f * s));
        g.DrawLine(beam, 16 * s, 2 * s, 16 * s, 15 * s);
        using var glow = new SolidBrush(Color.FromArgb(255, 250, 204, 21));
        g.FillEllipse(glow, 13.5f * s, 12.5f * s, 5 * s, 5 * s);

        using var fnt = new Font("Barlow", Math.Max(6f, 8.2f * s), FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("ID#", fnt, Brushes.LawnGreen, new RectangleF(3 * s, 16 * s, 26 * s, 11 * s), sf);
        return bmp;
    }

    /// <summary>Clipboard + barcode stripes for Shop-Floor Job Traveler.</summary>
    public static Bitmap CreateTravelerIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var bg = new SolidBrush(Color.White);
        using var clip = new SolidBrush(Color.FromArgb(255, 37, 99, 235));
        using var border = new Pen(Color.FromArgb(255, 30, 58, 138), Math.Max(1.1f, 1.5f * s));
        g.FillRectangle(bg, 5 * s, 5 * s, 22 * s, 24 * s);
        g.DrawRectangle(border, 5 * s, 5 * s, 22 * s, 24 * s);
        g.FillRectangle(clip, 10.5f * s, 2.5f * s, 11 * s, 5 * s);

        // Barcode bars at bottom
        using var bar = new SolidBrush(Color.FromArgb(255, 15, 23, 42));
        float[] xs = { 8, 10.5f, 12.5f, 15.5f, 17.5f, 20, 22.5f };
        float[] ws = { 1.4f, 0.9f, 1.8f, 1.0f, 1.6f, 0.9f, 1.5f };
        for (int i = 0; i < xs.Length; i++)
            g.FillRectangle(bar, xs[i] * s, 18.5f * s, ws[i] * s, 7.5f * s);

        using var chk = new Pen(Color.FromArgb(255, 22, 163, 74), Math.Max(1.2f, 1.8f * s));
        g.DrawLines(chk, new[] { new PointF(8.5f * s, 12.5f * s), new PointF(11 * s, 15 * s), new PointF(15 * s, 10 * s) });
        using var ln = new Pen(Color.FromArgb(255, 100, 116, 139), Math.Max(1f, 1.4f * s));
        g.DrawLine(ln, 17 * s, 12.5f * s, 24 * s, 12.5f * s);
        return bmp;
    }

    /// <summary>Press-brake punch &amp; V-die silhouette for Machine Capacity Planner.</summary>
    public static Bitmap CreateBrakePlannerIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        // Upper Punch
        PointF[] punch = { new(11 * s, 3 * s), new(21 * s, 3 * s), new(21 * s, 10 * s), new(16 * s, 16 * s), new(11 * s, 10 * s) };
        using var punchB = new SolidBrush(Color.FromArgb(255, 234, 88, 12));
        using var pen = new Pen(Color.FromArgb(255, 30, 41, 59), Math.Max(1.1f, 1.5f * s)) { LineJoin = LineJoin.Round };
        g.FillPolygon(punchB, punch);
        g.DrawPolygon(pen, punch);

        // Lower V-Die
        PointF[] die = { new(4 * s, 18 * s), new(12 * s, 18 * s), new(16 * s, 23 * s), new(20 * s, 18 * s), new(28 * s, 18 * s), new(28 * s, 29 * s), new(4 * s, 29 * s) };
        using var dieB = new SolidBrush(Color.FromArgb(255, 51, 65, 85));
        g.FillPolygon(dieB, die);
        g.DrawPolygon(pen, die);
        return bmp;
    }

    /// <summary>Crosshair + hole diameter caliper for PEM / Tap Hole Validator.</summary>
    public static Bitmap CreatePemHoleIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var outer = new SolidBrush(Color.FromArgb(255, 14, 165, 233));
        using var border = new Pen(Color.FromArgb(255, 12, 74, 110), Math.Max(1.2f, 1.6f * s));
        g.FillEllipse(outer, 4 * s, 4 * s, 24 * s, 24 * s);
        g.DrawEllipse(border, 4 * s, 4 * s, 24 * s, 24 * s);
        g.FillEllipse(Brushes.White, 10 * s, 10 * s, 12 * s, 12 * s);
        g.DrawEllipse(border, 10 * s, 10 * s, 12 * s, 12 * s);

        using var cross = new Pen(Color.FromArgb(255, 220, 38, 38), Math.Max(1.0f, 1.4f * s));
        g.DrawLine(cross, 16 * s, 2 * s, 16 * s, 30 * s);
        g.DrawLine(cross, 2 * s, 16 * s, 30 * s, 16 * s);
        return bmp;
    }

    /// <summary>Wooden shipping crate + CG target for Packing &amp; Crating Sheet.</summary>
    public static Bitmap CreatePackingCgIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var crate = new SolidBrush(Color.FromArgb(255, 217, 155, 67));
        using var slat = new Pen(Color.FromArgb(255, 120, 74, 22), Math.Max(1.2f, 1.8f * s));
        g.FillRectangle(crate, 4 * s, 5 * s, 24 * s, 22 * s);
        g.DrawRectangle(slat, 4 * s, 5 * s, 24 * s, 22 * s);
        g.DrawLine(slat, 4 * s, 5 * s, 28 * s, 27 * s);
        g.DrawLine(slat, 28 * s, 5 * s, 4 * s, 27 * s);

        // CG black/white quadrants symbol
        var cg = new RectangleF(11 * s, 11 * s, 10 * s, 10 * s);
        g.FillEllipse(Brushes.White, cg);
        g.FillPie(Brushes.Black, cg.X, cg.Y, cg.Width, cg.Height, 0, 90);
        g.FillPie(Brushes.Black, cg.X, cg.Y, cg.Width, cg.Height, 180, 90);
        g.DrawEllipse(Pens.Black, cg);
        return bmp;
    }

    /// <summary>Drawing blueprint + magnifying glass for Drawing Quality Auditor.</summary>
    public static Bitmap CreateDrawingAuditIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var bp = new SolidBrush(Color.FromArgb(255, 29, 78, 216));
        using var line = new Pen(Color.White, Math.Max(1.0f, 1.2f * s));
        g.FillRectangle(bp, 3 * s, 4 * s, 22 * s, 18 * s);
        g.DrawRectangle(line, 5.5f * s, 6.5f * s, 17 * s, 13 * s);
        g.DrawLine(line, 5.5f * s, 15 * s, 22.5f * s, 15 * s);

        // Magnifier
        using var lens = new SolidBrush(Color.FromArgb(230, 254, 240, 138));
        using var rim = new Pen(Color.FromArgb(255, 15, 23, 42), Math.Max(1.6f, 2.2f * s));
        g.FillEllipse(lens, 16 * s, 15 * s, 11 * s, 11 * s);
        g.DrawEllipse(rim, 16 * s, 15 * s, 11 * s, 11 * s);
        g.DrawLine(rim, 25.5f * s, 24.5f * s, 29.5f * s, 28.5f * s);
        return bmp;
    }

    /// <summary>12-sector radial mouse gesture wheel icon for SolidWorks-style Mouse Gestures &amp; Shortcuts.</summary>
    public static Bitmap CreateMouseGestureIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;

        using var ringBg = new SolidBrush(Color.FromArgb(255, 30, 41, 59));
        using var ringRim = new Pen(Color.FromArgb(255, 56, 189, 248), Math.Max(1.2f, 1.8f * s));
        g.FillEllipse(ringBg, 3 * s, 3 * s, 26 * s, 26 * s);

        // Highlight top-right wedge (active gesture)
        using var activeWedge = new SolidBrush(Color.FromArgb(255, 2, 132, 199));
        g.FillPie(activeWedge, 3.5f * s, 3.5f * s, 25 * s, 25 * s, -75, 45);
        g.DrawEllipse(ringRim, 3 * s, 3 * s, 26 * s, 26 * s);

        // Radial spokes
        using var spoke = new Pen(Color.FromArgb(200, 148, 163, 184), Math.Max(0.8f, 1.0f * s));
        for (int i = 0; i < 8; i++)
        {
            double rad = i * Math.PI / 4.0;
            g.DrawLine(spoke,
                16 * s + (float)(5.5 * s * Math.Cos(rad)), 16 * s + (float)(5.5 * s * Math.Sin(rad)),
                16 * s + (float)(12.5 * s * Math.Cos(rad)), 16 * s + (float)(12.5 * s * Math.Sin(rad)));
        }

        // Center white hub + cursor arrow
        g.FillEllipse(Brushes.White, 11 * s, 11 * s, 10 * s, 10 * s);
        using var hubRim = new Pen(Color.FromArgb(255, 15, 23, 42), Math.Max(1.0f, 1.3f * s));
        g.DrawEllipse(hubRim, 11 * s, 11 * s, 10 * s, 10 * s);
        using var arrow = new Pen(Color.FromArgb(255, 250, 204, 21), Math.Max(1.4f, 2.0f * s)) { EndCap = LineCap.ArrowAnchor };
        g.DrawLine(arrow, 16 * s, 16 * s, 22 * s, 10 * s);
        return bmp;
    }
}
