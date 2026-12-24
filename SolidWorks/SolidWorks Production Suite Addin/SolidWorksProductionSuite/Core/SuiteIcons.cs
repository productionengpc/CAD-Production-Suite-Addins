using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace SolidWorksProductionSuite.Core
{
    /// <summary>
    /// Generates crisp SOLIDWORKS CommandManager icon strips (20/32/40/64/96/128 px) and Task Pane icons
    /// with Barlow typography and clean CAD badge styling.
    /// </summary>
    public static class SuiteIcons
    {
        public static readonly int[] SwIconSizes = { 20, 32, 40, 64, 96, 128 };

        private static readonly string[] Badges =
        {
            "DXF", "ETC", "GRP", "BND", "DRW", "PDF", "DFM", "PEM", "DWG", "PRP",
            "ECO", "BOM", "NST", "KIT", "STP", "BRK", "TRV", "PKG", "REL", "CFG"
        };

        private static readonly Color[] Colors =
        {
            Color.FromArgb(2, 132, 199),   // DXF
            Color.FromArgb(14, 165, 233),  // ETCH
            Color.FromArgb(8, 145, 178),   // GROUP BY THICKNESS
            Color.FromArgb(234, 88, 12),   // BEND SETUP
            Color.FromArgb(194, 65, 12),   // BEND DRAWINGS
            Color.FromArgb(185, 28, 28),   // SAVE DRAWING PDF
            Color.FromArgb(220, 38, 38),   // DFM
            Color.FromArgb(190, 24, 93),   // PEM
            Color.FromArgb(124, 58, 237),  // DRAWING QC
            Color.FromArgb(27, 54, 93),    // PROPS
            Color.FromArgb(217, 119, 6),   // ECO
            Color.FromArgb(21, 128, 61),   // BOM
            Color.FromArgb(13, 148, 136),  // NEST
            Color.FromArgb(79, 70, 229),   // KIT
            Color.FromArgb(37, 99, 235),   // STEP
            Color.FromArgb(180, 83, 9),    // BRAKE
            Color.FromArgb(30, 41, 59),    // TRAVELER
            Color.FromArgb(101, 163, 13),  // PACKING
            Color.FromArgb(15, 118, 110),  // RELEASE
            Color.FromArgb(71, 85, 105)    // SETTINGS
        };

        public static string[] EnsureCommandManagerIconStrips()
        {
            string dir = Path.Combine(SuiteSettings.AppDataDirectory, "icons");
            Directory.CreateDirectory(dir);
            string[] paths = new string[SwIconSizes.Length];
            for (int i = 0; i < SwIconSizes.Length; i++)
            {
                string p = Path.Combine(dir, $"sw_suite_strip_{SwIconSizes[i]}.bmp");
                GenerateStrip(p, SwIconSizes[i]);
                paths[i] = p;
            }
            return paths;
        }

        public static string[] EnsureMainIcons()
        {
            string[] paths = new string[SwIconSizes.Length];
            for (int i = 0; i < SwIconSizes.Length; i++)
            {
                paths[i] = EnsureMainIcon(SwIconSizes[i]);
            }
            return paths;
        }

        public static string EnsureMainIcon(int size = 32)
        {
            string dir = Path.Combine(SuiteSettings.AppDataDirectory, "icons");
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, $"sw_suite_main_{size}.bmp");
            using (var bmp = new Bitmap(size, size, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                ConfigureGraphics(g);
                g.Clear(Color.White);
                DrawBadge(g, 0, 0, size, "PRO", Color.FromArgb(27, 54, 93));
                bmp.Save(p, ImageFormat.Bmp);
            }
            return p;
        }

        private static void GenerateStrip(string path, int iconSize)
        {
            int count = Badges.Length;
            using (var bmp = new Bitmap(iconSize * count, iconSize, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                ConfigureGraphics(g);
                g.Clear(Color.White);
                for (int i = 0; i < count; i++)
                {
                    DrawBadge(g, i * iconSize, 0, iconSize, Badges[i], Colors[i]);
                }
                bmp.Save(path, ImageFormat.Bmp);
            }
        }

        private static void ConfigureGraphics(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        private static void DrawBadge(Graphics g, int x, int y, int size, string text, Color fill)
        {
            int pad = Math.Max(1, size / 14);
            var rect = new RectangleF(x + pad, y + pad, size - pad * 2, size - pad * 2);
            using (var bg = new SolidBrush(fill))
            using (var border = new Pen(Color.FromArgb(15, 23, 42), Math.Max(1f, size / 28f)))
            using (var fg = new SolidBrush(Color.White))
            using (var font = new Font("Barlow", Math.Max(5.5f, size * 0.27f), FontStyle.Bold, GraphicsUnit.Point))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillRectangle(bg, rect);
                g.DrawRectangle(border, rect.X, rect.Y, rect.Width, rect.Height);
                g.DrawString(text, font, fg, rect, sf);
            }
        }
    }
}
