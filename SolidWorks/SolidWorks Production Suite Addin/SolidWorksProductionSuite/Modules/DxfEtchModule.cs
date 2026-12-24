using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    /// <summary>
    /// Sheet Metal Flat-Pattern Batch DXF Exporter (IPartDoc.ExportToDWG2) + Single-Stroke Laser Etch Marker
    /// injecting Part ID + UP arrow on a dedicated ETCH_MARK DXF layer and updating $HANDSEED cleanly.
    /// </summary>
    public static class DxfEtchModule
    {
        private static readonly Dictionary<char, double[][]> StrokeFont = new Dictionary<char, double[][]>
        {
            ['A'] = new[] { new[] { 0.0, 0, 0.5, 1 }, new[] { 0.5, 1, 1.0, 0 }, new[] { 0.2, 0.4, 0.8, 0.4 } },
            ['B'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 0.0, 1, 0.7, 1 }, new[] { 0.7, 1, 0.85, 0.75 }, new[] { 0.85, 0.75, 0.7, 0.5 }, new[] { 0.0, 0.5, 0.75, 0.5 }, new[] { 0.75, 0.5, 0.9, 0.25 }, new[] { 0.9, 0.25, 0.7, 0 }, new[] { 0.7, 0, 0, 0 } },
            ['C'] = new[] { new[] { 1.0, 0.85, 0.2, 1 }, new[] { 0.2, 1, 0, 0.5 }, new[] { 0.0, 0.5, 0.2, 0 }, new[] { 0.2, 0, 1.0, 0.15 } },
            ['D'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 0.0, 1, 0.7, 1 }, new[] { 0.7, 1, 1.0, 0.5 }, new[] { 1.0, 0.5, 0.7, 0 }, new[] { 0.7, 0, 0, 0 } },
            ['E'] = new[] { new[] { 1.0, 1, 0, 1 }, new[] { 0.0, 1, 0, 0 }, new[] { 0.0, 0, 1, 0 }, new[] { 0.0, 0.5, 0.75, 0.5 } },
            ['F'] = new[] { new[] { 1.0, 1, 0, 1 }, new[] { 0.0, 1, 0, 0 }, new[] { 0.0, 0.5, 0.75, 0.5 } },
            ['G'] = new[] { new[] { 1.0, 0.85, 0.2, 1 }, new[] { 0.2, 1, 0, 0.5 }, new[] { 0.0, 0.5, 0.2, 0 }, new[] { 0.2, 0, 1, 0 }, new[] { 1.0, 0, 1, 0.45 }, new[] { 1.0, 0.45, 0.5, 0.45 } },
            ['H'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 1.0, 0, 1, 1 }, new[] { 0.0, 0.5, 1, 0.5 } },
            ['I'] = new[] { new[] { 0.2, 1, 0.8, 1 }, new[] { 0.5, 1, 0.5, 0 }, new[] { 0.2, 0, 0.8, 0 } },
            ['J'] = new[] { new[] { 0.2, 1, 0.9, 1 }, new[] { 0.65, 1, 0.65, 0.2 }, new[] { 0.65, 0.2, 0.35, 0 }, new[] { 0.35, 0, 0.05, 0.25 } },
            ['K'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 1.0, 1, 0, 0.45 }, new[] { 0.3, 0.6, 1, 0 } },
            ['L'] = new[] { new[] { 0.0, 1, 0, 0 }, new[] { 0.0, 0, 1, 0 } },
            ['M'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 0.0, 1, 0.5, 0.4 }, new[] { 0.5, 0.4, 1, 1 }, new[] { 1.0, 1, 1, 0 } },
            ['N'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 0.0, 1, 1, 0 }, new[] { 1.0, 0, 1, 1 } },
            ['O'] = new[] { new[] { 0.2, 1, 0.8, 1 }, new[] { 0.8, 1, 1, 0.5 }, new[] { 1.0, 0.5, 0.8, 0 }, new[] { 0.8, 0, 0.2, 0 }, new[] { 0.2, 0, 0, 0.5 }, new[] { 0.0, 0.5, 0.2, 1 } },
            ['P'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 0.0, 1, 0.8, 1 }, new[] { 0.8, 1, 0.95, 0.75 }, new[] { 0.95, 0.75, 0.8, 0.5 }, new[] { 0.8, 0.5, 0, 0.5 } },
            ['Q'] = new[] { new[] { 0.2, 1, 0.8, 1 }, new[] { 0.8, 1, 1, 0.5 }, new[] { 1.0, 0.5, 0.8, 0 }, new[] { 0.8, 0, 0.2, 0 }, new[] { 0.2, 0, 0, 0.5 }, new[] { 0.0, 0.5, 0.2, 1 }, new[] { 0.6, 0.3, 1.05, -0.05 } },
            ['R'] = new[] { new[] { 0.0, 0, 0, 1 }, new[] { 0.0, 1, 0.8, 1 }, new[] { 0.8, 1, 0.95, 0.75 }, new[] { 0.95, 0.75, 0.8, 0.5 }, new[] { 0.8, 0.5, 0, 0.5 }, new[] { 0.45, 0.5, 1, 0 } },
            ['S'] = new[] { new[] { 1.0, 0.85, 0.2, 1 }, new[] { 0.2, 1, 0, 0.75 }, new[] { 0.0, 0.75, 0.2, 0.5 }, new[] { 0.2, 0.5, 0.8, 0.5 }, new[] { 0.8, 0.5, 1, 0.25 }, new[] { 1.0, 0.25, 0.8, 0 }, new[] { 0.8, 0, 0, 0.15 } },
            ['T'] = new[] { new[] { 0.0, 1, 1, 1 }, new[] { 0.5, 1, 0.5, 0 } },
            ['U'] = new[] { new[] { 0.0, 1, 0, 0.2 }, new[] { 0.0, 0.2, 0.25, 0 }, new[] { 0.25, 0, 0.75, 0 }, new[] { 0.75, 0, 1, 0.2 }, new[] { 1.0, 0.2, 1, 1 } },
            ['V'] = new[] { new[] { 0.0, 1, 0.5, 0 }, new[] { 0.5, 0, 1, 1 } },
            ['W'] = new[] { new[] { 0.0, 1, 0.25, 0 }, new[] { 0.25, 0, 0.5, 0.6 }, new[] { 0.5, 0.6, 0.75, 0 }, new[] { 0.75, 0, 1, 1 } },
            ['X'] = new[] { new[] { 0.0, 1, 1, 0 }, new[] { 0.0, 0, 1, 1 } },
            ['Y'] = new[] { new[] { 0.0, 1, 0.5, 0.5 }, new[] { 1.0, 1, 0.5, 0.5 }, new[] { 0.5, 0.5, 0.5, 0 } },
            ['Z'] = new[] { new[] { 0.0, 1, 1, 1 }, new[] { 1.0, 1, 0, 0 }, new[] { 0.0, 0, 1, 0 } },
            ['0'] = new[] { new[] { 0.2, 1, 0.8, 1 }, new[] { 0.8, 1, 1, 0.5 }, new[] { 1.0, 0.5, 0.8, 0 }, new[] { 0.8, 0, 0.2, 0 }, new[] { 0.2, 0, 0, 0.5 }, new[] { 0.0, 0.5, 0.2, 1 }, new[] { 0.15, 0.2, 0.85, 0.8 } },
            ['1'] = new[] { new[] { 0.25, 0.8, 0.55, 1 }, new[] { 0.55, 1, 0.55, 0 }, new[] { 0.2, 0, 0.85, 0 } },
            ['2'] = new[] { new[] { 0.05, 0.8, 0.3, 1 }, new[] { 0.3, 1, 0.8, 1 }, new[] { 0.8, 1, 1, 0.75 }, new[] { 1.0, 0.75, 0, 0 }, new[] { 0.0, 0, 1, 0 } },
            ['3'] = new[] { new[] { 0.0, 1, 0.85, 1 }, new[] { 0.85, 1, 0.45, 0.55 }, new[] { 0.45, 0.55, 0.95, 0.3 }, new[] { 0.95, 0.3, 0.75, 0 }, new[] { 0.75, 0, 0, 0 } },
            ['4'] = new[] { new[] { 0.75, 0, 0.75, 1 }, new[] { 0.75, 1, 0, 0.35 }, new[] { 0.0, 0.35, 1, 0.35 } },
            ['5'] = new[] { new[] { 1.0, 1, 0.05, 1 }, new[] { 0.05, 1, 0.05, 0.55 }, new[] { 0.05, 0.55, 0.8, 0.55 }, new[] { 0.8, 0.55, 1, 0.3 }, new[] { 1.0, 0.3, 0.75, 0 }, new[] { 0.75, 0, 0, 0 } },
            ['6'] = new[] { new[] { 0.85, 1, 0.2, 1 }, new[] { 0.2, 1, 0, 0.5 }, new[] { 0.0, 0.5, 0, 0.15 }, new[] { 0.0, 0.15, 0.25, 0 }, new[] { 0.25, 0, 0.85, 0 }, new[] { 0.85, 0, 1, 0.25 }, new[] { 1.0, 0.25, 0.8, 0.5 }, new[] { 0.8, 0.5, 0, 0.5 } },
            ['7'] = new[] { new[] { 0.0, 1, 1, 1 }, new[] { 1.0, 1, 0.35, 0 } },
            ['8'] = new[] { new[] { 0.2, 1, 0.8, 1 }, new[] { 0.8, 1, 1, 0.75 }, new[] { 1.0, 0.75, 0.8, 0.5 }, new[] { 0.8, 0.5, 0.2, 0.5 }, new[] { 0.2, 0.5, 0, 0.75 }, new[] { 0.0, 0.75, 0.2, 1 }, new[] { 0.2, 0.5, 0, 0.25 }, new[] { 0.0, 0.25, 0.2, 0 }, new[] { 0.2, 0, 0.8, 0 }, new[] { 0.8, 0, 1, 0.25 }, new[] { 1.0, 0.25, 0.8, 0.5 } },
            ['9'] = new[] { new[] { 1.0, 0.5, 0.2, 0.5 }, new[] { 0.2, 0.5, 0, 0.75 }, new[] { 0.0, 0.75, 0.2, 1 }, new[] { 0.2, 1, 0.8, 1 }, new[] { 0.8, 1, 1, 0.75 }, new[] { 1.0, 0.75, 1, 0.15 }, new[] { 1.0, 0.15, 0.75, 0 }, new[] { 0.75, 0, 0.15, 0 } },
            ['-'] = new[] { new[] { 0.15, 0.5, 0.85, 0.5 } },
            ['_'] = new[] { new[] { 0.0, 0, 1, 0 } },
            ['.'] = new[] { new[] { 0.45, 0, 0.55, 0.1 } },
            ['/'] = new[] { new[] { 0.1, 0, 0.9, 1 } }
        };

        public static bool ExportFlatPatternDxf(object swAppObj, SwComponentRecord rec, string outDxfPath, SuiteSettings settings, out string error)
        {
            error = null;
            if (swAppObj == null || string.IsNullOrWhiteSpace(rec.FilePath) || !File.Exists(rec.FilePath))
            {
                error = "Part file path is missing or unsaved.";
                return false;
            }
            try
            {
                int errs = 0;
                object doc = SwCom.Call(swAppObj, "GetOpenDocumentByName", rec.FilePath);
                bool openedHere = false;
                if (doc == null)
                {
                    object[] openArgs = { rec.FilePath, SwConst.swDocPART, 1, rec.Configuration ?? "", 0, 0 };
                    doc = SwCom.CallRef(swAppObj, "OpenDoc6", openArgs, 4, 5);
                    errs = Convert.ToInt32(openArgs[4]);
                    openedHere = doc != null;
                }
                if (doc == null)
                {
                    error = $"Could not open '{rec.FilePath}' (err={errs}).";
                    return false;
                }

                string dir = Path.GetDirectoryName(outDxfPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                bool ok = Convert.ToBoolean(SwCom.Call(
                    doc,
                    "ExportToDWG2",
                    outDxfPath,
                    rec.FilePath,
                    1, // swExportToDWG_ExportSheetMetal
                    true,
                    null,
                    false,
                    false,
                    SwConst.swExportFlatPattern_GeometryAndBends,
                    null));

                if (openedHere)
                {
                    try { SwCom.Call(swAppObj, "CloseDoc", rec.FilePath); } catch { }
                }

                if (!ok || !File.Exists(outDxfPath))
                {
                    error = "SOLIDWORKS ExportToDWG2 did not produce a flat-pattern DXF.";
                    return false;
                }

                // Apply Bend-Line V-Notches, duplicate cleanup, bend-line toggle, and horizontal orientation
                DxfVNotchProcessor.ProcessDxfFile(outDxfPath, rec.ThicknessMm, settings);

                if (settings.EnableAutoDxfEtch)
                {
                    StampSingleStrokeEtch(outDxfPath, $"{rec.PartNumber} {rec.Revision}", settings.EtchLayerName, settings.EtchTextHeightMm, includeUpArrow: true);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string BuildDxfFileName(SwComponentRecord rec, SuiteSettings settings)
        {
            string thk = SuiteHelper.FormatThicknessTag(rec.ThicknessMm);
            string qtyPart = settings.AppendQuantityToFilename ? $"_QTY{rec.Quantity}" : "";
            string core = settings.ThicknessAsPrefix
                ? $"{thk}_{rec.PartNumber}{qtyPart}_{rec.Revision}"
                : $"{rec.PartNumber}_{thk}{qtyPart}_{rec.Revision}";
            return SuiteHelper.SanitizeFileName(core) + ".dxf";
        }

        public static int BatchExportSheetMetalDxfs(object swAppObj, List<SwComponentRecord> records, string rootDir, SuiteSettings settings, out List<string> warnings)
        {
            warnings = new List<string>();
            int exported = 0;
            foreach (var rec in records.Where(r => r.Category == PartCategory.SheetMetal))
            {
                string subDir = rootDir;
                string thk = SuiteHelper.FormatThicknessTag(rec.ThicknessMm);
                if (settings.SortIntoMaterialSubfolders && settings.SortIntoThicknessSubfolders)
                    subDir = Path.Combine(rootDir, SuiteHelper.SanitizeFileName($"{rec.Material}_{thk}"));
                else if (settings.SortIntoThicknessSubfolders)
                    subDir = Path.Combine(rootDir, SuiteHelper.SanitizeFileName(thk));
                else if (settings.SortIntoMaterialSubfolders)
                    subDir = Path.Combine(rootDir, SuiteHelper.SanitizeFileName(rec.Material));

                Directory.CreateDirectory(subDir);
                string target = Path.Combine(subDir, BuildDxfFileName(rec, settings));

                if (ExportFlatPatternDxf(swAppObj, rec, target, settings, out string err))
                    exported++;
                else
                    warnings.Add($"{rec.PartNumber}: {err}");
            }
            return exported;
        }

        public static bool StampSingleStrokeEtch(string dxfPath, string etchText, string layerName, double textHeightMm, bool includeUpArrow)
        {
            if (!File.Exists(dxfPath)) return false;
            string[] lines = File.ReadAllLines(dxfPath);

            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            long maxHandle = 0x500;
            int handSeedIdx = -1;
            int entitiesEndIdx = -1;
            bool inEntities = false;

            for (int i = 0; i < lines.Length - 1; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1].Trim();
                if (code == "9" && val == "$HANDSEED" && i + 3 < lines.Length) handSeedIdx = i + 3;
                if (code == "5" && long.TryParse(val, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long h) && h > maxHandle)
                    maxHandle = h;
                if (code == "2" && val == "ENTITIES") inEntities = true;
                else if (inEntities && code == "0" && val == "ENDSEC") { entitiesEndIdx = i; break; }

                if (inEntities && (code == "10" || code == "11") && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                }
                if (inEntities && (code == "20" || code == "21") && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                {
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (entitiesEndIdx < 0) return false;
            if (minX > maxX) { minX = 0; maxX = 100; minY = 0; maxY = 50; }

            double cx = (minX + maxX) * 0.5;
            double cy = (minY + maxY) * 0.5;
            string clean = (etchText ?? "PART").ToUpperInvariant().Trim();
            double hMm = Math.Max(2.5, Math.Min(textHeightMm, Math.Max(4.0, (maxY - minY) * 0.22)));
            double charW = hMm * 0.65;
            double stepX = hMm * 0.85;
            double totalW = Math.Max(charW, clean.Length * stepX);
            double startX = cx - totalW * 0.5;
            double startY = cy - hMm * 0.5;

            var segs = new List<double[]>();
            double curX = startX;
            foreach (char ch in clean)
            {
                if (StrokeFont.TryGetValue(ch, out double[][] strokes))
                {
                    foreach (double[] st in strokes)
                    {
                        segs.Add(new[]
                        {
                            curX + st[0] * charW, startY + st[1] * hMm,
                            curX + st[2] * charW, startY + st[3] * hMm
                        });
                    }
                }
                curX += stepX;
            }

            if (includeUpArrow)
            {
                double ax = cx;
                double ay = startY + hMm + hMm * 0.45;
                double ah = hMm * 0.7;
                segs.Add(new[] { ax, ay, ax, ay + ah });
                segs.Add(new[] { ax - ah * 0.35, ay + ah * 0.6, ax, ay + ah });
                segs.Add(new[] { ax + ah * 0.35, ay + ah * 0.6, ax, ay + ah });
            }

            long nextHandle = maxHandle + 1;
            var injected = new List<string>();
            foreach (double[] seg in segs)
            {
                injected.Add("0"); injected.Add("LINE");
                injected.Add("5"); injected.Add((nextHandle++).ToString("X"));
                injected.Add("8"); injected.Add(string.IsNullOrWhiteSpace(layerName) ? "ETCH_MARK" : layerName);
                injected.Add("62"); injected.Add("2"); // Yellow ACI
                injected.Add("10"); injected.Add(seg[0].ToString("0.###", CultureInfo.InvariantCulture));
                injected.Add("20"); injected.Add(seg[1].ToString("0.###", CultureInfo.InvariantCulture));
                injected.Add("30"); injected.Add("0.0");
                injected.Add("11"); injected.Add(seg[2].ToString("0.###", CultureInfo.InvariantCulture));
                injected.Add("21"); injected.Add(seg[3].ToString("0.###", CultureInfo.InvariantCulture));
                injected.Add("31"); injected.Add("0.0");
            }

            var outList = new List<string>(lines);
            if (handSeedIdx >= 0 && handSeedIdx < outList.Count)
                outList[handSeedIdx] = (nextHandle + 16).ToString("X");
            outList.InsertRange(entitiesEndIdx, injected);
            File.WriteAllLines(dxfPath, outList, Encoding.ASCII);
            return true;
        }

        public static int BatchStampFolder(string folder, SuiteSettings settings)
        {
            if (!Directory.Exists(folder)) return 0;
            int count = 0;
            foreach (string file in Directory.GetFiles(folder, "*.dxf", SearchOption.AllDirectories))
            {
                string label = Path.GetFileNameWithoutExtension(file);
                if (StampSingleStrokeEtch(file, label, settings.EtchLayerName, settings.EtchTextHeightMm, true))
                    count++;
            }
            return count;
        }
    }
}
