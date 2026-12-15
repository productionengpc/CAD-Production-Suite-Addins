using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Converts System.Drawing Bitmaps/Icons into COM IPictureDisp objects for Inventor 2025 (.NET 8)
/// ribbon buttons without requiring legacy .NET Framework AxHost.
/// </summary>
public static class PictureDispConverter
{
    private const int PictTypeBitmap = 1;
    private const int PictTypeIcon = 3;
    private static readonly Guid IidIPictureDisp = new("7BF80981-BF32-101A-8BBB-00AA00300CAB");

    [StructLayout(LayoutKind.Sequential)]
    private struct PictDescBitmap
    {
        public int cbSizeOfStruct;
        public int picType;
        public IntPtr hbitmap;
        public IntPtr hpal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PictDescIcon
    {
        public int cbSizeOfStruct;
        public int picType;
        public IntPtr hicon;
    }

    [DllImport("oleaut32.dll", EntryPoint = "OleCreatePictureIndirect", ExactSpelling = true)]
    private static extern int OleCreatePictureIndirectIcon(
        ref PictDescIcon pictdesc,
        ref Guid iid,
        [MarshalAs(UnmanagedType.Bool)] bool fOwn,
        out IntPtr ppvObj);

    [DllImport("oleaut32.dll", EntryPoint = "OleCreatePictureIndirect", ExactSpelling = true)]
    private static extern int OleCreatePictureIndirectBitmap(
        ref PictDescBitmap pictdesc,
        ref Guid iid,
        [MarshalAs(UnmanagedType.Bool)] bool fOwn,
        out IntPtr ppvObj);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    public static object ToIPictureDisp(Bitmap bitmap)
    {
        IntPtr hIcon = bitmap.GetHicon();
        if (hIcon != IntPtr.Zero)
        {
            var desc = new PictDescIcon
            {
                cbSizeOfStruct = Marshal.SizeOf<PictDescIcon>(),
                picType = PictTypeIcon,
                hicon = hIcon
            };
            Guid iid = IidIPictureDisp;
            int hr = OleCreatePictureIndirectIcon(ref desc, ref iid, fOwn: true, out IntPtr pDisp);
            if (hr == 0 && pDisp != IntPtr.Zero)
            {
                try
                {
                    return Marshal.GetObjectForIUnknown(pDisp);
                }
                finally
                {
                    Marshal.Release(pDisp);
                }
            }

            DestroyIcon(hIcon);
        }

        IntPtr hBitmap = bitmap.GetHbitmap();
        var bmpDesc = new PictDescBitmap
        {
            cbSizeOfStruct = Marshal.SizeOf<PictDescBitmap>(),
            picType = PictTypeBitmap,
            hbitmap = hBitmap,
            hpal = IntPtr.Zero
        };
        Guid bmpIid = IidIPictureDisp;
        int bmpHr = OleCreatePictureIndirectBitmap(ref bmpDesc, ref bmpIid, fOwn: true, out IntPtr pBmpDisp);
        if (bmpHr == 0 && pBmpDisp != IntPtr.Zero)
        {
            try
            {
                return Marshal.GetObjectForIUnknown(pBmpDisp);
            }
            finally
            {
                Marshal.Release(pBmpDisp);
            }
        }

        if (hBitmap != IntPtr.Zero)
        {
            DeleteObject(hBitmap);
        }

        Marshal.ThrowExceptionForHR(bmpHr);
        throw new InvalidOperationException("Failed to create IPictureDisp from Bitmap.");
    }

    /// <summary>
    /// Generates a crisp vector icon showing a press-brake bend sequence with numbered bend badges and drawing border.
    /// </summary>
    public static Bitmap CreateBendSequenceIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        float s = size / 32f;

        // Engineering drawing sheet backdrop
        var sheetRect = new RectangleF(2.5f * s, 3.5f * s, 27f * s, 25f * s);
        using (var bgBrush = new LinearGradientBrush(
            sheetRect,
            Color.FromArgb(250, 245, 249, 255),
            Color.FromArgb(250, 218, 232, 248),
            LinearGradientMode.Vertical))
        {
            g.FillRectangle(bgBrush, sheetRect);
        }

        using (var borderPen = new Pen(Color.FromArgb(255, 30, 68, 120), Math.Max(1.2f, 1.6f * s)))
        {
            g.DrawRectangle(borderPen, sheetRect.X, sheetRect.Y, sheetRect.Width, sheetRect.Height);
        }

        // Sheet metal bent Z/U profile inside
        PointF[] bendPath =
        {
            new(6f * s, 22f * s),
            new(11.5f * s, 22f * s),
            new(15.5f * s, 11.5f * s),
            new(26f * s, 11.5f * s)
        };
        using (var metalPen = new Pen(Color.FromArgb(255, 24, 96, 178), Math.Max(2.2f, 3.2f * s))
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            g.DrawLines(metalPen, bendPath);
        }

        // Press-brake punch triangle descending onto bend #1
        PointF[] punch =
        {
            new(13.2f * s, 5.2f * s),
            new(17.8f * s, 5.2f * s),
            new(15.5f * s, 9.6f * s)
        };
        using (var punchBrush = new SolidBrush(Color.FromArgb(255, 235, 110, 32)))
        {
            g.FillPolygon(punchBrush, punch);
        }

        // Sequence badge "1" (orange) and "2" (teal)
        DrawNumberBadge(g, 11.5f * s, 22f * s, 4.4f * s, "1", Color.FromArgb(255, 230, 92, 24));
        DrawNumberBadge(g, 19.5f * s, 15.5f * s, 4.4f * s, "2", Color.FromArgb(255, 26, 148, 108));

        return bmp;
    }

    /// <summary>
    /// Generates a crisp vector icon representing batch bend sequence + manufacturing drawing generation for assemblies.
    /// </summary>
    public static Bitmap CreateBatchDrawingIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        float s = size / 32f;

        // Back drawing sheet
        using (var backBrush = new SolidBrush(Color.FromArgb(230, 200, 220, 242)))
        using (var backPen = new Pen(Color.FromArgb(230, 48, 86, 130), Math.Max(1f, 1.3f * s)))
        {
            var r1 = new RectangleF(8f * s, 2.5f * s, 21.5f * s, 17f * s);
            g.FillRectangle(backBrush, r1);
            g.DrawRectangle(backPen, r1.X, r1.Y, r1.Width, r1.Height);
        }

        // Middle drawing sheet
        using (var midBrush = new SolidBrush(Color.FromArgb(240, 224, 238, 252)))
        using (var midPen = new Pen(Color.FromArgb(240, 34, 76, 125), Math.Max(1f, 1.3f * s)))
        {
            var r2 = new RectangleF(5.2f * s, 6.5f * s, 21.5f * s, 17f * s);
            g.FillRectangle(midBrush, r2);
            g.DrawRectangle(midPen, r2.X, r2.Y, r2.Width, r2.Height);
        }

        // Front sheet
        var front = new RectangleF(2.5f * s, 11f * s, 22f * s, 18f * s);
        using (var frontBrush = new LinearGradientBrush(
            front,
            Color.FromArgb(255, 248, 252, 255),
            Color.FromArgb(255, 212, 238, 228),
            LinearGradientMode.Vertical))
        using (var frontPen = new Pen(Color.FromArgb(255, 20, 102, 76), Math.Max(1.2f, 1.6f * s)))
        {
            g.FillRectangle(frontBrush, front);
            g.DrawRectangle(frontPen, front.X, front.Y, front.Width, front.Height);
        }

        // Dashed bend lines inside front sheet
        using (var bendPen = new Pen(Color.FromArgb(255, 28, 128, 210), Math.Max(1.2f, 1.6f * s))
        {
            DashStyle = DashStyle.Dash
        })
        {
            g.DrawLine(bendPen, 10f * s, 13.5f * s, 10f * s, 26.5f * s);
            g.DrawLine(bendPen, 17f * s, 13.5f * s, 17f * s, 26.5f * s);
        }

        // Sequence badge
        DrawNumberBadge(g, 23f * s, 24f * s, 5.2f * s, "B", Color.FromArgb(255, 232, 98, 28));

        return bmp;
    }

    private static void DrawNumberBadge(Graphics g, float cx, float cy, float radius, string text, Color fill)
    {
        var rect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);
        using var b = new SolidBrush(fill);
        using var p = new Pen(Color.White, Math.Max(0.8f, radius * 0.25f));
        g.FillEllipse(b, rect);
        g.DrawEllipse(p, rect);

        if (radius >= 3.2f)
        {
            using var font = new Font("Barlow", Math.Max(5.5f, radius * 1.15f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, Brushes.White, rect, sf);
        }
    }
}
