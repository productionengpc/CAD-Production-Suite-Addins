using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SheetMetalDxfAddin;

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
        // Prefer HICON so Inventor preserves 32-bit alpha transparency across light/dark themes.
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

        // Fallback to HBITMAP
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
    /// Generates a crisp vector icon representing a Sheet Metal flat pattern with a dashed bend line and V-notches.
    /// </summary>
    public static Bitmap CreateSingleExportIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        float s = size / 32f;

        // Sheet metal plate with top and bottom V-notches
        float left = 3f * s;
        float right = 29f * s;
        float top = 6f * s;
        float bottom = 26f * s;
        float midX = 16f * s;
        float notchHalfW = 3.2f * s;
        float notchDepth = 4.2f * s;

        PointF[] plate =
        {
            new(left, top),
            new(midX - notchHalfW, top),
            new(midX, top + notchDepth),
            new(midX + notchHalfW, top),
            new(right, top),
            new(right, bottom),
            new(midX + notchHalfW, bottom),
            new(midX, bottom - notchDepth),
            new(midX - notchHalfW, bottom),
            new(left, bottom)
        };

        using var fillBrush = new LinearGradientBrush(
            new RectangleF(left, top, right - left, bottom - top),
            Color.FromArgb(245, 70, 145, 225),
            Color.FromArgb(245, 32, 95, 175),
            LinearGradientMode.Vertical);
        g.FillPolygon(fillBrush, plate);

        using var outlinePen = new Pen(Color.FromArgb(255, 22, 54, 96), Math.Max(1.2f, 1.8f * s))
        {
            LineJoin = LineJoin.Round
        };
        g.DrawPolygon(outlinePen, plate);

        // Dashed bend line connecting notch tips
        using var bendPen = new Pen(Color.FromArgb(255, 255, 210, 60), Math.Max(1.2f, 1.8f * s))
        {
            DashStyle = DashStyle.Dash
        };
        g.DrawLine(bendPen, midX, top + notchDepth + 1f * s, midX, bottom - notchDepth - 1f * s);

        // Small orange laser highlight on top notch tip
        using var accentBrush = new SolidBrush(Color.FromArgb(255, 255, 110, 40));
        float r = Math.Max(1.4f, 2.0f * s);
        g.FillEllipse(accentBrush, midX - r, top + notchDepth - r, 2 * r, 2 * r);

        return bmp;
    }

    /// <summary>
    /// Generates a crisp vector icon representing batch assembly export of multiple Sheet Metal flat patterns.
    /// </summary>
    public static Bitmap CreateBatchExportIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        float s = size / 32f;

        // Back sheet
        using (var backBrush = new SolidBrush(Color.FromArgb(220, 120, 160, 205)))
        using (var backPen = new Pen(Color.FromArgb(230, 45, 78, 120), Math.Max(1f, 1.4f * s)))
        {
            var r1 = new RectangleF(8f * s, 3f * s, 21f * s, 16f * s);
            g.FillRectangle(backBrush, r1);
            g.DrawRectangle(backPen, r1.X, r1.Y, r1.Width, r1.Height);
        }

        // Middle sheet
        using (var midBrush = new SolidBrush(Color.FromArgb(235, 75, 145, 215)))
        using (var midPen = new Pen(Color.FromArgb(245, 30, 68, 115), Math.Max(1f, 1.4f * s)))
        {
            var r2 = new RectangleF(5.5f * s, 7.5f * s, 21f * s, 16f * s);
            g.FillRectangle(midBrush, r2);
            g.DrawRectangle(midPen, r2.X, r2.Y, r2.Width, r2.Height);
        }

        // Front sheet with V-notches + dashed bend line
        float left = 3f * s;
        float right = 24f * s;
        float top = 12f * s;
        float bottom = 28.5f * s;
        float midX = (left + right) / 2f;
        float nw = 2.8f * s;
        float nd = 3.5f * s;

        PointF[] front =
        {
            new(left, top),
            new(midX - nw, top),
            new(midX, top + nd),
            new(midX + nw, top),
            new(right, top),
            new(right, bottom),
            new(midX + nw, bottom),
            new(midX, bottom - nd),
            new(midX - nw, bottom),
            new(left, bottom)
        };

        using var frontBrush = new LinearGradientBrush(
            new RectangleF(left, top, right - left, bottom - top),
            Color.FromArgb(255, 50, 168, 115),
            Color.FromArgb(255, 24, 118, 82),
            LinearGradientMode.Vertical);
        g.FillPolygon(frontBrush, front);

        using var frontPen = new Pen(Color.FromArgb(255, 18, 70, 48), Math.Max(1.2f, 1.6f * s))
        {
            LineJoin = LineJoin.Round
        };
        g.DrawPolygon(frontPen, front);

        using var bendPen = new Pen(Color.FromArgb(255, 255, 224, 80), Math.Max(1.2f, 1.6f * s))
        {
            DashStyle = DashStyle.Dash
        };
        g.DrawLine(bendPen, midX, top + nd + 0.8f * s, midX, bottom - nd - 0.8f * s);

        return bmp;
    }

    /// <summary>
    /// Generates a crisp vector icon representing grouping Sheet Metal parts into thickness folders in the Model Browser.
    /// </summary>
    public static Bitmap CreateGroupByThicknessIcon(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        float s = size / 32f;

        // Back folder tab + body
        PointF[] folderBack =
        {
            new(3f * s, 6f * s),
            new(12.5f * s, 6f * s),
            new(15f * s, 9.5f * s),
            new(29f * s, 9.5f * s),
            new(29f * s, 26.5f * s),
            new(3f * s, 26.5f * s)
        };

        using (var backBrush = new LinearGradientBrush(
            new RectangleF(3f * s, 6f * s, 26f * s, 20.5f * s),
            Color.FromArgb(255, 245, 198, 72),
            Color.FromArgb(255, 212, 152, 32),
            LinearGradientMode.Vertical))
        {
            g.FillPolygon(backBrush, folderBack);
        }

        // Stacked sheet-metal plates peeking out of folder (colored by thickness)
        using (var sheet1 = new SolidBrush(Color.FromArgb(255, 72, 165, 235)))
        using (var sheet2 = new SolidBrush(Color.FromArgb(255, 58, 195, 130)))
        using (var platePen = new Pen(Color.FromArgb(220, 22, 58, 86), Math.Max(0.8f, 1.1f * s)))
        {
            var r1 = new RectangleF(6.5f * s, 10.5f * s, 19f * s, 5f * s);
            g.FillRectangle(sheet1, r1);
            g.DrawRectangle(platePen, r1.X, r1.Y, r1.Width, r1.Height);

            var r2 = new RectangleF(5.5f * s, 13.5f * s, 21f * s, 5.5f * s);
            g.FillRectangle(sheet2, r2);
            g.DrawRectangle(platePen, r2.X, r2.Y, r2.Width, r2.Height);
        }

        // Front folder flap
        PointF[] folderFront =
        {
            new(2.5f * s, 16f * s),
            new(29.5f * s, 16f * s),
            new(28.5f * s, 27f * s),
            new(3.5f * s, 27f * s)
        };

        using (var frontBrush = new LinearGradientBrush(
            new RectangleF(2.5f * s, 16f * s, 27f * s, 11f * s),
            Color.FromArgb(250, 255, 216, 102),
            Color.FromArgb(250, 226, 164, 38),
            LinearGradientMode.Vertical))
        {
            g.FillPolygon(frontBrush, folderFront);
        }

        using var outlinePen = new Pen(Color.FromArgb(255, 128, 84, 14), Math.Max(1.1f, 1.5f * s))
        {
            LineJoin = LineJoin.Round
        };
        g.DrawPolygon(outlinePen, folderBack);
        g.DrawPolygon(outlinePen, folderFront);

        return bmp;
    }
}
