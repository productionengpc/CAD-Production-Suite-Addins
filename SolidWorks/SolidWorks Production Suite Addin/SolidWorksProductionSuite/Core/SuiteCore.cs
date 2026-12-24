using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SolidWorksProductionSuite.Core
{
    public enum PartCategory
    {
        SheetMetal,
        TubeOrStructural,
        MachinedOrCnc,
        HardwareOrFastener,
        PurchasedOrStandard,
        Unknown
    }

    public enum NotchShape
    {
        Triangle = 0,
        Circle = 1,
        USlot = 2,
        Rectangle = 3
    }

    public sealed class SuiteSettings
    {
        public string DefaultRevision { get; set; } = "REV A";
        public string CurrencySymbol { get; set; } = "$";
        public double LaserRatePerMin { get; set; } = 1.85;
        public double LaserCutSpeedMmPerMin { get; set; } = 3200.0;
        public double BrakeRatePerBend { get; set; } = 0.65;
        public double PaintRatePerSqm { get; set; } = 14.0;
        public double StockSheetLengthMm { get; set; } = 2440.0;
        public double StockSheetWidthMm { get; set; } = 1220.0;
        public double NestMarginMm { get; set; } = 10.0;
        public double NestGapMm { get; set; } = 6.0;
        public double StockBarLengthMm { get; set; } = 6000.0;
        public double SawKerfMm { get; set; } = 3.0;
        public double BarTrimAllowanceMm { get; set; } = 20.0;
        public double MaxLaserBedLengthMm { get; set; } = 3000.0;
        public double MaxLaserBedWidthMm { get; set; } = 1500.0;
        public double EtchTextHeightMm { get; set; } = 6.0;
        public string EtchLayerName { get; set; } = "ETCH_MARK";
        public bool EnableAutoDxfEtch { get; set; } = true;
        public double CrateWallAllowanceMm { get; set; } = 120.0;
        public double CrateTarePerSqmKg { get; set; } = 11.5;

        // Bend-Line V-Notch & Flat-Pattern DXF Options (parity with Inventor & Fusion)
        public bool EnableNotches { get; set; } = true;
        public NotchShape NotchShape { get; set; } = NotchShape.Triangle;
        public double NotchWidthMm { get; set; } = 2.0;
        public double NotchDepthMm { get; set; } = 1.5;
        public bool AutoNotchSizeByThickness { get; set; } = true;
        public bool IncludeBendLines { get; set; } = false;
        public bool OrientLongestSideHorizontal { get; set; } = false;
        public bool RemoveDuplicateEdges { get; set; } = true;
        public bool SortIntoThicknessSubfolders { get; set; } = true;
        public bool SortIntoMaterialSubfolders { get; set; } = false;
        public bool ThicknessAsPrefix { get; set; } = true;
        public bool AppendQuantityToFilename { get; set; } = true;

        public Tuple<double, double> GetEffectiveNotchDimensions(double thicknessMm)
        {
            if (!AutoNotchSizeByThickness || thicknessMm <= 0)
                return Tuple.Create(Math.Max(0.4, NotchWidthMm), Math.Max(0.4, NotchDepthMm));

            if (thicknessMm <= 1.0) return Tuple.Create(1.2, 1.0);
            if (thicknessMm <= 1.5) return Tuple.Create(1.6, 1.2);
            if (thicknessMm <= 2.0) return Tuple.Create(2.0, 1.5);
            if (thicknessMm <= 3.0) return Tuple.Create(2.5, 1.8);
            if (thicknessMm <= 4.0) return Tuple.Create(3.0, 2.0);
            if (thicknessMm <= 6.0) return Tuple.Create(3.5, 2.5);
            return Tuple.Create(4.0, 3.0);
        }

        public static string AppDataDirectory
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SolidWorksProductionSuite");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string SettingsPath => Path.Combine(AppDataDirectory, "settings.json");

        public static SuiteSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var js = new JavaScriptSerializer();
                    var loaded = js.Deserialize<SuiteSettings>(File.ReadAllText(SettingsPath));
                    if (loaded != null) return loaded;
                }
            }
            catch { }
            var def = new SuiteSettings();
            def.Save();
            return def;
        }

        public void Save()
        {
            try
            {
                var js = new JavaScriptSerializer();
                File.WriteAllText(SettingsPath, js.Serialize(this));
            }
            catch { }
        }
    }

    public static class SuiteLogger
    {
        private static string LogPath => Path.Combine(SuiteSettings.AppDataDirectory, "solidworks_suite.log");

        public static void Info(string msg) => Write("INFO", msg);
        public static void Warn(string msg) => Write("WARN", msg);
        public static void Error(string msg, Exception ex = null)
        {
            Write("ERROR", ex == null ? msg : msg + " | " + ex.Message + Environment.NewLine + ex.StackTrace);
        }

        private static void Write(string level, string msg)
        {
            try
            {
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {msg}{Environment.NewLine}");
            }
            catch { }
        }
    }

    public sealed class BendFeatureInfo
    {
        public int Index { get; set; }
        public string Name { get; set; } = "";
        public double AngleDeg { get; set; } = 90.0;
        public double RadiusMm { get; set; } = 1.5;
        public double BendLengthMm { get; set; } = 100.0;
        public double FlangeLengthMm { get; set; } = 25.0;
        public string Direction { get; set; } = "UP";
    }

    public sealed class HoleFeatureInfo
    {
        public string Name { get; set; } = "";
        public double DiameterMm { get; set; }
        public double DistanceToNearestBendMm { get; set; } = 999.0;
    }

    public sealed class SwComponentRecord
    {
        public string FilePath { get; set; } = "";
        public string Configuration { get; set; } = "Default";
        public string PartNumber { get; set; } = "";
        public string Description { get; set; } = "";
        public string Material { get; set; } = "Mild Steel";
        public string Finish { get; set; } = "Powder Coat";
        public string Revision { get; set; } = "REV A";
        public string ProcessRoute { get; set; } = "";
        public int Quantity { get; set; } = 1;
        public PartCategory Category { get; set; } = PartCategory.Unknown;
        public bool IsSheetMetal { get; set; }
        public bool HasFlatPattern { get; set; }
        public double ThicknessMm { get; set; }
        public double FlatLengthMm { get; set; }
        public double FlatWidthMm { get; set; }
        public double BoxLengthMm { get; set; }
        public double BoxWidthMm { get; set; }
        public double BoxHeightMm { get; set; }
        public double MassKg { get; set; }
        public double SurfaceAreaSqm { get; set; }
        public double CutLengthMm { get; set; }
        public double KFactor { get; set; } = 0.44;
        public string WeldmentProfile { get; set; } = "";
        public double WeldmentLengthMm { get; set; }
        public List<BendFeatureInfo> Bends { get; set; } = new List<BendFeatureInfo>();
        public List<HoleFeatureInfo> Holes { get; set; } = new List<HoleFeatureInfo>();
    }

    public static class SuiteHelper
    {
        private static readonly Regex HardwareRegex = new Regex(
            @"\b(bolt|screw|nut|washer|rivet|pem|standoff|stud|pin|circlip|snap\s*ring|din\s*\d+|iso\s*\d+|m\d+x\d+|fastener|bearing|o-?ring)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PurchasedRegex = new Regex(
            @"\b(motor|sensor|switch|relay|fan|pump|valve|cylinder|hinge|latch|handle|caster|wheel|grommet|connector|cable|pcb|plc|psu|breaker|purchased|cots)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex TubeRegex = new Regex(
            @"\b(rhs|shs|chs|tube|pipe|angle|channel|beam|ipe|hea|upn|extrusion|profile|bar|square\s*tube|rect\s*tube)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string SanitizeFileName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Unnamed";
            string cleaned = Regex.Replace(raw.Trim(), @"[<>:""/\\|?*]", "_").Trim(' ', '.');
            return string.IsNullOrEmpty(cleaned) ? "Unnamed" : cleaned;
        }

        public static string FormatThicknessTag(double thicknessMm)
        {
            if (thicknessMm <= 0) return "0mm";
            double rounded = Math.Round(thicknessMm, 2);
            return rounded.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "mm";
        }

        public static string BuildThicknessFolderName(double thicknessMm)
        {
            return FormatThicknessTag(thicknessMm) + " Bracket";
        }

        public static PartCategory ClassifyPart(SwComponentRecord rec)
        {
            if (rec.IsSheetMetal || rec.ThicknessMm > 0 && rec.HasFlatPattern)
                return PartCategory.SheetMetal;

            string text = $"{rec.PartNumber} {rec.Description} {rec.WeldmentProfile} {Path.GetFileNameWithoutExtension(rec.FilePath ?? "")}";
            if (HardwareRegex.IsMatch(text)) return PartCategory.HardwareOrFastener;
            if (PurchasedRegex.IsMatch(text)) return PartCategory.PurchasedOrStandard;
            if (!string.IsNullOrWhiteSpace(rec.WeldmentProfile) || rec.WeldmentLengthMm > 0 || TubeRegex.IsMatch(text))
                return PartCategory.TubeOrStructural;
            return PartCategory.MachinedOrCnc;
        }

        public static string DefaultRouteFor(SwComponentRecord rec)
        {
            switch (rec.Category)
            {
                case PartCategory.SheetMetal:
                    return rec.Bends.Count > 0 ? "LASER -> DEBURR -> BEND -> FINISH -> QC" : "LASER -> DEBURR -> FINISH -> QC";
                case PartCategory.TubeOrStructural:
                    return "SAW CUT -> FIT-UP -> WELD -> GRIND -> PAINT -> QC";
                case PartCategory.MachinedOrCnc:
                    return "SAW -> CNC MILL/TURN -> DEBURR -> ANODIZE/COAT -> QC";
                case PartCategory.HardwareOrFastener:
                    return "STORE PICK -> KIT -> ASSEMBLY";
                case PartCategory.PurchasedOrStandard:
                    return "RECEIVING QC -> STORE -> ASSEMBLY";
                default:
                    return "FABRICATE -> QC";
            }
        }

        public static double EstimateMaterialRatePerKg(string material)
        {
            string m = (material ?? "").ToLowerInvariant();
            if (m.Contains("316")) return 5.80;
            if (m.Contains("304") || m.Contains("stainless")) return 4.20;
            if (m.Contains("alum") || m.Contains("6061") || m.Contains("5052")) return 4.90;
            if (m.Contains("copper") || m.Contains("brass")) return 10.50;
            if (m.Contains("galv") || m.Contains("gi")) return 1.65;
            return 1.35; // Mild / Carbon Steel
        }

        public static double EstimateTensileMpa(string material)
        {
            string m = (material ?? "").ToLowerInvariant();
            if (m.Contains("stainless") || m.Contains("304") || m.Contains("316")) return 600.0;
            if (m.Contains("alum") || m.Contains("5052") || m.Contains("6061")) return 240.0;
            return 420.0; // Mild Steel
        }

        public static double RecommendVDieMm(double thicknessMm)
        {
            double target = Math.Max(6.0, thicknessMm * 8.0);
            double[] std = { 6, 8, 10, 12, 16, 20, 25, 32, 40, 50, 63, 80, 100 };
            foreach (double v in std)
            {
                if (v >= target - 0.5) return v;
            }
            return std[std.Length - 1];
        }

        public static double CalculateAirBendingTonnage(double thicknessMm, double bendLengthMm, double vDieMm, string material)
        {
            if (thicknessMm <= 0 || bendLengthMm <= 0 || vDieMm <= 0) return 0;
            double uts = EstimateTensileMpa(material);
            // F(kN) = 1.33 * UTS(MPa) * t^2 * L / (1000 * V); metric tons = kN / 9.81
            double kn = 1.33 * uts * thicknessMm * thicknessMm * bendLengthMm / (1000.0 * vDieMm);
            return kn / 9.81;
        }

        public static string HtmlEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}
