using System.Globalization;
using System.Text;
using InventorProductionSuite.Core;

namespace InventorProductionSuite.Modules.DxfEtchMarker;

public sealed class DxfEtchOptions
{
    public string LayerName { get; set; } = "ETCH_MARK";
    public int AciColor { get; set; } = 3; // Green
    public double PreferredTextHeightMm { get; set; } = 8.0;
    public double MinTextHeightMm { get; set; } = 3.0;
    public bool IncludeUpSideMarker { get; set; } = true;
    public double UnitsPerMm { get; set; } = 1.0;
}

public sealed class DxfEtchResult
{
    public bool Success { get; set; }
    public string TextWritten { get; set; } = "";
    public int StrokeLinesAdded { get; set; }
    public double ActualTextHeightMm { get; set; }
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>
/// Single-line CNC/Laser vector stroke DXF part-marking engine (zero external dependencies).
/// Injects clean single-pass LINE strokes onto a dedicated ETCH layer inside any Inventor DXF
/// while keeping $HANDSEED and DXF structure 100% valid for CypCut, SigmaNEST, TruTops, and AutoCAD.
/// </summary>
public static class DxfPartEtchMarker
{
    // Normalized single-stroke glyphs on a 0..1 (width) x 0..1 (height) grid:
    // Each entry is a list of (x1, y1, x2, y2) segments.
    private static readonly Dictionary<char, (double x1, double y1, double x2, double y2)[]> Glyphs = new()
    {
        ['0'] = [(0.1,0, 0.9,0), (0.9,0, 0.9,1), (0.9,1, 0.1,1), (0.1,1, 0.1,0), (0.1,0.15, 0.9,0.85)],
        ['1'] = [(0.25,0.8, 0.55,1), (0.55,1, 0.55,0), (0.2,0, 0.9,0)],
        ['2'] = [(0.1,0.8, 0.3,1), (0.3,1, 0.75,1), (0.75,1, 0.9,0.8), (0.9,0.8, 0.9,0.6), (0.9,0.6, 0.1,0), (0.1,0, 0.9,0)],
        ['3'] = [(0.1,0.85, 0.3,1), (0.3,1, 0.75,1), (0.75,1, 0.9,0.8), (0.9,0.8, 0.7,0.52), (0.35,0.52, 0.7,0.52), (0.7,0.52, 0.9,0.25), (0.9,0.25, 0.75,0), (0.75,0, 0.25,0), (0.25,0, 0.1,0.15)],
        ['4'] = [(0.75,0, 0.75,1), (0.75,1, 0.1,0.32), (0.1,0.32, 0.92,0.32)],
        ['5'] = [(0.9,1, 0.15,1), (0.15,1, 0.15,0.55), (0.15,0.55, 0.72,0.55), (0.72,0.55, 0.9,0.38), (0.9,0.38, 0.9,0.15), (0.9,0.15, 0.72,0), (0.72,0, 0.2,0), (0.2,0, 0.1,0.15)],
        ['6'] = [(0.85,0.9, 0.65,1), (0.65,1, 0.3,1), (0.3,1, 0.1,0.75), (0.1,0.75, 0.1,0.18), (0.1,0.18, 0.3,0), (0.3,0, 0.75,0), (0.75,0, 0.9,0.18), (0.9,0.18, 0.9,0.42), (0.9,0.42, 0.72,0.55), (0.72,0.55, 0.1,0.55)],
        ['7'] = [(0.1,1, 0.9,1), (0.9,1, 0.35,0)],
        ['8'] = [(0.25,0.52, 0.75,0.52), (0.25,0.52, 0.12,0.72), (0.12,0.72, 0.28,1), (0.28,1, 0.72,1), (0.72,1, 0.88,0.72), (0.88,0.72, 0.75,0.52), (0.25,0.52, 0.1,0.28), (0.1,0.28, 0.28,0), (0.28,0, 0.72,0), (0.72,0, 0.9,0.28), (0.9,0.28, 0.75,0.52)],
        ['9'] = [(0.15,0.1, 0.35,0), (0.35,0, 0.72,0), (0.72,0, 0.9,0.25), (0.9,0.25, 0.9,0.82), (0.9,0.82, 0.72,1), (0.72,1, 0.28,1), (0.28,1, 0.1,0.82), (0.1,0.82, 0.1,0.58), (0.1,0.58, 0.28,0.45), (0.28,0.45, 0.9,0.45)],
        ['A'] = [(0.05,0, 0.5,1), (0.5,1, 0.95,0), (0.22,0.35, 0.78,0.35)],
        ['B'] = [(0.1,0, 0.1,1), (0.1,1, 0.7,1), (0.7,1, 0.88,0.82), (0.88,0.82, 0.88,0.65), (0.88,0.65, 0.7,0.52), (0.1,0.52, 0.72,0.52), (0.72,0.52, 0.9,0.35), (0.9,0.35, 0.9,0.15), (0.9,0.15, 0.72,0), (0.72,0, 0.1,0)],
        ['C'] = [(0.9,0.82, 0.72,1), (0.72,1, 0.3,1), (0.3,1, 0.1,0.78), (0.1,0.78, 0.1,0.22), (0.1,0.22, 0.3,0), (0.3,0, 0.72,0), (0.72,0, 0.9,0.18)],
        ['D'] = [(0.1,0, 0.1,1), (0.1,1, 0.65,1), (0.65,1, 0.9,0.75), (0.9,0.75, 0.9,0.25), (0.9,0.25, 0.65,0), (0.65,0, 0.1,0)],
        ['E'] = [(0.9,1, 0.1,1), (0.1,1, 0.1,0), (0.1,0, 0.9,0), (0.1,0.52, 0.72,0.52)],
        ['F'] = [(0.9,1, 0.1,1), (0.1,1, 0.1,0), (0.1,0.52, 0.72,0.52)],
        ['G'] = [(0.9,0.82, 0.72,1), (0.72,1, 0.3,1), (0.3,1, 0.1,0.78), (0.1,0.78, 0.1,0.22), (0.1,0.22, 0.3,0), (0.3,0, 0.75,0), (0.75,0, 0.9,0.2), (0.9,0.2, 0.9,0.48), (0.9,0.48, 0.55,0.48)],
        ['H'] = [(0.1,0, 0.1,1), (0.9,0, 0.9,1), (0.1,0.52, 0.9,0.52)],
        ['I'] = [(0.25,1, 0.75,1), (0.5,1, 0.5,0), (0.25,0, 0.75,0)],
        ['J'] = [(0.2,1, 0.85,1), (0.7,1, 0.7,0.2), (0.7,0.2, 0.52,0), (0.52,0, 0.25,0), (0.25,0, 0.1,0.2)],
        ['K'] = [(0.1,0, 0.1,1), (0.9,1, 0.1,0.45), (0.35,0.62, 0.9,0)],
        ['L'] = [(0.15,1, 0.15,0), (0.15,0, 0.9,0)],
        ['M'] = [(0.05,0, 0.05,1), (0.05,1, 0.5,0.42), (0.5,0.42, 0.95,1), (0.95,1, 0.95,0)],
        ['N'] = [(0.1,0, 0.1,1), (0.1,1, 0.9,0), (0.9,0, 0.9,1)],
        ['O'] = [(0.28,1, 0.72,1), (0.72,1, 0.9,0.78), (0.9,0.78, 0.9,0.22), (0.9,0.22, 0.72,0), (0.72,0, 0.28,0), (0.28,0, 0.1,0.22), (0.1,0.22, 0.1,0.78), (0.1,0.78, 0.28,1)],
        ['P'] = [(0.1,0, 0.1,1), (0.1,1, 0.72,1), (0.72,1, 0.9,0.82), (0.9,0.82, 0.9,0.62), (0.9,0.62, 0.72,0.48), (0.72,0.48, 0.1,0.48)],
        ['Q'] = [(0.28,1, 0.72,1), (0.72,1, 0.9,0.78), (0.9,0.78, 0.9,0.22), (0.9,0.22, 0.72,0), (0.72,0, 0.28,0), (0.28,0, 0.1,0.22), (0.1,0.22, 0.1,0.78), (0.1,0.78, 0.28,1), (0.55,0.28, 0.95,-0.08)],
        ['R'] = [(0.1,0, 0.1,1), (0.1,1, 0.72,1), (0.72,1, 0.9,0.82), (0.9,0.82, 0.9,0.62), (0.9,0.62, 0.72,0.48), (0.72,0.48, 0.1,0.48), (0.52,0.48, 0.9,0)],
        ['S'] = [(0.88,0.85, 0.72,1), (0.72,1, 0.28,1), (0.28,1, 0.1,0.82), (0.1,0.82, 0.1,0.65), (0.1,0.65, 0.28,0.52), (0.28,0.52, 0.72,0.48), (0.72,0.48, 0.9,0.34), (0.9,0.34, 0.9,0.16), (0.9,0.16, 0.72,0), (0.72,0, 0.28,0), (0.28,0, 0.1,0.15)],
        ['T'] = [(0.05,1, 0.95,1), (0.5,1, 0.5,0)],
        ['U'] = [(0.1,1, 0.1,0.22), (0.1,0.22, 0.3,0), (0.3,0, 0.7,0), (0.7,0, 0.9,0.22), (0.9,0.22, 0.9,1)],
        ['V'] = [(0.05,1, 0.5,0), (0.5,0, 0.95,1)],
        ['W'] = [(0.02,1, 0.24,0), (0.24,0, 0.5,0.6), (0.5,0.6, 0.76,0), (0.76,0, 0.98,1)],
        ['X'] = [(0.1,1, 0.9,0), (0.1,0, 0.9,1)],
        ['Y'] = [(0.08,1, 0.5,0.5), (0.92,1, 0.5,0.5), (0.5,0.5, 0.5,0)],
        ['Z'] = [(0.1,1, 0.9,1), (0.9,1, 0.1,0), (0.1,0, 0.9,0)],
        ['-'] = [(0.15,0.5, 0.85,0.5)],
        ['_'] = [(0.05,0, 0.95,0)],
        ['.'] = [(0.45,0.02, 0.55,0.02), (0.55,0.02, 0.55,0.12), (0.55,0.12, 0.45,0.12), (0.45,0.12, 0.45,0.02)],
        ['/'] = [(0.15,0, 0.85,1)],
        [':'] = [(0.45,0.2, 0.55,0.2), (0.45,0.75, 0.55,0.75)],
        ['+'] = [(0.15,0.5, 0.85,0.5), (0.5,0.15, 0.5,0.85)],
        ['#'] = [(0.28,0, 0.38,1), (0.62,0, 0.72,1), (0.1,0.35, 0.9,0.35), (0.1,0.68, 0.9,0.68)],
        ['^'] = [(0.15,0.45, 0.5,1), (0.5,1, 0.85,0.45), (0.5,1, 0.5,0)],
        [' '] = []
    };

    public static string FormatEtchText(string template, string partNumber, string partName, string revision, double thicknessMm, int qty = 1)
    {
        string raw = string.IsNullOrWhiteSpace(template) ? "{PartNumber}" : template;
        string thk = thicknessMm > 0 ? thicknessMm.ToString("0.##", CultureInfo.InvariantCulture) : "";
        string formatted = raw
            .Replace("{PartNumber}", partNumber ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{PartName}", partName ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{Rev}", revision ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{Thk}", thk, StringComparison.OrdinalIgnoreCase)
            .Replace("{Qty}", qty.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        // Collapse duplicate whitespace & uppercase for clean single-stroke readability
        return string.Join(" ", formatted.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    public static DxfEtchResult ApplyEtchToFile(string dxfPath, string labelText, DxfEtchOptions options)
    {
        string content = File.ReadAllText(dxfPath);
        (string updated, DxfEtchResult res) = ApplyEtchToContent(content, labelText, options);
        if (res.Success)
        {
            File.WriteAllText(dxfPath, updated, new UTF8Encoding(false));
        }
        return res;
    }

    /// <summary>
    /// Pure in-memory DXF etch-mark injector (fully unit-testable).
    /// </summary>
    public static (string UpdatedDxf, DxfEtchResult Result) ApplyEtchToContent(string dxfContent, string labelText, DxfEtchOptions options)
    {
        string text = (labelText ?? "").Trim().ToUpperInvariant();
        if (options.IncludeUpSideMarker && !string.IsNullOrWhiteSpace(text))
        {
            text = "^ " + text;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return (dxfContent, new DxfEtchResult { Success = false, Message = "Empty etch text." });
        }

        string[] lines = dxfContent.Replace("\r\n", "\n").Split('\n');
        (double minX, double minY, double maxX, double maxY, bool hasBounds) = ComputeDxfBounds(lines);
        if (!hasBounds)
        {
            return (dxfContent, new DxfEtchResult { Success = false, Message = "Could not detect geometry bounds in DXF." });
        }

        double units = options.UnitsPerMm > 0 ? options.UnitsPerMm : 1.0;
        double partW = Math.Max(1e-3, maxX - minX);
        double partH = Math.Max(1e-3, maxY - minY);
        double cx = (minX + maxX) * 0.5;
        double cy = (minY + maxY) * 0.5;

        // Rotate text 90 deg vertically if the part is tall & narrow
        bool vertical = partH > partW * 1.45;
        double availLong = (vertical ? partH : partW) * 0.72;
        double availShort = (vertical ? partW : partH) * 0.45;

        double charPitchFactor = 0.78; // width + spacing relative to height
        double prefH = Math.Max(options.MinTextHeightMm, options.PreferredTextHeightMm) * units;
        double maxHByWidth = availLong / Math.Max(1.0, text.Length * charPitchFactor);
        double textH = Math.Min(prefH, Math.Min(availShort, maxHByWidth));
        double minH = Math.Max(1.5, options.MinTextHeightMm) * units;
        if (textH < minH)
        {
            // Part is tiny — still clamp gently down to 1.5mm so small brackets remain legible
            textH = Math.Max(1.5 * units, Math.Min(availShort, maxHByWidth));
        }

        List<(double x1, double y1, double x2, double y2)> strokes = BuildStrokeSegments(text, cx, cy, textH, vertical);
        if (strokes.Count == 0)
        {
            return (dxfContent, new DxfEtchResult { Success = false, Message = "No drawable strokes generated." });
        }

        // Find ENTITIES section end and current max handle / $HANDSEED
        long nextHandle = FindMaxHandle(lines) + 16;
        int entitiesEndIdx = FindEntitiesEndSecIndex(lines);
        if (entitiesEndIdx < 0)
        {
            return (dxfContent, new DxfEtchResult { Success = false, Message = "No ENTITIES section ENDSEC found in DXF." });
        }

        string layer = string.IsNullOrWhiteSpace(options.LayerName) ? "ETCH_MARK" : options.LayerName.Trim();
        int aci = Math.Clamp(options.AciColor, 1, 255);

        var injected = new List<string>(strokes.Count * 22);
        foreach (var (x1, y1, x2, y2) in strokes)
        {
            string hHex = nextHandle.ToString("X", CultureInfo.InvariantCulture);
            nextHandle++;

            injected.Add("0");
            injected.Add("LINE");
            injected.Add("5");
            injected.Add(hHex);
            injected.Add("100");
            injected.Add("AcDbEntity");
            injected.Add("8");
            injected.Add(layer);
            injected.Add("62");
            injected.Add(aci.ToString(CultureInfo.InvariantCulture));
            injected.Add("100");
            injected.Add("AcDbLine");
            injected.Add("10");
            injected.Add(x1.ToString("0.####", CultureInfo.InvariantCulture));
            injected.Add("20");
            injected.Add(y1.ToString("0.####", CultureInfo.InvariantCulture));
            injected.Add("30");
            injected.Add("0.0");
            injected.Add("11");
            injected.Add(x2.ToString("0.####", CultureInfo.InvariantCulture));
            injected.Add("21");
            injected.Add(y2.ToString("0.####", CultureInfo.InvariantCulture));
            injected.Add("31");
            injected.Add("0.0");
        }

        var outLines = new List<string>(lines.Length + injected.Count);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i == entitiesEndIdx)
            {
                outLines.AddRange(injected);
            }
            outLines.Add(lines[i]);
        }

        // Update $HANDSEED strictly above nextHandle
        string newSeed = (nextHandle + 32).ToString("X", CultureInfo.InvariantCulture);
        for (int i = 0; i + 2 < outLines.Count; i++)
        {
            if (outLines[i].Trim() == "$HANDSEED" && outLines[i + 1].Trim() == "5")
            {
                outLines[i + 2] = newSeed;
                break;
            }
        }

        return (string.Join("\r\n", outLines), new DxfEtchResult
        {
            Success = true,
            TextWritten = text,
            StrokeLinesAdded = strokes.Count,
            ActualTextHeightMm = Math.Round(textH / units, 2),
            CenterX = Math.Round(cx / units, 2),
            CenterY = Math.Round(cy / units, 2),
            Message = $"Etched '{text}' ({strokes.Count} strokes, H={textH / units:0.#}mm) on layer {layer}."
        });
    }

    public static List<(double x1, double y1, double x2, double y2)> BuildStrokeSegments(
        string text, double centerX, double centerY, double height, bool rotate90)
    {
        double charW = height * 0.60;
        double spacing = height * 0.18;
        double totalW = text.Length * charW + Math.Max(0, text.Length - 1) * spacing;
        double startX = -totalW * 0.5;
        double startY = -height * 0.5;

        var result = new List<(double, double, double, double)>();
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (!Glyphs.TryGetValue(ch, out var segs))
            {
                segs = Glyphs['-'];
            }
            double offsetX = startX + i * (charW + spacing);
            foreach (var (gx1, gy1, gx2, gy2) in segs)
            {
                double lx1 = offsetX + gx1 * charW;
                double ly1 = startY + gy1 * height;
                double lx2 = offsetX + gx2 * charW;
                double ly2 = startY + gy2 * height;

                if (rotate90)
                {
                    result.Add((centerX - ly1, centerY + lx1, centerX - ly2, centerY + lx2));
                }
                else
                {
                    result.Add((centerX + lx1, centerY + ly1, centerX + lx2, centerY + ly2));
                }
            }
        }
        return result;
    }

    private static (double MinX, double MinY, double MaxX, double MaxY, bool Found) ComputeDxfBounds(string[] lines)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        bool inEntities = false;

        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            string code = lines[i].Trim();
            string val = lines[i + 1].Trim();

            if (code == "2" && val.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase))
            {
                inEntities = true;
                continue;
            }
            if (inEntities && code == "0" && val.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
            if (!inEntities) continue;

            if (code is "10" or "11")
            {
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                }
            }
            else if (code is "20" or "21")
            {
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                {
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        bool found = minX < maxX && minY < maxY && minX < double.MaxValue / 2;
        return (minX, minY, maxX, maxY, found);
    }

    private static long FindMaxHandle(string[] lines)
    {
        long maxH = 0x100;
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (lines[i].Trim() == "5")
            {
                if (long.TryParse(lines[i + 1].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long h) && h > maxH)
                {
                    maxH = h;
                }
            }
        }
        return maxH;
    }

    private static int FindEntitiesEndSecIndex(string[] lines)
    {
        bool inEntities = false;
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            string code = lines[i].Trim();
            string val = lines[i + 1].Trim();
            if (code == "2" && val.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase))
            {
                inEntities = true;
                continue;
            }
            if (inEntities && code == "0" && val.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }
}
