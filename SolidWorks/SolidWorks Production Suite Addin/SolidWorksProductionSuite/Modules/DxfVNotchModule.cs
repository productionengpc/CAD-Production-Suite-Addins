using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    public sealed class DxfLineSeg
    {
        public double X1, Y1, X2, Y2;
        public string Layer = "0";
        public int Color = 7;
        public bool IsBend;
        public bool IsNotch;
        public bool IsEtch;
    }

    public sealed class DxfNotchResult
    {
        public int NotchesInserted { get; set; }
        public int DuplicatesRemoved { get; set; }
        public bool RotatedHorizontal { get; set; }
        public int BendLinesProcessed { get; set; }
    }

    /// <summary>
    /// Pure-C# DXF Bend-Line V-Notch &amp; Flat-Pattern Post-Processor (parity with Inventor &amp; Fusion):
    /// - Cuts Triangle, Circle, U-Slot, or Rectangle V-notches where bend lines meet outer contour segments
    /// - Removes duplicate overlapping LINE entities
    /// - Optionally strips bend lines after cutting notches
    /// - Optionally rotates longest blank side horizontal
    /// - Updates $HANDSEED cleanly for AutoCAD/laser compatibility
    /// </summary>
    public static class DxfVNotchProcessor
    {
        public static bool IsBendLayer(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return false;
            string u = layerName.ToUpperInvariant();
            return u.Contains("BEND") || u.Contains("FOLD") || u.Contains("IV_BEND");
        }

        public static DxfNotchResult ProcessDxfFile(string dxfPath, double thicknessMm, SuiteSettings settings)
        {
            var res = new DxfNotchResult();
            if (string.IsNullOrWhiteSpace(dxfPath) || !File.Exists(dxfPath)) return res;
            string content = File.ReadAllText(dxfPath);
            string updated = ProcessDxfContent(content, thicknessMm, settings, out res);
            File.WriteAllText(dxfPath, updated, Encoding.ASCII);
            return res;
        }

        public static string ProcessDxfContent(string dxfContent, double thicknessMm, SuiteSettings settings, out DxfNotchResult result)
        {
            result = new DxfNotchResult();
            if (string.IsNullOrEmpty(dxfContent)) return dxfContent;

            string[] rawLines = dxfContent.Replace("\r\n", "\n").Split('\n');
            int entitiesStart = -1;
            int entitiesEnd = -1;
            int handSeedValIdx = -1;
            long maxHandle = 0x500;

            for (int i = 0; i < rawLines.Length - 1; i += 2)
            {
                string code = rawLines[i].Trim();
                string val = rawLines[i + 1].Trim();
                if (code == "9" && val == "$HANDSEED" && i + 3 < rawLines.Length) handSeedValIdx = i + 3;
                if (code == "5" && long.TryParse(val, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long h) && h > maxHandle)
                    maxHandle = h;
                if (code == "2" && val.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase))
                {
                    entitiesStart = i + 2;
                }
                else if (entitiesStart >= 0 && code == "0" && val.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
                {
                    entitiesEnd = i;
                    break;
                }
            }

            if (entitiesStart < 0 || entitiesEnd < entitiesStart) return dxfContent;

            // Parse ENTITIES into raw entity blocks
            var entities = new List<List<Tuple<string, string>>>();
            List<Tuple<string, string>> cur = null;
            for (int i = entitiesStart; i + 1 < entitiesEnd; i += 2)
            {
                string c = rawLines[i].Trim();
                string v = rawLines[i + 1].Trim();
                if (c == "0")
                {
                    cur = new List<Tuple<string, string>> { Tuple.Create(c, v) };
                    entities.Add(cur);
                }
                else if (cur != null)
                {
                    cur.Add(Tuple.Create(c, v));
                }
            }

            var lineSegs = new List<DxfLineSeg>();
            var bendSegs = new List<DxfLineSeg>();
            var otherEntities = new List<List<Tuple<string, string>>>();

            foreach (var ent in entities)
            {
                string type = ent[0].Item2.ToUpperInvariant();
                if (type == "LINE")
                {
                    var seg = ParseLineEntity(ent);
                    if (seg == null) continue;
                    double len = Dist(seg.X1, seg.Y1, seg.X2, seg.Y2);
                    if (len < 1e-4) continue;
                    if (seg.IsBend) bendSegs.Add(seg);
                    else lineSegs.Add(seg);
                }
                else
                {
                    otherEntities.Add(ent);
                }
            }

            // 1. Optional duplicate LINE removal
            if (settings.RemoveDuplicateEdges && lineSegs.Count > 1)
            {
                var unique = new List<DxfLineSeg>();
                foreach (var s in lineSegs)
                {
                    bool dup = unique.Any(u =>
                        (Dist(u.X1, u.Y1, s.X1, s.Y1) < 0.05 && Dist(u.X2, u.Y2, s.X2, s.Y2) < 0.05) ||
                        (Dist(u.X1, u.Y1, s.X2, s.Y2) < 0.05 && Dist(u.X2, u.Y2, s.X1, s.Y1) < 0.05));
                    if (dup) result.DuplicatesRemoved++;
                    else unique.Add(s);
                }
                lineSegs = unique;
            }

            result.BendLinesProcessed = bendSegs.Count;

            // 2. Cut bend-line V-notches into outer contour segments
            var notchExtraEntities = new List<List<Tuple<string, string>>>();
            if (settings.EnableNotches && bendSegs.Count > 0 && lineSegs.Count > 0)
            {
                var dims = settings.GetEffectiveNotchDimensions(thicknessMm);
                double notchW = dims.Item1;
                double notchD = dims.Item2;

                foreach (var bend in bendSegs)
                {
                    double blen = Dist(bend.X1, bend.Y1, bend.X2, bend.Y2);
                    if (blen < 1.0) continue;

                    // Endpoint 1 -> inward direction points toward Endpoint 2
                    double ux12 = (bend.X2 - bend.X1) / blen;
                    double uy12 = (bend.Y2 - bend.Y1) / blen;
                    if (TryInsertNotchAtPoint(lineSegs, notchExtraEntities, bend.X1, bend.Y1, ux12, uy12, notchW, notchD, settings.NotchShape))
                        result.NotchesInserted++;

                    // Endpoint 2 -> inward direction points toward Endpoint 1
                    if (TryInsertNotchAtPoint(lineSegs, notchExtraEntities, bend.X2, bend.Y2, -ux12, -uy12, notchW, notchD, settings.NotchShape))
                        result.NotchesInserted++;
                }
            }

            // 3. Optional orient longest side horizontal (rotate 90 deg CCW if H > W)
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            Action<double, double> acc = (x, y) =>
            {
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            };
            foreach (var s in lineSegs) { acc(s.X1, s.Y1); acc(s.X2, s.Y2); }
            foreach (var s in bendSegs) { acc(s.X1, s.Y1); acc(s.X2, s.Y2); }

            if (settings.OrientLongestSideHorizontal && minX < maxX && (maxY - minY) > (maxX - minX) + 0.5)
            {
                result.RotatedHorizontal = true;
                foreach (var s in lineSegs) RotateSeg90(s);
                foreach (var s in bendSegs) RotateSeg90(s);
                foreach (var ent in otherEntities) RotateEntity90(ent);
                foreach (var ent in notchExtraEntities) RotateEntity90(ent);
            }

            // 4. Rebuild ENTITIES section
            long nextHandle = maxHandle + 16;
            var newEntLines = new List<string>();
            foreach (var s in lineSegs)
            {
                EmitLine(newEntLines, s, ref nextHandle);
            }
            if (settings.IncludeBendLines)
            {
                foreach (var b in bendSegs)
                {
                    EmitLine(newEntLines, b, ref nextHandle);
                }
            }
            foreach (var ent in otherEntities)
            {
                EmitRawEntity(newEntLines, ent, ref nextHandle);
            }
            foreach (var ent in notchExtraEntities)
            {
                EmitRawEntity(newEntLines, ent, ref nextHandle);
            }

            var output = new List<string>();
            for (int i = 0; i < entitiesStart; i++) output.Add(rawLines[i]);
            output.AddRange(newEntLines);
            for (int i = entitiesEnd; i < rawLines.Length; i++) output.Add(rawLines[i]);

            if (handSeedValIdx >= 0 && handSeedValIdx < output.Count)
                output[handSeedValIdx] = (nextHandle + 32).ToString("X");

            return string.Join(Environment.NewLine, output);
        }

        private static bool TryInsertNotchAtPoint(
            List<DxfLineSeg> contourSegs,
            List<List<Tuple<string, string>>> extraEntities,
            double px, double py,
            double inX, double inY,
            double width, double depth,
            NotchShape shape)
        {
            double halfW = width * 0.5;
            int hitIdx = -1;
            double bestDist = 0.65; // mm snap tolerance
            double hitT = 0;

            for (int i = 0; i < contourSegs.Count; i++)
            {
                var seg = contourSegs[i];
                if (seg.IsNotch || seg.IsEtch) continue;
                double len = Dist(seg.X1, seg.Y1, seg.X2, seg.Y2);
                if (len < width + 0.8) continue;

                double dx = (seg.X2 - seg.X1) / len;
                double dy = (seg.Y2 - seg.Y1) / len;
                double proj = (px - seg.X1) * dx + (py - seg.Y1) * dy;
                if (proj < halfW + 0.25 || proj > len - halfW - 0.25) continue;

                double cx = seg.X1 + dx * proj;
                double cy = seg.Y1 + dy * proj;
                double d = Dist(px, py, cx, cy);
                if (d < bestDist)
                {
                    bestDist = d;
                    hitIdx = i;
                    hitT = proj;
                }
            }

            if (hitIdx < 0) return false;

            var target = contourSegs[hitIdx];
            double segLen = Dist(target.X1, target.Y1, target.X2, target.Y2);
            double ex = (target.X2 - target.X1) / segLen;
            double ey = (target.Y2 - target.Y1) / segLen;

            // Snap center strictly onto the edge, compute edge-normal pointing toward (inX, inY)
            double cx0 = target.X1 + ex * hitT;
            double cy0 = target.Y1 + ey * hitT;
            double nx = -ey, ny = ex;
            if (nx * inX + ny * inY < 0) { nx = -nx; ny = -ny; }

            double p1x = cx0 - ex * halfW, p1y = cy0 - ey * halfW;
            double p2x = cx0 + ex * halfW, p2y = cy0 + ey * halfW;

            // Replace original segment with left stub + notch geometry + right stub
            contourSegs.RemoveAt(hitIdx);
            contourSegs.Add(new DxfLineSeg { X1 = target.X1, Y1 = target.Y1, X2 = p1x, Y2 = p1y, Layer = target.Layer, Color = target.Color });
            contourSegs.Add(new DxfLineSeg { X1 = p2x, Y1 = p2y, X2 = target.X2, Y2 = target.Y2, Layer = target.Layer, Color = target.Color });

            if (shape == NotchShape.Triangle)
            {
                double tipX = cx0 + nx * depth;
                double tipY = cy0 + ny * depth;
                contourSegs.Add(new DxfLineSeg { X1 = p1x, Y1 = p1y, X2 = tipX, Y2 = tipY, Layer = target.Layer, Color = target.Color, IsNotch = true });
                contourSegs.Add(new DxfLineSeg { X1 = tipX, Y1 = tipY, X2 = p2x, Y2 = p2y, Layer = target.Layer, Color = target.Color, IsNotch = true });
            }
            else if (shape == NotchShape.Rectangle)
            {
                double b1x = p1x + nx * depth, b1y = p1y + ny * depth;
                double b2x = p2x + nx * depth, b2y = p2y + ny * depth;
                contourSegs.Add(new DxfLineSeg { X1 = p1x, Y1 = p1y, X2 = b1x, Y2 = b1y, Layer = target.Layer, Color = target.Color, IsNotch = true });
                contourSegs.Add(new DxfLineSeg { X1 = b1x, Y1 = b1y, X2 = b2x, Y2 = b2y, Layer = target.Layer, Color = target.Color, IsNotch = true });
                contourSegs.Add(new DxfLineSeg { X1 = b2x, Y1 = b2y, X2 = p2x, Y2 = p2y, Layer = target.Layer, Color = target.Color, IsNotch = true });
            }
            else if (shape == NotchShape.USlot)
            {
                double straightD = Math.Max(0.2, depth - halfW);
                double b1x = p1x + nx * straightD, b1y = p1y + ny * straightD;
                double b2x = p2x + nx * straightD, b2y = p2y + ny * straightD;
                contourSegs.Add(new DxfLineSeg { X1 = p1x, Y1 = p1y, X2 = b1x, Y2 = b1y, Layer = target.Layer, Color = target.Color, IsNotch = true });
                contourSegs.Add(new DxfLineSeg { X1 = b2x, Y1 = b2y, X2 = p2x, Y2 = p2y, Layer = target.Layer, Color = target.Color, IsNotch = true });
                AddPolyArc(contourSegs, cx0 + nx * straightD, cy0 + ny * straightD, halfW, b1x, b1y, b2x, b2y, nx, ny, target.Layer, target.Color);
            }
            else // Circle (semicircular relief cut)
            {
                AddPolyArc(contourSegs, cx0, cy0, Math.Max(halfW, depth * 0.5), p1x, p1y, p2x, p2y, nx, ny, target.Layer, target.Color);
            }

            return true;
        }

        private static void AddPolyArc(
            List<DxfLineSeg> segs, double cx, double cy, double r,
            double s1x, double s1y, double s2x, double s2y,
            double nx, double ny, string layer, int color)
        {
            const int steps = 8;
            double a1 = Math.Atan2(s1y - cy, s1x - cx);
            double a2 = Math.Atan2(s2y - cy, s2x - cx);
            double midA = Math.Atan2(ny, nx);

            // Pick arc sweep from a1 to a2 that passes through midA
            double diff = NormalizeAngle(a2 - a1);
            double midDiff = NormalizeAngle(midA - a1);
            double sweep = (midDiff <= diff) ? diff : (diff - 2.0 * Math.PI);

            double prevX = s1x, prevY = s1y;
            for (int k = 1; k <= steps; k++)
            {
                double a = a1 + sweep * (k / (double)steps);
                double curX = (k == steps) ? s2x : cx + r * Math.Cos(a);
                double curY = (k == steps) ? s2y : cy + r * Math.Sin(a);
                segs.Add(new DxfLineSeg { X1 = prevX, Y1 = prevY, X2 = curX, Y2 = curY, Layer = layer, Color = color, IsNotch = true });
                prevX = curX; prevY = curY;
            }
        }

        private static double NormalizeAngle(double a)
        {
            while (a < 0) a += 2.0 * Math.PI;
            while (a >= 2.0 * Math.PI) a -= 2.0 * Math.PI;
            return a;
        }

        private static DxfLineSeg ParseLineEntity(List<Tuple<string, string>> ent)
        {
            var seg = new DxfLineSeg();
            bool has10 = false, has11 = false;
            foreach (var kv in ent)
            {
                switch (kv.Item1)
                {
                    case "8": seg.Layer = kv.Item2; break;
                    case "62": int.TryParse(kv.Item2, out seg.Color); break;
                    case "10": has10 = double.TryParse(kv.Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out seg.X1); break;
                    case "20": double.TryParse(kv.Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out seg.Y1); break;
                    case "11": has11 = double.TryParse(kv.Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out seg.X2); break;
                    case "21": double.TryParse(kv.Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out seg.Y2); break;
                }
            }
            if (!has10 || !has11) return null;
            seg.IsBend = IsBendLayer(seg.Layer);
            seg.IsEtch = seg.Layer.IndexOf("ETCH", StringComparison.OrdinalIgnoreCase) >= 0;
            return seg;
        }

        private static void RotateSeg90(DxfLineSeg s)
        {
            double x1 = -s.Y1, y1 = s.X1;
            double x2 = -s.Y2, y2 = s.X2;
            s.X1 = x1; s.Y1 = y1; s.X2 = x2; s.Y2 = y2;
        }

        private static void RotateEntity90(List<Tuple<string, string>> ent)
        {
            // Rotate paired (10,20) and (11,21) coordinates and arc angles (50,51) by +90 deg
            var pairs = new[] { Tuple.Create("10", "20"), Tuple.Create("11", "21") };
            foreach (var p in pairs)
            {
                int ix = ent.FindIndex(t => t.Item1 == p.Item1);
                int iy = ent.FindIndex(t => t.Item1 == p.Item2);
                if (ix >= 0 && iy >= 0 &&
                    double.TryParse(ent[ix].Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                    double.TryParse(ent[iy].Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                {
                    ent[ix] = Tuple.Create(p.Item1, (-y).ToString("0.####", CultureInfo.InvariantCulture));
                    ent[iy] = Tuple.Create(p.Item2, x.ToString("0.####", CultureInfo.InvariantCulture));
                }
            }
            foreach (string angCode in new[] { "50", "51" })
            {
                int ia = ent.FindIndex(t => t.Item1 == angCode);
                if (ia >= 0 && double.TryParse(ent[ia].Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out double deg))
                {
                    ent[ia] = Tuple.Create(angCode, ((deg + 90.0) % 360.0).ToString("0.####", CultureInfo.InvariantCulture));
                }
            }
        }

        private static void EmitLine(List<string> dst, DxfLineSeg s, ref long handle)
        {
            dst.Add("0"); dst.Add("LINE");
            dst.Add("5"); dst.Add((handle++).ToString("X"));
            dst.Add("8"); dst.Add(string.IsNullOrWhiteSpace(s.Layer) ? "0" : s.Layer);
            if (s.Color != 7) { dst.Add("62"); dst.Add(s.Color.ToString(CultureInfo.InvariantCulture)); }
            dst.Add("10"); dst.Add(s.X1.ToString("0.####", CultureInfo.InvariantCulture));
            dst.Add("20"); dst.Add(s.Y1.ToString("0.####", CultureInfo.InvariantCulture));
            dst.Add("30"); dst.Add("0.0");
            dst.Add("11"); dst.Add(s.X2.ToString("0.####", CultureInfo.InvariantCulture));
            dst.Add("21"); dst.Add(s.Y2.ToString("0.####", CultureInfo.InvariantCulture));
            dst.Add("31"); dst.Add("0.0");
        }

        private static void EmitRawEntity(List<string> dst, List<Tuple<string, string>> ent, ref long handle)
        {
            foreach (var kv in ent)
            {
                dst.Add(kv.Item1);
                dst.Add(kv.Item1 == "5" ? (handle++).ToString("X") : kv.Item2);
            }
        }

        private static double Dist(double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Generates a synthetic preview DXF for a SwComponentRecord so the user sees a live
        /// visual preview of their notch shape, bend lines, and ETCH_MARK before exporting.
        /// </summary>
        public static List<DxfLineSeg> BuildPreviewSegments(SwComponentRecord rec, SuiteSettings settings)
        {
            double l = Math.Max(40.0, rec != null && rec.FlatLengthMm > 5 ? rec.FlatLengthMm : 220.0);
            double w = Math.Max(25.0, rec != null && rec.FlatWidthMm > 5 ? rec.FlatWidthMm : 120.0);
            double thk = rec != null && rec.ThicknessMm > 0 ? rec.ThicknessMm : 2.0;
            int bends = rec != null && rec.Bends.Count > 0 ? Math.Min(4, rec.Bends.Count) : 2;

            var sb = new StringBuilder();
            sb.AppendLine("0\nSECTION\n2\nHEADER\n9\n$HANDSEED\n5\n600\n0\nENDSEC\n0\nSECTION\n2\nENTITIES");
            sb.AppendLine($"0\nLINE\n5\n501\n8\n0\n10\n0\n20\n0\n30\n0\n11\n{l.ToString("0.##", CultureInfo.InvariantCulture)}\n21\n0\n31\n0");
            sb.AppendLine($"0\nLINE\n5\n502\n8\n0\n10\n{l.ToString("0.##", CultureInfo.InvariantCulture)}\n20\n0\n30\n0\n11\n{l.ToString("0.##", CultureInfo.InvariantCulture)}\n21\n{w.ToString("0.##", CultureInfo.InvariantCulture)}\n31\n0");
            sb.AppendLine($"0\nLINE\n5\n503\n8\n0\n10\n{l.ToString("0.##", CultureInfo.InvariantCulture)}\n20\n{w.ToString("0.##", CultureInfo.InvariantCulture)}\n30\n0\n11\n0\n21\n{w.ToString("0.##", CultureInfo.InvariantCulture)}\n31\n0");
            sb.AppendLine($"0\nLINE\n5\n504\n8\n0\n10\n0\n20\n{w.ToString("0.##", CultureInfo.InvariantCulture)}\n30\n0\n11\n0\n21\n0\n31\n0");

            for (int b = 1; b <= bends; b++)
            {
                double bx = l * b / (bends + 1.0);
                sb.AppendLine($"0\nLINE\n5\n{(0x510 + b):X}\n8\nBEND_LINES\n62\n3\n10\n{bx.ToString("0.##", CultureInfo.InvariantCulture)}\n20\n0\n30\n0\n11\n{bx.ToString("0.##", CultureInfo.InvariantCulture)}\n21\n{w.ToString("0.##", CultureInfo.InvariantCulture)}\n31\n0");
            }
            sb.AppendLine("0\nENDSEC\n0\nEOF");

            string processed = ProcessDxfContent(sb.ToString(), thk, settings, out _);
            var segs = new List<DxfLineSeg>();
            string[] lines = processed.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "LINE")
                {
                    var block = new List<Tuple<string, string>> { Tuple.Create("0", "LINE") };
                    int j = i + 2;
                    while (j + 1 < lines.Length && lines[j].Trim() != "0")
                    {
                        block.Add(Tuple.Create(lines[j].Trim(), lines[j + 1].Trim()));
                        j += 2;
                    }
                    var seg = ParseLineEntity(block);
                    if (seg != null) segs.Add(seg);
                }
            }
            return segs;
        }
    }

    /// <summary>
    /// Live Barlow 2D GDI+ preview panel showing contour, bend lines, V-notches, and etch zone.
    /// </summary>
    public sealed class DxfPreviewPanel : Panel
    {
        private List<DxfLineSeg> _segs = new List<DxfLineSeg>();
        private string _caption = "";

        public DxfPreviewPanel()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(15, 23, 42);
            BorderStyle = BorderStyle.FixedSingle;
        }

        public void SetPreview(SwComponentRecord rec, SuiteSettings settings)
        {
            _segs = DxfVNotchProcessor.BuildPreviewSegments(rec, settings);
            var dims = settings.GetEffectiveNotchDimensions(rec != null ? rec.ThicknessMm : 2.0);
            string shape = settings.EnableNotches ? $"{settings.NotchShape} ({dims.Item1:0.#}x{dims.Item2:0.#}mm)" : "Notches OFF";
            _caption = rec != null
                ? $"{rec.PartNumber} | {SuiteHelper.FormatThicknessTag(rec.ThicknessMm)} | {shape}"
                : $"Preview | {shape}";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(15, 23, 42));

            if (_segs.Count == 0) return;

            double minX = _segs.Min(s => Math.Min(s.X1, s.X2));
            double maxX = _segs.Max(s => Math.Max(s.X1, s.X2));
            double minY = _segs.Min(s => Math.Min(s.Y1, s.Y2));
            double maxY = _segs.Max(s => Math.Max(s.Y1, s.Y2));
            double dx = Math.Max(1.0, maxX - minX);
            double dy = Math.Max(1.0, maxY - minY);

            int pad = 26;
            double scale = Math.Min((Width - pad * 2) / dx, (Height - pad * 2 - 18) / dy);
            float ox = (float)((Width - dx * scale) * 0.5 - minX * scale);
            float oy = (float)((Height - 16 + dy * scale) * 0.5 + minY * scale);

            using (var penContour = new Pen(Color.FromArgb(56, 189, 248), 1.8f))
            using (var penBend = new Pen(Color.FromArgb(251, 191, 36), 1.3f) { DashStyle = DashStyle.Dash })
            using (var font = new Font("Barlow", 8.5f, FontStyle.Bold))
            using (var br = new SolidBrush(Color.FromArgb(203, 213, 225)))
            {
                foreach (var s in _segs)
                {
                    float x1 = (float)(ox + s.X1 * scale);
                    float y1 = (float)(oy - s.Y1 * scale);
                    float x2 = (float)(ox + s.X2 * scale);
                    float y2 = (float)(oy - s.Y2 * scale);
                    g.DrawLine(s.IsBend ? penBend : penContour, x1, y1, x2, y2);
                }
                g.DrawString(_caption, font, br, 8, Height - 20);
            }
        }
    }

    /// <summary>
    /// Interactive Barlow DXF Export &amp; V-Notch Dialog for Single-Part and Assembly Batch Export.
    /// </summary>
    public sealed class DxfExportDialog : Form
    {
        private readonly List<SwComponentRecord> _sheetMetalParts;
        private readonly DataGridView _grid;
        private readonly DxfPreviewPanel _preview;
        private readonly CheckBox _chkNotches;
        private readonly ComboBox _cmbShape;
        private readonly CheckBox _chkAutoSize;
        private readonly NumericUpDown _numW;
        private readonly NumericUpDown _numD;
        private readonly CheckBox _chkBendLines;
        private readonly CheckBox _chkHoriz;
        private readonly CheckBox _chkEtch;
        private readonly CheckBox _chkThkFolder;
        private readonly CheckBox _chkMatFolder;
        private readonly CheckBox _chkThkPrefix;
        private readonly CheckBox _chkQty;

        public SuiteSettings ResultSettings { get; }
        public List<SwComponentRecord> SelectedParts { get; private set; } = new List<SwComponentRecord>();

        public DxfExportDialog(List<SwComponentRecord> sheetMetalParts, SuiteSettings settings)
        {
            _sheetMetalParts = sheetMetalParts ?? new List<SwComponentRecord>();
            ResultSettings = settings ?? new SuiteSettings();

            Text = "Laser DXF & Bend-Line V-Notch Export — SOLIDWORKS Production Suite";
            Size = new Size(980, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Barlow", 9.5f);

            var hdr = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(14, 7, 14, 6) };
            hdr.Controls.Add(new Label { Text = "Sheet-Metal Flat-Pattern DXF & V-Notch Exporter", ForeColor = Color.White, Font = new Font("Barlow", 12f, FontStyle.Bold), Dock = DockStyle.Top, Height = 24 });
            hdr.Controls.Add(new Label { Text = "Select parts, configure bend-line V-notches (Triangle / Circle / U-Slot / Rectangle), orientation, ETCH_MARK & subfolder sorting.", ForeColor = Color.FromArgb(203, 213, 225), Font = new Font("Barlow", 8.5f), Dock = DockStyle.Bottom, Height = 16 });

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 540 };

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersVisible = false,
                BackgroundColor = Color.White,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Sel", HeaderText = "Export", FillWeight = 38 });
            _grid.Columns.Add("PN", "Part Number");
            _grid.Columns.Add("Mat", "Material");
            _grid.Columns.Add("Thk", "Thk");
            _grid.Columns.Add("Qty", "Qty");
            _grid.Columns.Add("Bends", "Bends");
            foreach (DataGridViewColumn c in _grid.Columns) if (c.Name != "Sel") c.ReadOnly = true;

            foreach (var r in _sheetMetalParts)
                _grid.Rows.Add(true, r.PartNumber, r.Material, SuiteHelper.FormatThicknessTag(r.ThicknessMm), r.Quantity, r.Bends.Count);

            split.Panel1.Controls.Add(_grid);

            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), AutoScroll = true };
            _preview = new DxfPreviewPanel { Dock = DockStyle.Top, Height = 210 };

            var opts = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 8, 0, 0) };
            opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));

            _chkNotches = new CheckBox { Text = "Enable Bend-Line V-Notches", Checked = ResultSettings.EnableNotches, AutoSize = true };
            _cmbShape = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
            _cmbShape.Items.AddRange(new object[] { "Triangle", "Circle", "U-Slot", "Rectangle" });
            _cmbShape.SelectedIndex = (int)ResultSettings.NotchShape;

            _chkAutoSize = new CheckBox { Text = "Auto-Size Notch by Thickness", Checked = ResultSettings.AutoNotchSizeByThickness, AutoSize = true };
            _numW = new NumericUpDown { DecimalPlaces = 1, Minimum = 0.5m, Maximum = 15m, Increment = 0.2m, Value = (decimal)Math.Max(0.5, ResultSettings.NotchWidthMm), Width = 80 };
            _numD = new NumericUpDown { DecimalPlaces = 1, Minimum = 0.5m, Maximum = 15m, Increment = 0.2m, Value = (decimal)Math.Max(0.5, ResultSettings.NotchDepthMm), Width = 80 };
            _chkBendLines = new CheckBox { Text = "Keep Bend Lines in DXF", Checked = ResultSettings.IncludeBendLines, AutoSize = true };
            _chkHoriz = new CheckBox { Text = "Orient Longest Side Horizontal", Checked = ResultSettings.OrientLongestSideHorizontal, AutoSize = true };
            _chkEtch = new CheckBox { Text = $"Stamp {ResultSettings.EtchLayerName} + UP Arrow", Checked = ResultSettings.EnableAutoDxfEtch, AutoSize = true };
            _chkThkFolder = new CheckBox { Text = "Sort into Thickness Subfolders", Checked = ResultSettings.SortIntoThicknessSubfolders, AutoSize = true };
            _chkMatFolder = new CheckBox { Text = "Include Material in Subfolder", Checked = ResultSettings.SortIntoMaterialSubfolders, AutoSize = true };
            _chkThkPrefix = new CheckBox { Text = "Thickness as Filename Prefix", Checked = ResultSettings.ThicknessAsPrefix, AutoSize = true };
            _chkQty = new CheckBox { Text = "Append Quantity (_QTY#) to Name", Checked = ResultSettings.AppendQuantityToFilename, AutoSize = true };

            opts.Controls.Add(_chkNotches, 0, 0); opts.Controls.Add(_cmbShape, 1, 0);
            opts.Controls.Add(_chkAutoSize, 0, 1); opts.SetColumnSpan(_chkAutoSize, 2);
            opts.Controls.Add(new Label { Text = "Manual Width (mm):", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, 0, 2); opts.Controls.Add(_numW, 1, 2);
            opts.Controls.Add(new Label { Text = "Manual Depth (mm):", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, 0, 3); opts.Controls.Add(_numD, 1, 3);
            opts.Controls.Add(_chkBendLines, 0, 4); opts.SetColumnSpan(_chkBendLines, 2);
            opts.Controls.Add(_chkHoriz, 0, 5); opts.SetColumnSpan(_chkHoriz, 2);
            opts.Controls.Add(_chkEtch, 0, 6); opts.SetColumnSpan(_chkEtch, 2);
            opts.Controls.Add(_chkThkFolder, 0, 7); opts.SetColumnSpan(_chkThkFolder, 2);
            opts.Controls.Add(_chkMatFolder, 0, 8); opts.SetColumnSpan(_chkMatFolder, 2);
            opts.Controls.Add(_chkThkPrefix, 0, 9); opts.SetColumnSpan(_chkThkPrefix, 2);
            opts.Controls.Add(_chkQty, 0, 10); opts.SetColumnSpan(_chkQty, 2);

            right.Controls.Add(opts);
            right.Controls.Add(_preview);
            split.Panel2.Controls.Add(right);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(241, 245, 249) };
            var btnCancel = new Button { Text = "Cancel", Width = 90, Height = 30 };
            btnCancel.Click += (s, e) => Close();
            var btnExport = new Button { Text = "Export Selected DXFs", Width = 175, Height = 30, BackColor = Color.FromArgb(2, 132, 199), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Barlow", 9.5f, FontStyle.Bold) };
            btnExport.Click += (s, e) =>
            {
                SyncSettingsFromUi();
                ResultSettings.Save();
                SelectedParts = new List<SwComponentRecord>();
                for (int i = 0; i < _sheetMetalParts.Count && i < _grid.Rows.Count; i++)
                {
                    bool sel = Convert.ToBoolean(_grid.Rows[i].Cells["Sel"].Value ?? false);
                    if (sel) SelectedParts.Add(_sheetMetalParts[i]);
                }
                DialogResult = DialogResult.OK;
                Close();
            };
            footer.Controls.AddRange(new Control[] { btnCancel, btnExport });

            Action refreshPreview = () =>
            {
                SyncSettingsFromUi();
                _numW.Enabled = !_chkAutoSize.Checked && _chkNotches.Checked;
                _numD.Enabled = !_chkAutoSize.Checked && _chkNotches.Checked;
                _cmbShape.Enabled = _chkNotches.Checked;
                int rowIdx = _grid.CurrentRow != null ? _grid.CurrentRow.Index : 0;
                SwComponentRecord activeRec = (rowIdx >= 0 && rowIdx < _sheetMetalParts.Count) ? _sheetMetalParts[rowIdx] : null;
                _preview.SetPreview(activeRec, ResultSettings);
            };

            _chkNotches.CheckedChanged += (s, e) => refreshPreview();
            _cmbShape.SelectedIndexChanged += (s, e) => refreshPreview();
            _chkAutoSize.CheckedChanged += (s, e) => refreshPreview();
            _numW.ValueChanged += (s, e) => refreshPreview();
            _numD.ValueChanged += (s, e) => refreshPreview();
            _chkBendLines.CheckedChanged += (s, e) => refreshPreview();
            _chkHoriz.CheckedChanged += (s, e) => refreshPreview();
            _grid.SelectionChanged += (s, e) => refreshPreview();

            Controls.Add(split);
            Controls.Add(hdr);
            Controls.Add(footer);
            refreshPreview();
        }

        private void SyncSettingsFromUi()
        {
            ResultSettings.EnableNotches = _chkNotches.Checked;
            ResultSettings.NotchShape = (NotchShape)Math.Max(0, _cmbShape.SelectedIndex);
            ResultSettings.AutoNotchSizeByThickness = _chkAutoSize.Checked;
            ResultSettings.NotchWidthMm = (double)_numW.Value;
            ResultSettings.NotchDepthMm = (double)_numD.Value;
            ResultSettings.IncludeBendLines = _chkBendLines.Checked;
            ResultSettings.OrientLongestSideHorizontal = _chkHoriz.Checked;
            ResultSettings.EnableAutoDxfEtch = _chkEtch.Checked;
            ResultSettings.SortIntoThicknessSubfolders = _chkThkFolder.Checked;
            ResultSettings.SortIntoMaterialSubfolders = _chkMatFolder.Checked;
            ResultSettings.ThicknessAsPrefix = _chkThkPrefix.Checked;
            ResultSettings.AppendQuantityToFilename = _chkQty.Checked;
        }
    }
}
